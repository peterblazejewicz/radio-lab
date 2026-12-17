// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using LabRadio.Director.Host.Configuration;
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

    /// <summary>The product token of the User-Agent and of robots.txt groups (policy value).</summary>
    public const string ProductToken = "LabRadio";

    /// <summary>The jitter of the interval: ±10 % (policy value).</summary>
    public const double Jitter = 0.1;

    /// <summary>The most requests to the host in one UTC day, robots.txt and redirect hops included (policy value).</summary>
    public const int DailyRequestCap = 20;

    /// <summary>The fetch interval of the feed, 180 min (policy value; the one declaration).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(180);

    /// <summary>The floor of every next-fetch wait, 30 min (policy value).</summary>
    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(30);

    /// <summary>The cap of a <c>Retry-After</c> wait, 24 h (policy value).</summary>
    public static readonly TimeSpan RetryAfterCap = TimeSpan.FromHours(24);

    /// <summary>The cap of the doubled interval, 24 h (policy value).</summary>
    public static readonly TimeSpan BackoffCap = TimeSpan.FromHours(24);

    /// <summary>The age at which robots.txt is read again, 24 h (policy value).</summary>
    public static readonly TimeSpan RobotsCacheAge = TimeSpan.FromHours(24);

    private const string RobotsPath = "/robots.txt";
    private const string IfNoneMatch = "If-None-Match";
    private const string IfModifiedSince = "If-Modified-Since";
    private const string LastModifiedHeader = "Last-Modified";
    private const string UserAgentHeader = "User-Agent";
    private const string RedirectLimitFailure = "redirect_limit";
    private const string RedirectRefusedFailure = "redirect_refused";
    private const string BodyTooLargeFailure = "body_too_large";
    private const string UnreadableFailure = "unreadable_body";
    private const int ReadBufferBytes = 81920;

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
        this._userAgent = UserAgent(typeof(FetchEtiquette).Assembly.GetName().Version ?? new Version(0, 0, 0), settings.Value.InfoUrl);
    }

    /// <summary>The User-Agent: <c>LabRadio/&lt;major.minor.patch&gt;</c>, with the comment <c>(+&lt;info-url&gt;)</c> when the URL is set.</summary>
    /// <param name="version">The version; its revision is left out.</param>
    /// <param name="infoUrl">The info URL, or null.</param>
    /// <returns>The header value.</returns>
    public static string UserAgent(Version version, Uri? infoUrl)
    {
        string product = string.Create(CultureInfo.InvariantCulture, $"{ProductToken}/{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");
        return infoUrl is null ? product : $"{product} (+{infoUrl.AbsoluteUri})";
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

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static RobotsCache Robots(Exchange exchange, DateTimeOffset now) => exchange switch
    {
        { Failure: null, Status: HttpStatusCode.OK } => new RobotsCache(now, RobotsStatus.Rules, Encoding.UTF8.GetString(exchange.Body!)),
        { Failure: null, Status: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError } => new RobotsCache(now, RobotsStatus.Unavailable, null),
        _ => new RobotsCache(now, RobotsStatus.Unreachable, null),
    };

    private static bool Allows(RobotsCache robots, Uri url) => robots.Status switch
    {
        RobotsStatus.Rules => RobotsTxt.Parse(robots.Body ?? string.Empty).IsAllowed(ProductToken, url.PathAndQuery),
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
        if (state.Robots is null || now - state.Robots.FetchedAt >= RobotsCacheAge)
        {
            (state, Exchange robots) = await this.SendAsync(state, new Uri(url, RobotsPath), validators: null, cancellationToken).ConfigureAwait(false);
            if (robots.Capped)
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
        (state, Exchange exchange) = await this.SendAsync(state, url, state.Validators.GetValueOrDefault(key), cancellationToken).ConfigureAwait(false);
        if (exchange.Capped)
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
                string reason = exchange.Status == HttpStatusCode.Forbidden ? FetchState.Http403 : FetchState.Http451;
                await this._store.WriteAsync(state with { StopReason = reason }, cancellationToken).ConfigureAwait(false);
                this._logger.LogError("Feed source stopped ({Reason}): the host refused the feed. Delete the host's fetch state to start it again.", reason);
                return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
            }
        }

        if (exchange.RetryAfter is { } retryAfter)
        {
            DateTimeOffset next = now + Max(Min(retryAfter, RetryAfterCap), floor);
            await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("Feed answered {Status} with Retry-After; next fetch at {Next}.", (int)exchange.Status, next);
            return new FeedFetch(FeedFetchKind.Failed, next);
        }

        return await this.BackoffAsync(state, now, floor, ((int)exchange.Status).ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    private async Task<FeedFetch> FetchedAsync(FetchState state, DateTimeOffset now, string key, Exchange exchange, TimeSpan floor, CancellationToken cancellationToken)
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
        TimeSpan interval = Min(TimeSpan.FromSeconds(state.CurrentInterval) * 2, BackoffCap);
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
    /// Sends one GET and follows redirects by hand: each request is counted and the state written before it is sent; a redirect over
    /// the limit, to another host or to a non-<c>https</c> URL is a failure; a 200 body is read under the size cap. Each request, its
    /// headers and its body, ends at <c>Feed:RequestTimeout</c> on the time provider.
    /// </summary>
    private async Task<(FetchState State, Exchange Exchange)> SendAsync(FetchState state, Uri url, FeedValidators? validators, CancellationToken cancellationToken)
    {
        FeedSettings settings = this._settings.Value;
        HttpClient http = this._httpFactory.CreateClient(HttpClientName);
        Uri current = url;
        for (int hops = 0; ; hops++)
        {
            if (state.RequestCount >= DailyRequestCap)
            {
                return (state, Exchange.Cap);
            }

            state = state with { RequestCount = state.RequestCount + 1 };
            await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
            using HttpRequestMessage request = new(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation(UserAgentHeader, this._userAgent);
            if (validators?.Etag is { } etag)
            {
                request.Headers.TryAddWithoutValidation(IfNoneMatch, etag);
            }

            if (validators?.LastModified is { } lastModified)
            {
                request.Headers.TryAddWithoutValidation(IfModifiedSince, lastModified);
            }

            using CancellationTokenSource timeout = new(settings.RequestTimeout, this._time);
            using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bounded.Token).ConfigureAwait(false);
                if (IsRedirect(response.StatusCode))
                {
                    Uri? location = response.Headers.Location;
                    Uri? next = location is null ? null : location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (hops + 1 > settings.RedirectLimit)
                    {
                        return (state, Exchange.Fail(RedirectLimitFailure));
                    }

                    if (next is null || next.Scheme != Uri.UriSchemeHttps || !string.Equals(next.Host, url.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        return (state, Exchange.Fail(RedirectRefusedFailure));
                    }

                    current = next;
                    continue;
                }

                byte[]? body = null;
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    body = await ReadBodyAsync(response.Content, settings, bounded.Token).ConfigureAwait(false);
                    if (body is null)
                    {
                        return (state, Exchange.Fail(BodyTooLargeFailure));
                    }
                }

                return (state, new Exchange(
                    response.StatusCode,
                    body,
                    response.Headers.ETag?.ToString(),
                    response.Content.Headers.TryGetValues(LastModifiedHeader, out IEnumerable<string>? values) ? values.FirstOrDefault() : null,
                    this.RetryAfter(response.Headers.RetryAfter)));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException)
            {
                return (state, Exchange.Fail(ex.GetType().Name));
            }
        }
    }

    /// <summary>Reads a body, counting decompressed bytes; null when it is over <c>Feed:MaxBodyBytes</c>.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpContent content, FeedSettings settings, CancellationToken cancellationToken)
    {
        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream copy = new();
            byte[] buffer = new byte[ReadBufferBytes];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (copy.Length + read > settings.MaxBodyBytes)
                {
                    return null;
                }

                copy.Write(buffer, 0, read);
            }

            return copy.ToArray();
        }
    }

    private TimeSpan? RetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            TimeSpan wait = date - this._time.GetUtcNow();
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    /// <summary>One request and its answer, after redirects.</summary>
    private sealed record Exchange(HttpStatusCode Status, byte[]? Body, string? ETag, string? LastModified, TimeSpan? RetryAfter, string? Failure = null, bool Capped = false)
    {
        public static Exchange Cap { get; } = new(default, null, null, null, null, Capped: true);

        public static Exchange Fail(string failure) => new(default, null, null, null, null, failure);
    }
}
