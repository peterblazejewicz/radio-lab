// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;
using LabRadio.Director.Host.Configuration;
using LabRadio.Shared.Fetch;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>What one fetch attempt did.</summary>
internal enum FeedFetchKind
{
    /// <summary>A 200 answer was read: <see cref="FeedFetch.Document"/> holds the items.</summary>
    Fetched,

    /// <summary>A 304 answer: nothing changed.</summary>
    NotModified,

    /// <summary>The next fetch time has not come: no request.</summary>
    NotDue,

    /// <summary>An error or a <c>Retry-After</c> answer: the next fetch waits the backoff or <c>Retry-After</c>.</summary>
    Failed,

    /// <summary>The source is stopped (403 or 451): no request, now or after a restart.</summary>
    Stopped,

    /// <summary>The daily request cap of the host is reached: no request until the next UTC day.</summary>
    Capped,

    /// <summary>robots.txt disallows the feed path, or is unreachable: no feed request.</summary>
    Disallowed,
}

/// <summary>The result of one fetch attempt.</summary>
/// <param name="Kind">What the attempt did.</param>
/// <param name="NextFetchAt">The earliest next attempt.</param>
/// <param name="Document">The parsed body of a <see cref="FeedFetchKind.Fetched"/> attempt, else null.</param>
internal sealed record FeedFetch(FeedFetchKind Kind, DateTimeOffset NextFetchAt, FeedDocument? Document = null);

/// <summary>
/// The fetch etiquette provider of the feed host: one
/// request at a time; the User-Agent <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c>; gzip; conditional GET; the jittered
/// interval raised to the floors; <c>Retry-After</c> or a doubled interval after an error; a stop on 403 or 451; a daily cap; robots.txt
/// read daily; redirects by hand, only to <c>https</c> on the feed host; a size cap on decompressed bodies. Every rule value is a
/// policy constant here. The per-host state lives in <see cref="FetchStateStore"/>, so a restart keeps every rule.
/// </summary>
internal sealed class FetchEtiquette : IDisposable
{
    /// <summary>The name of the feed's <see cref="HttpClient"/>, registered in <c>DirectorApp</c>.</summary>
    public const string HttpClientName = "labradio.feed";

    /// <summary>The jitter of the interval: ±10 % (policy value).</summary>
    public const double Jitter = 0.1;

    /// <summary>The most requests to the host in one UTC day, robots.txt and redirect hops included (policy value).</summary>
    public const int DailyRequestCap = 20;

    /// <summary>The fetch interval of the feed, 180 min (policy value; the one declaration).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(180);

    /// <summary>The floor of every next-fetch wait, 30 min (policy value).</summary>
    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(30);

    private const string RobotsPath = "/robots.txt";
    private const string IfNoneMatch = "If-None-Match";
    private const string IfModifiedSince = "If-Modified-Since";
    private const string UnreadableFailure = "unreadable_body";

    private readonly IHttpClientFactory _httpFactory;
    private readonly FetchStateStore _store;
    private readonly IOptions<FeedSettings> _settings;
    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly ILogger<FetchEtiquette> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _userAgent;

    /// <summary>Initializes a new instance of the <see cref="FetchEtiquette"/> class.</summary>
    /// <param name="httpFactory">The factory of the named feed client.</param>
    /// <param name="store">The per-host fetch state.</param>
    /// <param name="settings">The feed settings.</param>
    /// <param name="time">The clock of every rule.</param>
    /// <param name="random">The source of the jitter.</param>
    /// <param name="logger">The logger.</param>
    public FetchEtiquette(IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, TimeProvider time, Random random, ILogger<FetchEtiquette> logger)
    {
        this._httpFactory = httpFactory;
        this._store = store;
        this._settings = settings;
        this._time = time;
        this._random = random;
        this._logger = logger;
        this._userAgent = UserAgent.Format(typeof(FetchEtiquette).Assembly.GetName().Version ?? new Version(0, 0, 0), settings.Value.InfoUrl);
    }

    /// <summary>Makes one fetch attempt under the etiquette; one attempt at a time.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    public async Task<FeedFetch> FetchFeedAsync(CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.AttemptAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._gate.Dispose();

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static RobotsCache Robots(FetchExchange exchange, DateTimeOffset now) => exchange switch
    {
        { Failure: null, Status: HttpStatusCode.OK } => new RobotsCache(now, RobotsStatus.Rules, Encoding.UTF8.GetString(exchange.Body!)),
        { Failure: null, Status: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError } => new RobotsCache(now, RobotsStatus.Unavailable, null),
        _ => new RobotsCache(now, RobotsStatus.Unreachable, null),
    };

    private static bool Allows(RobotsCache robots, Uri url) => robots.Status switch
    {
        RobotsStatus.Rules => RobotsTxt.Parse(robots.Body ?? string.Empty).IsAllowed(UserAgent.ProductToken, url.PathAndQuery),
        RobotsStatus.Unavailable => true,
        _ => false,
    };

    private async Task<FeedFetch> AttemptAsync(CancellationToken cancellationToken)
    {
        Uri url = this._settings.Value.Url;
        DateTimeOffset now = this._time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        FetchState state = await this._store.ReadAsync(url.Host, cancellationToken).ConfigureAwait(false)
            ?? new FetchState(url.Host, null, now, Interval.TotalSeconds, 0, today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        if (state.StopReason is { } stopReason)
        {
            this._logger.LogWarning("Feed source stopped earlier ({Reason}); no request sent. Delete the host's fetch state to start it again.", stopReason);
            return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
        }

        if (now < state.NextFetchAt)
        {
            return new FeedFetch(FeedFetchKind.NotDue, state.NextFetchAt);
        }

        if (state.RequestDay != today)
        {
            state = state with { RequestDay = today, RequestCount = 0 };
        }

        TimeSpan floor = Max(Floor, TimeSpan.FromSeconds(state.FeedFloor));
        if (state.Robots is null || now - state.Robots.FetchedAt >= RobotsCache.ReadAge)
        {
            (state, FetchExchange robots) = await this.SendAsync(state, new Uri(url, RobotsPath), validators: null, cancellationToken).ConfigureAwait(false);
            if (robots.Refused)
            {
                return await this.CappedAsync(state, now, today, floor, cancellationToken).ConfigureAwait(false);
            }

            state = state with { Robots = Robots(robots, now) };
        }

        if (!Allows(state.Robots!, url))
        {
            DateTimeOffset next = this.NormalNext(now, floor);
            await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("robots.txt ({Status}) does not allow the feed path; no feed request.", state.Robots!.Status);
            return new FeedFetch(FeedFetchKind.Disallowed, next);
        }

        string key = url.AbsoluteUri;
        (state, FetchExchange exchange) = await this.SendAsync(state, url, state.Validators.GetValueOrDefault(key), cancellationToken).ConfigureAwait(false);
        if (exchange.Refused)
        {
            return await this.CappedAsync(state, now, today, floor, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.Failure is { } failure)
        {
            return await this.BackoffAsync(state, now, floor, failure, cancellationToken).ConfigureAwait(false);
        }

        switch (exchange.Status)
        {
            case HttpStatusCode.OK:
                return await this.FetchedAsync(state, now, key, exchange, floor, cancellationToken).ConfigureAwait(false);
            case HttpStatusCode.NotModified:
            {
                DateTimeOffset next = this.NormalNext(now, floor);
                await this._store.WriteAsync(state with { CurrentInterval = Interval.TotalSeconds, NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
                return new FeedFetch(FeedFetchKind.NotModified, next);
            }

            case HttpStatusCode.Forbidden:
            case HttpStatusCode.UnavailableForLegalReasons:
            {
                string reason = exchange.Status == HttpStatusCode.Forbidden ? StopReasons.Http403 : StopReasons.Http451;
                await this._store.WriteAsync(state with { StopReason = reason }, cancellationToken).ConfigureAwait(false);
                this._logger.LogError("Feed source stopped ({Reason}): the host refused the feed. Delete the host's fetch state to start it again.", reason);
                return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
            }
        }

        if (exchange.RetryAfter is { } retryAfter)
        {
            DateTimeOffset next = now + Max(Min(retryAfter, RetryAfter.Cap), floor);
            await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("Feed answered {Status} with Retry-After; next fetch at {Next}.", (int)exchange.Status, next);
            return new FeedFetch(FeedFetchKind.Failed, next);
        }

        return await this.BackoffAsync(state, now, floor, ((int)exchange.Status).ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    private async Task<FeedFetch> FetchedAsync(FetchState state, DateTimeOffset now, string key, FetchExchange exchange, TimeSpan floor, CancellationToken cancellationToken)
    {
        FeedDocument document;
        try
        {
            using MemoryStream body = new(exchange.Body!, writable: false);
            document = FeedReader.Read(body, MainichiFeed.FeedId, MainichiFeed.SourceName, now);
        }
        catch (XmlException)
        {
            return await this.BackoffAsync(state, now, floor, UnreadableFailure, cancellationToken).ConfigureAwait(false);
        }

        Dictionary<string, FeedValidators> validators = new(state.Validators, StringComparer.Ordinal)
        {
            [key] = new FeedValidators(exchange.ETag, exchange.LastModified),
        };
        DateTimeOffset next = this.NormalNext(now, Max(Floor, document.Floor));
        await this._store.WriteAsync(
            state with { CurrentInterval = Interval.TotalSeconds, FeedFloor = document.Floor.TotalSeconds, Validators = validators, NextFetchAt = next },
            cancellationToken).ConfigureAwait(false);
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Feed fetched: {Count} items; next fetch at {Next}.", document.Items.Count, next);
        }

        return new FeedFetch(FeedFetchKind.Fetched, next, document);
    }

    private async Task<FeedFetch> BackoffAsync(FetchState state, DateTimeOffset now, TimeSpan floor, string failure, CancellationToken cancellationToken)
    {
        TimeSpan interval = Backoff.Doubled(TimeSpan.FromSeconds(state.CurrentInterval));
        DateTimeOffset next = now + Max(interval, floor);
        await this._store.WriteAsync(state with { CurrentInterval = interval.TotalSeconds, NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Feed fetch failed ({Failure}); next fetch at {Next}.", failure, next);
        return new FeedFetch(FeedFetchKind.Failed, next);
    }

    /// <summary>The next fetch after the cap stops an attempt: the later of the next UTC midnight and the normal next fetch.</summary>
    private async Task<FeedFetch> CappedAsync(FetchState state, DateTimeOffset now, DateOnly today, TimeSpan floor, CancellationToken cancellationToken)
    {
        DateTimeOffset nextDay = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset normal = this.NormalNext(now, floor);
        DateTimeOffset next = normal > nextDay ? normal : nextDay;
        await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Daily request cap of {Cap} reached; no request until {Next}.", DailyRequestCap, next);
        return new FeedFetch(FeedFetchKind.Capped, next);
    }

    /// <summary>The normal next fetch: now plus the jittered interval, at least the floor.</summary>
    private DateTimeOffset NormalNext(DateTimeOffset now, TimeSpan floor) => now + Max(this.Jittered(), floor);

    /// <summary>The base interval × uniform(1 − jitter, 1 + jitter), before the floors.</summary>
    private TimeSpan Jittered() => Interval * (1 - Jitter + (2 * Jitter * this._random.NextDouble()));

    /// <summary>
    /// Sends one GET through the shared sender; before each request, redirect hops included, the daily cap is checked and the request
    /// is counted and the state written, so an open request is already counted after a restart.
    /// </summary>
    private async Task<(FetchState State, FetchExchange Exchange)> SendAsync(FetchState state, Uri url, FeedValidators? validators, CancellationToken cancellationToken)
    {
        FeedSettings settings = this._settings.Value;
        EtiquetteSender sender = new(this._httpFactory.CreateClient(HttpClientName), this._time, this._userAgent, settings.RedirectLimit, settings.MaxBodyBytes, settings.RequestTimeout);
        List<KeyValuePair<string, string>> headers = [];
        if (validators?.Etag is { } etag)
        {
            headers.Add(new(IfNoneMatch, etag));
        }

        if (validators?.LastModified is { } lastModified)
        {
            headers.Add(new(IfModifiedSince, lastModified));
        }

        FetchState current = state;
        FetchExchange exchange = await sender.SendAsync(url, headers, CountAsync, cancellationToken).ConfigureAwait(false);
        return (current, exchange);

        async Task<bool> CountAsync(CancellationToken token)
        {
            if (current.RequestCount >= DailyRequestCap)
            {
                return false;
            }

            current = current with { RequestCount = current.RequestCount + 1 };
            await this._store.WriteAsync(current, token).ConfigureAwait(false);
            return true;
        }
    }
}
