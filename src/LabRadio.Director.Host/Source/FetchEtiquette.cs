// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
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

    /// <summary>robots.txt disallows the feed path, cannot be read, or holds requests with <c>Retry-After</c>: no feed request.</summary>
    Disallowed,
}

/// <summary>The result of one fetch attempt.</summary>
/// <param name="Kind">What the attempt did.</param>
/// <param name="NextFetchAt">The earliest next attempt.</param>
/// <param name="Document">The parsed body of a <see cref="FeedFetchKind.Fetched"/> attempt, else null.</param>
internal sealed record FeedFetch(FeedFetchKind Kind, DateTimeOffset NextFetchAt, FeedDocument? Document = null);

/// <summary>
/// The fetch etiquette provider of one host, from <see cref="FetchEtiquetteRegistry"/>; a feed fetch takes the values of its feed, and
/// an enclosure download shares the host's request gate, daily cap and request spacing. One
/// request at a time; the User-Agent <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c>; gzip; conditional GET; the jittered
/// interval raised to the floors; <c>Retry-After</c> or a doubled interval after an error; a stop on 403 or 451; a daily cap; redirects
/// by hand, only to <c>https</c> on the feed host; a size cap on decompressed bodies. robots.txt is decided by <see cref="RobotsPolicy"/>:
/// a good read holds for 24 h; after a server error or a failed read it is read again at each attempt; a 403 or 451 on it stops the
/// source; its <c>Retry-After</c> holds the next attempt; a feed fetch under the stored read after a server error logs a review warning;
/// its <c>Crawl-delay</c>, capped, spaces every request to the host. Every rule value is a policy constant here or in the shared policy.
/// The end of each <c>Retry-After</c> or doubled-interval hold, of the feed or of robots.txt, is kept as the backoff end, without the
/// floors, so the next fetch is never earlier; a 200 or a 304 clears it. The per-host state lives in <see cref="FetchStateStore"/>, so
/// a restart keeps every rule.
/// </summary>
internal sealed class FetchEtiquette : IDisposable
{
    /// <summary>The name of the feed's <see cref="HttpClient"/>, registered in <c>DirectorApp</c>.</summary>
    public const string HttpClientName = "labradio.feed";

    /// <summary>
    /// The name of the enclosure <see cref="HttpClient"/>, registered in <c>DirectorApp</c>: no automatic decompression, so a
    /// <c>Content-Length</c> counts the bytes stored, and no timeout of its own.
    /// </summary>
    public const string EnclosureHttpClientName = "labradio.enclosure";

    /// <summary>The jitter of the interval: ±10 % (policy value).</summary>
    public const double Jitter = 0.1;

    /// <summary>The most requests to the host in one UTC day, robots.txt and redirect hops included (policy value).</summary>
    public const int DailyRequestCap = 20;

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

    /// <summary>Makes one fetch attempt of a feed on this provider's host under the etiquette; one attempt at a time.</summary>
    /// <param name="feed">The feed: its URL, interval, id and source name.</param>
    /// <param name="endBy">The end bound that the caller passes; the news path passes <see cref="DateTimeOffset.MaxValue"/> (no bound) and the fetch does not use it yet.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    public async Task<FeedFetch> FetchFeedAsync(FeedDefinition feed, DateTimeOffset endBy, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.AttemptAsync(feed, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>
    /// Downloads one enclosure on this provider's host, one request of the host at a time, on the enclosure client with the radio's
    /// User-Agent and no conditional headers. Each request, redirect hops included, counts against the host's daily cap and keeps the
    /// host's request spacing; the caller's mark runs before the first request is sent. The request has no time limit of its own: the
    /// caller's token bounds its headers and body.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    /// <param name="sink">Receives the body.</param>
    /// <param name="markRequested">Records the request before it is sent.</param>
    /// <param name="acceptHeaders">Decides on the headers of a 2xx answer whether its body is read.</param>
    /// <param name="hopAllowed">Decides whether a redirect from the first URI to the second is followed.</param>
    /// <param name="redirectLimit">The most redirects followed.</param>
    /// <param name="maxBodyBytes">The most bytes of the body.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The exchange.</returns>
    public async Task<FetchExchange> DownloadEnclosureAsync(
        Uri url,
        Stream sink,
        Func<CancellationToken, Task> markRequested,
        Func<HttpResponseMessage, bool> acceptHeaders,
        Func<Uri, Uri, bool> hopAllowed,
        int redirectLimit,
        int maxBodyBytes,
        CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = this._time.GetUtcNow();
            DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
            FetchState state = await this._store.ReadAsync(url.Host, cancellationToken).ConfigureAwait(false)
                ?? new FetchState(url.Host, null, now, Floor.TotalSeconds, 0, today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
            if (state.RequestDay != today)
            {
                state = state with { RequestDay = today, RequestCount = 0 };
            }

            EtiquetteSender sender = new(this._httpFactory.CreateClient(EnclosureHttpClientName), this._time, this._userAgent, redirectLimit, maxBodyBytes, Timeout.InfiniteTimeSpan);
            TimeSpan crawlDelay = CrawlDelay(state.RobotsGoodRead is { } read ? Rules(read) : null);
            (_, FetchExchange exchange) = await this.SendCountedAsync(state, sender, url, [], crawlDelay, markRequested, cancellationToken, hopAllowed, sink, acceptHeaders).ConfigureAwait(false);
            return exchange;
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

    /// <summary>The rules of a read, or null for a read that restricts nothing.</summary>
    private static RobotsTxt? Rules(RobotsCache read) => read.Status == RobotsStatus.Rules ? RobotsTxt.Parse(read.Body ?? string.Empty) : null;

    /// <summary>The <c>Crawl-delay</c> of the rules, at most the cap; zero when they give none.</summary>
    private static TimeSpan CrawlDelay(RobotsTxt? rules) =>
        rules?.CrawlDelay(UserAgent.ProductToken) is { } delay ? Min(delay, RobotsPolicy.CrawlDelayCap) : TimeSpan.Zero;

    private async Task<FeedFetch> AttemptAsync(FeedDefinition feed, CancellationToken cancellationToken)
    {
        Uri url = feed.Url;
        TimeSpan interval = feed.Interval!.Value;
        DateTimeOffset now = this._time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        FetchState state = await this._store.ReadAsync(url.Host, cancellationToken).ConfigureAwait(false)
            ?? new FetchState(url.Host, null, now, interval.TotalSeconds, 0, today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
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
        RobotsCache? inUse = state.RobotsGoodRead;
        RobotsTxt? rules = inUse is null ? null : Rules(inUse);
        bool review = false;
        if (inUse is null || now - inUse.FetchedAt >= RobotsCache.ReadAge || state.RobotsFailedAt is not null)
        {
            (state, FetchExchange robots) = await this.SendAsync(state, new Uri(url, RobotsPath), validators: null, CrawlDelay(rules), cancellationToken).ConfigureAwait(false);

            // A request may wait for the spacing of the last one, so the time is taken again after each send.
            now = this._time.GetUtcNow();
            if (robots.Refused)
            {
                return await this.CappedAsync(state, now, today, interval, floor, cancellationToken).ConfigureAwait(false);
            }

            RobotsDecision decision = RobotsPolicy.Decide(robots, state.RobotsGoodRead, state.RobotsFailedAt, now);
            bool good = decision.Reply is RobotsReply.Rules or RobotsReply.Unavailable;
            state = state with
            {
                Robots = good ? decision.GoodRead : new RobotsCache(now, RobotsStatus.Unreachable, null),
                RobotsGoodRead = decision.GoodRead,
                RobotsFailedAt = decision.FailedAt,
            };
            if (decision.Reply == RobotsReply.Stopped)
            {
                return await this.StoppedAsync(state, robots.Status, cancellationToken).ConfigureAwait(false);
            }

            inUse = decision.InUse;
            rules = inUse is null ? null : Rules(inUse);
            review = decision.Review;
            if (decision.Reply == RobotsReply.Rules && rules!.HasInvalidCrawlDelay(UserAgent.ProductToken))
            {
                this._logger.LogWarning("robots.txt gives a Crawl-delay that is not a non-negative number of seconds; it is ignored.");
            }

            // The next request, also the first one after a hold, keeps the Crawl-delay of the rules now in use from this reply.
            if (inUse is not null)
            {
                state = state with { NextRequestAt = now + CrawlDelay(rules) };
            }

            if (inUse is null || decision.HoldUntil > now)
            {
                DateTimeOffset normal = this.NormalNext(now, interval, floor);
                DateTimeOffset next = decision.HoldUntil > normal ? decision.HoldUntil.Value : normal;
                if (decision.HoldUntil > now)
                {
                    state = state with { BackoffUntil = decision.HoldUntil };
                }

                await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
                this._logger.LogWarning("robots.txt answer ({Reply}) allows no feed request now; next attempt at {Next}.", decision.Reply, next);
                return new FeedFetch(FeedFetchKind.Disallowed, next);
            }

            await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
        }

        if (rules?.IsAllowed(UserAgent.ProductToken, url.PathAndQuery) == false)
        {
            DateTimeOffset next = this.NormalNext(now, interval, floor);
            await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("robots.txt does not allow the feed path; no feed request.");
            return new FeedFetch(FeedFetchKind.Disallowed, next);
        }

        if (review)
        {
            this._logger.LogWarning(
                "robots.txt answered a server error; the feed is fetched under the last good read of {GoodReadAt:O}; review the source's robots.txt, licence and terms.",
                inUse!.FetchedAt);
        }

        string key = url.AbsoluteUri;
        (state, FetchExchange exchange) = await this.SendAsync(state, url, state.Validators.GetValueOrDefault(key), CrawlDelay(rules), cancellationToken).ConfigureAwait(false);
        now = this._time.GetUtcNow();
        if (exchange.Refused)
        {
            return await this.CappedAsync(state, now, today, interval, floor, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.Failure is { } failure)
        {
            return await this.BackoffAsync(state, now, floor, failure, cancellationToken).ConfigureAwait(false);
        }

        switch (exchange.Status)
        {
            case HttpStatusCode.OK:
                return await this.FetchedAsync(state, feed, now, key, exchange, floor, cancellationToken).ConfigureAwait(false);
            case HttpStatusCode.NotModified:
            {
                DateTimeOffset next = this.NormalNext(now, interval, floor);
                await this._store.WriteAsync(state with { CurrentInterval = interval.TotalSeconds, NextFetchAt = next, BackoffUntil = null }, cancellationToken).ConfigureAwait(false);
                return new FeedFetch(FeedFetchKind.NotModified, next);
            }

            case HttpStatusCode.Forbidden:
            case HttpStatusCode.UnavailableForLegalReasons:
                return await this.StoppedAsync(state, exchange.Status, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.RetryAfter is { } retryAfter)
        {
            TimeSpan hold = Min(retryAfter, RetryAfter.Cap);
            DateTimeOffset backoffUntil = now + hold;
            DateTimeOffset next = now + Max(hold, floor);
            await this._store.WriteAsync(state with { NextFetchAt = next, BackoffUntil = backoffUntil }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("Feed answered {Status} with Retry-After; next fetch at {Next}.", (int)exchange.Status, next);
            return new FeedFetch(FeedFetchKind.Failed, next);
        }

        return await this.BackoffAsync(state, now, floor, ((int)exchange.Status).ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    private async Task<FeedFetch> FetchedAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, string key, FetchExchange exchange, TimeSpan floor, CancellationToken cancellationToken)
    {
        TimeSpan interval = feed.Interval!.Value;
        FeedDocument document;
        try
        {
            using MemoryStream body = new(exchange.Body!, writable: false);
            document = FeedReader.Read(body, feed.Id, feed.SourceName, now);
        }
        catch (XmlException)
        {
            return await this.BackoffAsync(state, now, floor, UnreadableFailure, cancellationToken).ConfigureAwait(false);
        }

        Dictionary<string, FeedValidators> validators = new(state.Validators, StringComparer.Ordinal)
        {
            [key] = new FeedValidators(exchange.ETag, exchange.LastModified),
        };
        DateTimeOffset next = this.NormalNext(now, interval, Max(Floor, document.Floor));
        await this._store.WriteAsync(
            state with { CurrentInterval = interval.TotalSeconds, FeedFloor = document.Floor.TotalSeconds, Validators = validators, NextFetchAt = next, BackoffUntil = null },
            cancellationToken).ConfigureAwait(false);
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Feed fetched: {Count} items; next fetch at {Next}.", document.Items.Count, next);
        }

        return new FeedFetch(FeedFetchKind.Fetched, next, document);
    }

    /// <summary>Stops the source on a 403 or 451, of the feed or of robots.txt.</summary>
    private async Task<FeedFetch> StoppedAsync(FetchState state, HttpStatusCode status, CancellationToken cancellationToken)
    {
        string reason = status == HttpStatusCode.Forbidden ? StopReasons.Http403 : StopReasons.Http451;
        await this._store.WriteAsync(state with { StopReason = reason }, cancellationToken).ConfigureAwait(false);
        this._logger.LogError("Feed source stopped ({Reason}): the host refused the feed. Delete the host's fetch state to start it again.", reason);
        return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
    }

    private async Task<FeedFetch> BackoffAsync(FetchState state, DateTimeOffset now, TimeSpan floor, string failure, CancellationToken cancellationToken)
    {
        TimeSpan interval = Backoff.Doubled(TimeSpan.FromSeconds(state.CurrentInterval));
        DateTimeOffset backoffUntil = now + interval;
        DateTimeOffset next = now + Max(interval, floor);
        await this._store.WriteAsync(state with { CurrentInterval = interval.TotalSeconds, NextFetchAt = next, BackoffUntil = backoffUntil }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Feed fetch failed ({Failure}); next fetch at {Next}.", failure, next);
        return new FeedFetch(FeedFetchKind.Failed, next);
    }

    /// <summary>The next fetch after the cap stops an attempt: the later of the next UTC midnight and the normal next fetch.</summary>
    private async Task<FeedFetch> CappedAsync(FetchState state, DateTimeOffset now, DateOnly today, TimeSpan interval, TimeSpan floor, CancellationToken cancellationToken)
    {
        DateTimeOffset nextDay = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset normal = this.NormalNext(now, interval, floor);
        DateTimeOffset next = normal > nextDay ? normal : nextDay;
        await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Daily request cap of {Cap} reached; no request until {Next}.", DailyRequestCap, next);
        return new FeedFetch(FeedFetchKind.Capped, next);
    }

    /// <summary>The normal next fetch: now plus the jittered interval, at least the floor.</summary>
    private DateTimeOffset NormalNext(DateTimeOffset now, TimeSpan interval, TimeSpan floor) => now + Max(this.Jittered(interval), floor);

    /// <summary>The base interval × uniform(1 − jitter, 1 + jitter), before the floors.</summary>
    private TimeSpan Jittered(TimeSpan interval) => interval * (1 - Jitter + (2 * Jitter * this._random.NextDouble()));

    /// <summary>
    /// Sends one GET through the shared sender; before each request, redirect hops included, the daily cap is checked, the request
    /// waits for the spacing of the last one, and it is counted and the state written, so an open request is already counted after a
    /// restart. The spacing, the crawl delay after the start and after the end of each request, is written before and after it.
    /// </summary>
    private async Task<(FetchState State, FetchExchange Exchange)> SendAsync(FetchState state, Uri url, FeedValidators? validators, TimeSpan crawlDelay, CancellationToken cancellationToken)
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

        return await this.SendCountedAsync(state, sender, url, headers, crawlDelay, markRequested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends one GET through a sender under the per-host rules of <see cref="SendAsync(FetchState, Uri, FeedValidators?, TimeSpan, CancellationToken)"/>;
    /// a mark, when given, runs once, after the cap check and the spacing wait of the first request and before it is sent.
    /// </summary>
    private async Task<(FetchState State, FetchExchange Exchange)> SendCountedAsync(
        FetchState state,
        EtiquetteSender sender,
        Uri url,
        IEnumerable<KeyValuePair<string, string>> headers,
        TimeSpan crawlDelay,
        Func<CancellationToken, Task>? markRequested,
        CancellationToken cancellationToken,
        Func<Uri, Uri, bool>? hopAllowed = null,
        Stream? sink = null,
        Func<HttpResponseMessage, bool>? acceptHeaders = null)
    {
        FetchState current = state;
        FetchExchange exchange = await sender.SendAsync(url, headers, CountAsync, SpacedAsync, cancellationToken, hopAllowed, sink, acceptHeaders).ConfigureAwait(false);
        return (current, exchange);

        async Task<bool> CountAsync(Uri next, CancellationToken token)
        {
            if (current.RequestCount >= DailyRequestCap)
            {
                return false;
            }

            if (current.NextRequestAt - this._time.GetUtcNow() is { } wait && wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, this._time, token).ConfigureAwait(false);
            }

            if (markRequested is { } mark)
            {
                markRequested = null;
                await mark(token).ConfigureAwait(false);
            }

            current = current with { RequestCount = current.RequestCount + 1, NextRequestAt = this._time.GetUtcNow() + crawlDelay };
            await this._store.WriteAsync(current, token).ConfigureAwait(false);
            return true;
        }

        Task SpacedAsync(Uri sent, HttpStatusCode? status)
        {
            current = current with { NextRequestAt = this._time.GetUtcNow() + crawlDelay };
            return this._store.WriteAsync(current, cancellationToken);
        }
    }
}
