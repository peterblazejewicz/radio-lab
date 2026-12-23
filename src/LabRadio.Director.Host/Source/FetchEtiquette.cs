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

    /// <summary>The next fetch time, or the end of a hold of the host, has not come: no request.</summary>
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
/// an enclosure download follows the host rules only: the host's request gate, stop, holds, robots.txt, daily cap and request spacing. One
/// request at a time; the User-Agent <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c>; gzip; conditional GET; the jittered
/// interval raised to the floors; <c>Retry-After</c> or a doubled interval after an error; a stop on 403 or 451; a daily cap; redirects
/// by hand, only to <c>https</c> on the feed host; a size cap on decompressed bodies. robots.txt is decided by <see cref="RobotsPolicy"/>:
/// a good read holds for 24 h; after a server error or a failed read it is read again at each attempt; a 403 or 451 on it stops the
/// source; its <c>Retry-After</c> holds the next attempt; a feed fetch under the stored read after a server error logs a review warning;
/// its <c>Crawl-delay</c>, capped, spaces every request to the host. Every rule value is a policy constant here or in the shared policy.
/// The end of each <c>Retry-After</c> or doubled-interval hold, of the feed or of robots.txt, is kept as the backoff end, without the
/// floors, so the next fetch is never earlier; a 200 or a 304 clears it. The podcast feed has no configured interval: its interval
/// for the floors and the doubled backoff is one programme day, and after every outcome its next fetch is the next programme day's
/// fetch time, the preparation start minus the fetch lead jittered by ±10 % of the lead, never earlier than the backoff end or the
/// floors. A feed request is sent only when it can end before the caller's end bound. The per-host state lives in
/// <see cref="FetchStateStore"/>, so a restart keeps every rule.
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

    /// <summary>The failure of an enclosure download refused with no request because its host is stopped.</summary>
    public const string HostStoppedFailure = "host_stopped";

    /// <summary>The failure of an enclosure download refused with no request because its host's <c>Retry-After</c> or backoff hold has not ended.</summary>
    public const string HostHeldFailure = "host_held";

    /// <summary>The failure of an enclosure download refused with no request because robots.txt disallows its path or allows no request now.</summary>
    public const string RobotsDisallowedFailure = "robots_disallowed";

    /// <summary>The floor of every next-fetch wait, 30 min (policy value).</summary>
    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(30);

    /// <summary>The start of the doubled backoff on a host that serves enclosures and no feed, 30 min (policy value).</summary>
    public static readonly TimeSpan EnclosureBackoffStart = TimeSpan.FromMinutes(30);

    private const string RobotsPath = "/robots.txt";
    private const string IfNoneMatch = "If-None-Match";
    private const string IfModifiedSince = "If-Modified-Since";
    private const string UnreadableFailure = "unreadable_body";

    /// <summary>The stored outcome of a request that ended in a transport failure, whatever the exception.</summary>
    private const string TransportErrorOutcome = "transport_error";

    /// <summary>The sender's own failure codes, stored as the outcome of the request that ended in one.</summary>
    private static readonly string[] s_senderFailures =
    [
        EtiquetteSender.RedirectLimitFailure,
        EtiquetteSender.RedirectRefusedFailure,
        EtiquetteSender.BodyTooLargeFailure,
        EtiquetteSender.HeadersRefusedFailure,
    ];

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

    /// <summary>Makes one fetch attempt of a news feed on this provider's host under the etiquette; one attempt at a time.</summary>
    /// <param name="feed">The news feed: its URL, interval, role, id and source name.</param>
    /// <param name="endBy">
    /// The time by which every request of the attempt must end: a request, the robots.txt read included, is sent only when its earliest
    /// send time plus <c>Feed:RequestTimeout</c> is before it, else the attempt sends nothing more and is not due. A news feed passes
    /// <see cref="DateTimeOffset.MaxValue"/> for no bound.
    /// </param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    /// <exception cref="ArgumentException">The feed is the podcast feed, which needs the next programme day's preparation start.</exception>
    public Task<FeedFetch> FetchFeedAsync(FeedDefinition feed, DateTimeOffset endBy, CancellationToken cancellationToken)
    {
        if (feed.Role == FeedRole.Podcast)
        {
            throw new ArgumentException("The podcast feed is fetched with the next programme day's preparation start.", nameof(feed));
        }

        return this.FetchAsync(feed, endBy, nextPreparationStart: null, cancellationToken);
    }

    /// <summary>
    /// Makes one fetch attempt of the podcast feed on this provider's host under the etiquette; one attempt at a time. After every
    /// outcome its next fetch is the fetch time of the next programme day, drawn from <paramref name="nextPreparationStart"/>.
    /// </summary>
    /// <param name="feed">The podcast feed: its URL, fetch lead, role, id and source name.</param>
    /// <param name="preparationStart">
    /// The day's preparation start: every request of the attempt, the robots.txt read included, is sent only when its earliest send time
    /// plus <c>Feed:RequestTimeout</c> is before it, else the attempt sends nothing more and is not due.
    /// </param>
    /// <param name="nextPreparationStart">The preparation start of the next programme day.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    /// <exception cref="ArgumentException">The feed is a news feed, which has its own interval and no programme day.</exception>
    public Task<FeedFetch> FetchFeedAsync(FeedDefinition feed, DateTimeOffset preparationStart, DateTimeOffset nextPreparationStart, CancellationToken cancellationToken)
    {
        if (feed.Role != FeedRole.Podcast)
        {
            throw new ArgumentException("A news feed is fetched with its end bound only.", nameof(feed));
        }

        return this.FetchAsync(feed, preparationStart, nextPreparationStart, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose() => this._gate.Dispose();

    /// <summary>
    /// The sender of an enclosure download: the enclosure client with the radio's User-Agent, no time limit of its own, so the caller's
    /// token bounds the headers and the body.
    /// </summary>
    /// <param name="redirectLimit">The most redirects followed.</param>
    /// <param name="maxBodyBytes">The most bytes of the body.</param>
    /// <returns>The sender.</returns>
    internal EtiquetteSender EnclosureSender(int redirectLimit, int maxBodyBytes) =>
        new(this._httpFactory.CreateClient(EnclosureHttpClientName), this._time, this._userAgent, redirectLimit, maxBodyBytes, Timeout.InfiniteTimeSpan);

    /// <summary>Releases this host's request gate that <see cref="OpenEnclosureHostAsync"/> took for an enclosure download.</summary>
    internal void ReleaseEnclosureHost() => this._gate.Release();

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset? b) => b > a ? b.Value : a;

    /// <summary>The rules of a read, or null for a read that restricts nothing.</summary>
    private static RobotsTxt? Rules(RobotsCache read) => read.Status == RobotsStatus.Rules ? RobotsTxt.Parse(read.Body ?? string.Empty) : null;

    /// <summary>The <c>Crawl-delay</c> of the rules, at most the cap; zero when they give none.</summary>
    private static TimeSpan CrawlDelay(RobotsTxt? rules) =>
        rules?.CrawlDelay(UserAgent.ProductToken) is { } delay ? Min(delay, RobotsPolicy.CrawlDelayCap) : TimeSpan.Zero;

    private async Task<FeedFetch> FetchAsync(FeedDefinition feed, DateTimeOffset endBy, DateTimeOffset? nextPreparationStart, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.AttemptAsync(feed, endBy, nextPreparationStart, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async Task<FeedFetch> AttemptAsync(FeedDefinition feed, DateTimeOffset endBy, DateTimeOffset? nextPreparationStart, CancellationToken cancellationToken)
    {
        Uri url = feed.Url;
        TimeSpan interval = feed.Interval ?? FeedDefinition.PodcastInterval;
        DateTimeOffset now = this._time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        FetchState state = await this._store.ReadAsync(url.Host, cancellationToken).ConfigureAwait(false)
            ?? new FetchState(url.Host, null, now, interval.TotalSeconds, 0, today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        if (state.StopReason is { } stopReason)
        {
            this._logger.LogWarning("Feed source stopped earlier ({Reason}); no request sent. Delete the host's fetch state to start it again.", stopReason);
            return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
        }

        // A hold of the host, also one that an enclosure answer set on a host shared with the feed, keeps the feed not due.
        DateTimeOffset due = Later(state.NextFetchAt, state.BackoffUntil);
        if (now < due)
        {
            return new FeedFetch(FeedFetchKind.NotDue, due);
        }

        DateTimeOffset? nextDay = nextPreparationStart is { } start ? this.FetchAt(feed, start) : null;
        if (state.RequestDay != today)
        {
            state = state with { RequestDay = today, RequestCount = 0 };
        }

        TimeSpan floor = Max(Floor, TimeSpan.FromSeconds(state.FeedFloor));
        RobotsCache? stored = state.RobotsGoodRead;
        RobotsTxt? rules = stored is null ? null : Rules(stored);
        if (stored is null || now - stored.FetchedAt >= RobotsCache.ReadAge || state.RobotsFailedAt is not null)
        {
            (state, FetchExchange robots, bool late) = await this.SendAsync(state, new Uri(url, RobotsPath), validators: null, CrawlDelay(rules), endBy, cancellationToken).ConfigureAwait(false);

            // A request may wait for the spacing of the last one, so the time is taken again after each send.
            now = this._time.GetUtcNow();
            if (robots.Refused)
            {
                return late
                    ? await this.LateAsync(state, now, interval, floor, nextDay, endBy, cancellationToken).ConfigureAwait(false)
                    : await this.CappedAsync(state, now, today, interval, floor, nextDay, cancellationToken).ConfigureAwait(false);
            }

            (state, RobotsDecision decision, rules) = this.ApplyRobots(state, robots, now);
            if (decision.Reply == RobotsReply.Stopped)
            {
                return await this.StoppedAsync(state, robots.Status, cancellationToken).ConfigureAwait(false);
            }

            if (decision.InUse is null || decision.HoldUntil > now)
            {
                DateTimeOffset next = Later(this.NormalNext(now, interval, floor, nextDay), decision.HoldUntil);
                await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
                this._logger.LogWarning("robots.txt answer ({Reply}) allows no feed request now; next attempt at {Next}.", decision.Reply, next);
                return new FeedFetch(FeedFetchKind.Disallowed, next);
            }

            await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
        }

        if (rules?.IsAllowed(UserAgent.ProductToken, url.PathAndQuery) == false)
        {
            DateTimeOffset next = this.NormalNext(now, interval, floor, nextDay);
            await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("robots.txt does not allow the feed path; no feed request.");
            return new FeedFetch(FeedFetchKind.Disallowed, next);
        }

        string key = url.AbsoluteUri;
        (state, FetchExchange exchange, bool sendLate) = await this.SendAsync(state, url, state.Validators.GetValueOrDefault(key), CrawlDelay(rules), endBy, cancellationToken).ConfigureAwait(false);
        now = this._time.GetUtcNow();
        if (exchange.Refused)
        {
            return sendLate
                ? await this.LateAsync(state, now, interval, floor, nextDay, endBy, cancellationToken).ConfigureAwait(false)
                : await this.CappedAsync(state, now, today, interval, floor, nextDay, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.Failure is { } failure)
        {
            return await this.BackoffAsync(state, now, floor, nextDay, failure, cancellationToken).ConfigureAwait(false);
        }

        switch (exchange.Status)
        {
            case HttpStatusCode.OK:
                return await this.FetchedAsync(state, feed, interval, now, key, exchange, floor, nextDay, cancellationToken).ConfigureAwait(false);
            case HttpStatusCode.NotModified:
            {
                DateTimeOffset next = this.NormalNext(now, interval, floor, nextDay);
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
            DateTimeOffset next = Later(now + Max(hold, floor), nextDay);
            await this._store.WriteAsync(state with { NextFetchAt = next, BackoffUntil = backoffUntil }, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("Feed answered {Status} with Retry-After; next fetch at {Next}.", (int)exchange.Status, next);
            return new FeedFetch(FeedFetchKind.Failed, next);
        }

        return await this.BackoffAsync(state, now, floor, nextDay, ((int)exchange.Status).ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    private async Task<FeedFetch> FetchedAsync(FetchState state, FeedDefinition feed, TimeSpan interval, DateTimeOffset now, string key, FetchExchange exchange, TimeSpan floor, DateTimeOffset? nextDay, CancellationToken cancellationToken)
    {
        FeedDocument document;
        try
        {
            using MemoryStream body = new(exchange.Body!, writable: false);
            document = FeedReader.Read(body, feed.Id, feed.SourceName, now, this._logger);
        }
        catch (XmlException)
        {
            return await this.BackoffAsync(state, now, floor, nextDay, UnreadableFailure, cancellationToken).ConfigureAwait(false);
        }

        Dictionary<string, FeedValidators> validators = new(state.Validators, StringComparer.Ordinal)
        {
            [key] = new FeedValidators(exchange.ETag, exchange.LastModified),
        };
        DateTimeOffset next = this.NormalNext(now, interval, Max(Floor, document.Floor), nextDay);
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
        string reason = StopReasonOf(status);
        await this._store.WriteAsync(state with { StopReason = reason }, cancellationToken).ConfigureAwait(false);
        this._logger.LogError("Feed source stopped ({Reason}): the host refused the feed. Delete the host's fetch state to start it again.", reason);
        return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
    }

    private async Task<FeedFetch> BackoffAsync(FetchState state, DateTimeOffset now, TimeSpan floor, DateTimeOffset? nextDay, string failure, CancellationToken cancellationToken)
    {
        TimeSpan interval = Backoff.Doubled(TimeSpan.FromSeconds(state.CurrentInterval));
        DateTimeOffset backoffUntil = now + interval;
        DateTimeOffset next = Later(now + Max(interval, floor), nextDay);
        await this._store.WriteAsync(state with { CurrentInterval = interval.TotalSeconds, NextFetchAt = next, BackoffUntil = backoffUntil }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Feed fetch failed ({Failure}); next fetch at {Next}.", failure, next);
        return new FeedFetch(FeedFetchKind.Failed, next);
    }

    /// <summary>The next fetch after the cap stops an attempt: the later of the next UTC midnight and the normal next fetch.</summary>
    private async Task<FeedFetch> CappedAsync(FetchState state, DateTimeOffset now, DateOnly today, TimeSpan interval, TimeSpan floor, DateTimeOffset? nextDay, CancellationToken cancellationToken)
    {
        DateTimeOffset midnight = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset next = Later(midnight, this.NormalNext(now, interval, floor, nextDay));
        await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Daily request cap of {Cap} reached; no request until {Next}.", DailyRequestCap, next);
        return new FeedFetch(FeedFetchKind.Capped, next);
    }

    /// <summary>
    /// The next fetch after a request could not end before the caller's end bound: the normal next fetch, never earlier than the
    /// backoff end; no request is sent.
    /// </summary>
    private async Task<FeedFetch> LateAsync(FetchState state, DateTimeOffset now, TimeSpan interval, TimeSpan floor, DateTimeOffset? nextDay, DateTimeOffset endBy, CancellationToken cancellationToken)
    {
        DateTimeOffset next = Later(this.NormalNext(now, interval, floor, nextDay), state.BackoffUntil);
        await this._store.WriteAsync(state with { NextFetchAt = next }, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("The next feed request cannot end before {EndBy}; no request until {Next}.", endBy, next);
        return new FeedFetch(FeedFetchKind.NotDue, next);
    }

    /// <summary>
    /// The normal next fetch: now plus the jittered interval, at least the floor; on the podcast feed the next programme day's fetch
    /// time, at least now plus the floor.
    /// </summary>
    private DateTimeOffset NormalNext(DateTimeOffset now, TimeSpan interval, TimeSpan floor, DateTimeOffset? nextDay) =>
        nextDay is { } day ? Later(now + floor, day) : now + Max(this.Jittered(interval), floor);

    /// <summary>
    /// The podcast feed's fetch time of the programme day whose preparation starts at <paramref name="preparationStart"/>: the
    /// preparation start minus the fetch lead, plus the lead × 0.1 × u with u uniform in [−1, 1], one draw of the jitter source.
    /// </summary>
    /// <param name="feed">The podcast feed.</param>
    /// <param name="preparationStart">The day's preparation start.</param>
    /// <returns>The fetch time.</returns>
    public DateTimeOffset FetchAt(FeedDefinition feed, DateTimeOffset preparationStart) =>
        DayFetchAt(feed, preparationStart, (2 * this._random.NextDouble()) - 1);

    /// <summary>
    /// The start of the podcast feed's fetch window of the programme day whose preparation starts at
    /// <paramref name="preparationStart"/>: the earliest time <see cref="FetchAt"/> gives, at u = −1.
    /// </summary>
    /// <param name="feed">The podcast feed.</param>
    /// <param name="preparationStart">The day's preparation start.</param>
    /// <returns>The window start.</returns>
    public static DateTimeOffset EarliestFetchAt(FeedDefinition feed, DateTimeOffset preparationStart) =>
        DayFetchAt(feed, preparationStart, -1);

    /// <summary>The preparation start minus the fetch lead, plus the lead × 0.1 × <paramref name="u"/>.</summary>
    private static DateTimeOffset DayFetchAt(FeedDefinition feed, DateTimeOffset preparationStart, double u)
    {
        TimeSpan fetchLead = feed.FetchLead!.Value;
        return preparationStart - fetchLead + (fetchLead * Jitter * u);
    }

    /// <summary>The base interval × uniform(1 − jitter, 1 + jitter), before the floors.</summary>
    private TimeSpan Jittered(TimeSpan interval) => interval * (1 - Jitter + (2 * Jitter * this._random.NextDouble()));

    /// <summary>
    /// Sends one GET through the shared sender; before each request, redirect hops included, the daily cap and the end bound are
    /// checked, the request waits for the spacing of the last one, and it is counted and the state written, so an open request is
    /// already counted after a restart. The spacing, the crawl delay after the start and after the end of each request, is written
    /// before and after it. Late is true when a request was refused because it could not end before the end bound.
    /// </summary>
    private async Task<(FetchState State, FetchExchange Exchange, bool Late)> SendAsync(FetchState state, Uri url, FeedValidators? validators, TimeSpan crawlDelay, DateTimeOffset endBy, CancellationToken cancellationToken)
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

        HostTurn turn = new(this, state, crawlDelay, endBy);
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(url, headers), (_, token) => turn.CountAsync(mark: null, token), (_, answered) => turn.SpacedAsync(answered, cancellationToken), cancellationToken).ConfigureAwait(false);
        return (turn.State with { LastOutcome = LastOutcome(exchange, turn.State.LastOutcome) }, exchange, turn.Late);
    }

    /// <summary>
    /// The stored outcome of the last request of an exchange: the sender's failure code, <c>transport_error</c> for any other failure,
    /// else the status the after-request hook stored. A refused exchange sent no request and keeps the stored outcome.
    /// </summary>
    private static string? LastOutcome(FetchExchange exchange, string? stored) =>
        exchange.Refused || exchange.Failure is null ? stored
        : s_senderFailures.Contains(exchange.Failure) ? exchange.Failure
        : TransportErrorOutcome;

    /// <summary>The stop reason of a 403 or a 451.</summary>
    private static string StopReasonOf(HttpStatusCode status) => status == HttpStatusCode.Forbidden ? StopReasons.Http403 : StopReasons.Http451;

    /// <summary>
    /// Applies a robots.txt reply to the host's state, for the feed and the enclosure path alike: the stored reads and the failure
    /// period; the spacing of the rules now in use, which the next request keeps, also the first one after a hold; and a capped
    /// <c>Retry-After</c> of the reply as the backoff end. It logs a <c>Crawl-delay</c> that is ignored as invalid and the review
    /// warning of a last good read in use after a server error. A stop is left to the caller.
    /// </summary>
    /// <param name="state">The host's state.</param>
    /// <param name="robots">The exchange of the robots.txt request; not a refusal.</param>
    /// <param name="now">The time of the reply.</param>
    /// <returns>The new state, the decision and the rules now in use, or null when none restrict.</returns>
    private (FetchState State, RobotsDecision Decision, RobotsTxt? Rules) ApplyRobots(FetchState state, FetchExchange robots, DateTimeOffset now)
    {
        RobotsDecision decision = RobotsPolicy.Decide(robots, state.RobotsGoodRead, state.RobotsFailedAt, now);
        RobotsTxt? rules = decision.InUse is null ? null : Rules(decision.InUse);
        state = state with
        {
            Robots = decision.Reply is RobotsReply.Rules or RobotsReply.Unavailable ? decision.GoodRead : new RobotsCache(now, RobotsStatus.Unreachable, null),
            RobotsGoodRead = decision.GoodRead,
            RobotsFailedAt = decision.FailedAt,
            NextRequestAt = decision.InUse is null ? state.NextRequestAt : now + CrawlDelay(rules),
            BackoffUntil = decision.HoldUntil > now ? decision.HoldUntil : state.BackoffUntil,
        };
        if (decision.Reply == RobotsReply.Rules && rules!.HasInvalidCrawlDelay(UserAgent.ProductToken))
        {
            this._logger.LogWarning("robots.txt gives a Crawl-delay that is not a non-negative number of seconds; it is ignored.");
        }

        if (decision.Review)
        {
            this._logger.LogWarning(
                "robots.txt answered a server error; requests to the host follow the last good read of {GoodReadAt:O}; review the source's robots.txt, licence and terms.",
                decision.InUse!.FetchedAt);
        }

        return (state, decision, rules);
    }

    /// <summary>
    /// Takes this host's request gate for an enclosure download and applies the host rules that come before its first request to the
    /// host: a stop or an open hold refuses it; robots.txt is read when due, and an answer that stops the host, holds it or allows no
    /// request refuses it; a path that the rules disallow refuses it. On a refusal the gate is released; else the caller
    /// releases it with <see cref="ReleaseEnclosureHost"/>.
    /// </summary>
    internal async Task<(EnclosureHost? Host, FetchExchange? Refusal)> OpenEnclosureHostAsync(Uri url, TimeSpan backoffStart, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        EnclosureHost? host = null;
        try
        {
            DateTimeOffset now = this._time.GetUtcNow();
            DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
            FetchState state = await this._store.ReadAsync(url.Host, cancellationToken).ConfigureAwait(false)
                ?? new FetchState(url.Host, null, now, backoffStart.TotalSeconds, 0, today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
            if (state.StopReason is { } stopReason)
            {
                this._logger.LogWarning("Enclosure host stopped earlier ({Reason}); no request sent. Delete the host's fetch state to start it again.", stopReason);
                return (null, FetchExchange.Fail(HostStoppedFailure));
            }

            if (state.BackoffUntil > now)
            {
                this._logger.LogWarning("Enclosure host held until {Until}; no request sent.", state.BackoffUntil);
                return (null, FetchExchange.Fail(HostHeldFailure));
            }

            if (state.RequestDay != today)
            {
                state = state with { RequestDay = today, RequestCount = 0 };
            }

            RobotsTxt? rules = state.RobotsGoodRead is { } stored ? Rules(stored) : null;
            if (state.RobotsGoodRead is null || now - state.RobotsGoodRead.FetchedAt >= RobotsCache.ReadAge || state.RobotsFailedAt is not null)
            {
                (state, FetchExchange robots, _) = await this.SendAsync(state, new Uri(url, RobotsPath), validators: null, CrawlDelay(rules), DateTimeOffset.MaxValue, cancellationToken).ConfigureAwait(false);
                if (robots.Refused)
                {
                    return (null, robots);
                }

                now = this._time.GetUtcNow();
                (state, RobotsDecision decision, rules) = this.ApplyRobots(state, robots, now);
                bool held = decision.HoldUntil > now;
                if (decision.Reply == RobotsReply.Stopped)
                {
                    state = state with { StopReason = StopReasonOf(robots.Status) };
                }

                await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
                if (state.StopReason is not null)
                {
                    this._logger.LogError("Enclosure host stopped ({Reason}): robots.txt was refused. Delete the host's fetch state to start it again.", state.StopReason);
                    return (null, FetchExchange.Fail(HostStoppedFailure));
                }

                if (decision.InUse is null || held)
                {
                    this._logger.LogWarning("robots.txt answer ({Reply}) allows no enclosure request now.", decision.Reply);
                    return (null, FetchExchange.Fail(held ? HostHeldFailure : RobotsDisallowedFailure));
                }
            }

            if (rules?.IsAllowed(UserAgent.ProductToken, url.PathAndQuery) == false)
            {
                this._logger.LogWarning("robots.txt does not allow the enclosure path; no request.");
                return (null, FetchExchange.Fail(RobotsDisallowedFailure));
            }

            host = new EnclosureHost(new HostTurn(this, state, CrawlDelay(rules), DateTimeOffset.MaxValue), rules, backoffStart);
            return (host, null);
        }
        finally
        {
            if (host is null)
            {
                this._gate.Release();
            }
        }
    }

    /// <summary>
    /// Applies the answer of an enclosure download to the host that sent the last request: a 200 resets the backoff to its start; a
    /// 403 or 451 stops the host; a <c>Retry-After</c>, capped, holds it; any other status or failure doubles its backoff.
    /// </summary>
    internal async Task EnclosureOutcomeAsync(EnclosureHost host, FetchExchange exchange, CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._time.GetUtcNow();
        FetchState state = host.Turn.State with { LastOutcome = LastOutcome(exchange, host.Turn.State.LastOutcome) };
        if (exchange.Failure is null && exchange.Status == HttpStatusCode.OK)
        {
            state = state with { CurrentInterval = host.BackoffStart.TotalSeconds, BackoffUntil = null };
        }
        else if (exchange.Failure is null && exchange.Status is HttpStatusCode.Forbidden or HttpStatusCode.UnavailableForLegalReasons)
        {
            state = state with { StopReason = StopReasonOf(exchange.Status) };
            this._logger.LogError("Enclosure host stopped ({Reason}): the host refused the enclosure. Delete the host's fetch state to start it again.", state.StopReason);
        }
        else if (exchange.Failure is null && exchange.RetryAfter is { } retryAfter)
        {
            state = state with { BackoffUntil = now + Min(retryAfter, RetryAfter.Cap) };
            this._logger.LogWarning("Enclosure answered {Status} with Retry-After; host held until {Until}.", (int)exchange.Status, state.BackoffUntil);
        }
        else
        {
            TimeSpan backoff = Backoff.Doubled(TimeSpan.FromSeconds(state.CurrentInterval));
            state = state with { CurrentInterval = backoff.TotalSeconds, BackoffUntil = now + backoff };
            this._logger.LogWarning("Enclosure request failed ({Status}, {Failure}); host held until {Until}.", (int)exchange.Status, exchange.Failure ?? "none", state.BackoffUntil);
        }

        await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A host open for an enclosure download: its request turn, the robots.txt rules in use and where its backoff starts.</summary>
    /// <param name="Turn">The request turn of the host.</param>
    /// <param name="Rules">The robots.txt rules in use, or null when none restrict.</param>
    /// <param name="BackoffStart">The start and reset value of the host's doubled backoff.</param>
    internal sealed record EnclosureHost(HostTurn Turn, RobotsTxt? Rules, TimeSpan BackoffStart);

    /// <summary>
    /// The per-host rules of each request of one send, redirect hops included: the daily cap is checked; a request whose earliest send
    /// time (now, the spacing end or the backoff end) plus <c>Feed:RequestTimeout</c> is not before the end bound is refused with no
    /// wait; the request waits for the spacing of the last one, an optional mark runs, and the request is counted and the state written,
    /// so an open request is already counted after a restart. The spacing, the crawl delay after the start and after the end of each
    /// request, is written before and after it.
    /// </summary>
    /// <param name="provider">The provider of the host.</param>
    /// <param name="state">The host's state before the send.</param>
    /// <param name="crawlDelay">The crawl delay of the rules in use.</param>
    /// <param name="endBy">The time by which each request must end; <see cref="DateTimeOffset.MaxValue"/> for none.</param>
    internal sealed class HostTurn(FetchEtiquette provider, FetchState state, TimeSpan crawlDelay, DateTimeOffset endBy)
    {
        /// <summary>Gets the provider of the host.</summary>
        public FetchEtiquette Provider => provider;

        /// <summary>Gets the host's state as last written.</summary>
        public FetchState State { get; private set; } = state;

        /// <summary>Gets a value indicating whether a request was refused because it could not end before the end bound.</summary>
        public bool Late { get; private set; }

        /// <summary>Admits one request: false at the daily cap or past the end bound, with no wait and no mark.</summary>
        /// <param name="mark">Runs after the spacing wait and before the request is counted; null for none.</param>
        /// <param name="cancellationToken">The caller's token.</param>
        /// <returns>Whether the request may be sent.</returns>
        public async Task<bool> CountAsync(Func<CancellationToken, Task>? mark, CancellationToken cancellationToken)
        {
            if (this.State.RequestCount >= DailyRequestCap)
            {
                return false;
            }

            DateTimeOffset now = provider._time.GetUtcNow();
            DateTimeOffset earliest = Later(Later(now, this.State.NextRequestAt), this.State.BackoffUntil);
            if (endBy - earliest <= provider._settings.Value.RequestTimeout)
            {
                this.Late = true;
                return false;
            }

            if (this.State.NextRequestAt - now is { } wait && wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, provider._time, cancellationToken).ConfigureAwait(false);
            }

            if (mark is not null)
            {
                await mark(cancellationToken).ConfigureAwait(false);
            }

            DateTimeOffset sentAt = provider._time.GetUtcNow();
            this.State = this.State with { RequestCount = this.State.RequestCount + 1, NextRequestAt = sentAt + crawlDelay, LastRequestAt = sentAt };
            await provider._store.WriteAsync(this.State, cancellationToken).ConfigureAwait(false);
            return true;
        }

        /// <summary>Writes the spacing and the outcome after a request ended.</summary>
        /// <param name="answered">The status of the answer, or null when none arrived (a transport failure).</param>
        /// <param name="cancellationToken">The caller's token.</param>
        /// <returns>A task that completes when the state is written.</returns>
        public Task SpacedAsync(HttpStatusCode? answered, CancellationToken cancellationToken)
        {
            string outcome = answered is { } status ? ((int)status).ToString("D3", CultureInfo.InvariantCulture) : TransportErrorOutcome;
            this.State = this.State with { NextRequestAt = provider._time.GetUtcNow() + crawlDelay, LastOutcome = outcome };
            return provider._store.WriteAsync(this.State, cancellationToken);
        }
    }
}
