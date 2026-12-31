// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Xml;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Personas;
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

    /// <summary>
    /// robots.txt cannot be read or holds requests with <c>Retry-After</c>: no feed request. Or it disallows the path of the feed or of a
    /// redirect: no request for that path. For a podcast feed this was the fetch for the block.
    /// </summary>
    Disallowed,

    /// <summary>
    /// robots.txt holds a podcast feed with a <c>Retry-After</c> that ends before the preparation start of the block: no feed request yet, and
    /// the block has one more attempt at the end of the hold.
    /// </summary>
    Held,
}

/// <summary>The result of one fetch attempt.</summary>
/// <param name="Kind">What the attempt did.</param>
/// <param name="NextFetchAt">The earliest next attempt.</param>
/// <param name="Document">The parsed body of a <see cref="FeedFetchKind.Fetched"/> attempt, else null.</param>
internal sealed record FeedFetch(FeedFetchKind Kind, DateTimeOffset NextFetchAt, FeedDocument? Document = null);

/// <summary>
/// The fetch etiquette provider of one host, from <see cref="FetchEtiquetteRegistry"/>; a fetch of one of its feeds takes the values and
/// the stored schedule of that feed, and an enclosure download follows the host rules only: the host's request gate, stop, holds,
/// robots.txt, daily cap and request spacing. One request at a time; the User-Agent <c>LabRadio/&lt;major.minor.patch&gt;
/// (+&lt;info-url&gt;)</c>; gzip; conditional GET; the jittered interval raised to the floors; <c>Retry-After</c> or a doubled interval
/// after an error; a stop on 403 or 451; a daily cap; redirects by hand, only to <c>https</c> on the feed host. A 404 or 410 of a feed
/// is the one error that holds that feed alone: its own doubled wait, up to a cap, which a good fetch ends. Decompressed bodies have a
/// size cap. robots.txt is decided by <see cref="RobotsPolicy"/>: a good read holds for 24 h; after a server error or a failed read it
/// is read again at each attempt; a 403 or 451 on it stops the host, except a 403 on a host that serves only enclosures, which restricts
/// nothing there and is read again before the first request once the host serves a feed; its <c>Retry-After</c> holds the next attempt;
/// a feed fetch under the stored read after a server error logs a review warning; its <c>Crawl-delay</c>, capped, spaces every request
/// to the host. Every rule value is a policy constant here or in the shared policy. The end of each <c>Retry-After</c> or
/// doubled-interval hold, of the feed or of robots.txt, is kept as the backoff end, without the floors, so the next fetch is never
/// earlier; a 200 or a 304 clears it. A podcast feed has no configured interval: its interval for the floors and the doubled backoff is
/// one day, and after every outcome its next fetch is the fetch time of the next block that needs one, the preparation start minus the fetch
/// lead jittered by ±10 % of the lead, never earlier than the backoff end or the floors; only after the first hold from robots.txt for a
/// block that ends before the caller's end bound it is the end of the hold. A block has one fetch, also one that ended at robots.txt, and a
/// block before the last one fetched for gets none. A feed request is sent only when it can end before that bound. The
/// per-host state lives in <see cref="FetchStateStore"/>, so a restart keeps every rule of this class.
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

    /// <summary>The failure of an enclosure download that its time limit ended.</summary>
    public const string TimeLimitFailure = "time_limit";

    /// <summary>The floor of every next-fetch wait, 30 min (policy value).</summary>
    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(30);

    /// <summary>The start of the doubled backoff on a host that serves enclosures and no feed, 30 min (policy value).</summary>
    public static readonly TimeSpan EnclosureBackoffStart = TimeSpan.FromMinutes(30);

    private const string IfNoneMatch = "If-None-Match";
    private const string IfModifiedSince = "If-Modified-Since";
    private const string UnreadableFailure = "unreadable_body";

    /// <summary>The stored outcome of a request that ended in a timeout or a transport failure, whatever the exception.</summary>
    private const string TransportErrorOutcome = "transport_error";

    private readonly IHttpClientFactory _httpFactory;
    private readonly FetchStateStore _store;
    private readonly IOptions<FeedSettings> _settings;
    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly NewsroomStatus _newsroom;
    private readonly ILogger<FetchEtiquette> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _userAgent;
    private readonly bool _audioOnly;

    /// <summary>Initializes a new instance of the <see cref="FetchEtiquette"/> class.</summary>
    /// <param name="httpFactory">The factory of the named feed client.</param>
    /// <param name="store">The per-host fetch state.</param>
    /// <param name="settings">The feed settings.</param>
    /// <param name="time">The clock of every rule.</param>
    /// <param name="random">The source of the jitter.</param>
    /// <param name="newsroom">The status of the newsroom, which takes the reports of the feed reads.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="shortestInterval">The shortest interval of the feeds of the host; null on a host that serves only enclosures.</param>
    public FetchEtiquette(IHttpClientFactory httpFactory, FetchStateStore store, IOptions<FeedSettings> settings, TimeProvider time, Random random, NewsroomStatus newsroom, ILogger<FetchEtiquette> logger, TimeSpan? shortestInterval)
    {
        this._httpFactory = httpFactory;
        this._store = store;
        this._settings = settings;
        this._time = time;
        this._random = random;
        this._newsroom = newsroom;
        this._logger = logger;
        this._userAgent = UserAgent.Format(typeof(FetchEtiquette).Assembly, settings.Value.InfoUrl);
        this._audioOnly = shortestInterval is null;
        this.BackoffStart = shortestInterval ?? EnclosureBackoffStart;
    }

    /// <summary>Gets the start and reset value of the host's doubled backoff.</summary>
    public TimeSpan BackoffStart { get; }

    /// <summary>Makes one fetch attempt of a news feed on this provider's host under the etiquette; one attempt at a time.</summary>
    /// <param name="feed">The news feed: its URL, interval, role, id and source name.</param>
    /// <param name="endBy">
    /// The time by which every request of the attempt must end: a request, the robots.txt read included, is sent only when its earliest
    /// send time plus <c>Feed:RequestTimeout</c> is before it, else the attempt sends nothing more and is not due. A news feed passes
    /// <see cref="DateTimeOffset.MaxValue"/> for no bound.
    /// </param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    /// <exception cref="ArgumentException">The feed is a podcast feed, which needs the preparation start of the next block.</exception>
    public Task<FeedFetch> FetchNewsFeedAsync(FeedDefinition feed, DateTimeOffset endBy, CancellationToken cancellationToken)
    {
        if (feed.Role == FeedRole.Podcast)
        {
            throw new ArgumentException("A podcast feed is fetched with the preparation start of the next block.", nameof(feed));
        }

        return this.FetchAsync(feed, blockId: null, endBy, nextPreparationStart: null, isAfterRobotsHold: false, cancellationToken);
    }

    /// <summary>
    /// Makes one fetch attempt of a podcast feed on this provider's host under the etiquette; one attempt at a time. After every
    /// outcome its next fetch is the fetch time of the next block, drawn from <paramref name="nextPreparationStart"/>; only after the first
    /// hold from robots.txt that ends before <paramref name="preparationStart"/> it is the end of the hold.
    /// </summary>
    /// <param name="feed">The podcast feed: its URL, fetch lead, role, id and source name.</param>
    /// <param name="blockId">The id of the block that the fetch is for, stored with its first request for the feed, or when robots.txt ends it.</param>
    /// <param name="preparationStart">
    /// The preparation start of the block: every request of the attempt, the robots.txt read included, is sent only when its earliest send time
    /// plus <c>Feed:RequestTimeout</c> is before it, else the attempt sends nothing more and is not due.
    /// </param>
    /// <param name="nextPreparationStart">The preparation start of the next block that needs a fetch.</param>
    /// <param name="isAfterRobotsHold">Whether an earlier attempt for the block was <see cref="FeedFetchKind.Held"/>: another hold ends its fetch.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>What the attempt did and when the next may run.</returns>
    /// <exception cref="ArgumentException">The feed is a news feed, which has its own interval and no block.</exception>
    public Task<FeedFetch> FetchPodcastFeedAsync(FeedDefinition feed, string blockId, DateTimeOffset preparationStart, DateTimeOffset nextPreparationStart, bool isAfterRobotsHold, CancellationToken cancellationToken)
    {
        if (feed.Role != FeedRole.Podcast)
        {
            throw new ArgumentException("A news feed is fetched with its end bound only.", nameof(feed));
        }

        return this.FetchAsync(feed, blockId, preparationStart, nextPreparationStart, isAfterRobotsHold, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose() => this._gate.Dispose();

    /// <summary>
    /// The sender of an enclosure download: the enclosure client with the radio's User-Agent, no time limit of its own, so the
    /// token of the download, which has its time limit, bounds the headers and the body.
    /// </summary>
    /// <param name="redirectLimit">The most redirects followed.</param>
    /// <param name="maxBodyBytes">The most bytes of the body.</param>
    /// <returns>The sender.</returns>
    internal EtiquetteSender EnclosureSender(int redirectLimit, int maxBodyBytes) =>
        new(this._httpFactory.CreateClient(EnclosureHttpClientName), this._time, this._userAgent, redirectLimit, maxBodyBytes, Timeout.InfiniteTimeSpan);

    /// <summary>Releases this host's request gate that <see cref="OpenEnclosureHostAsync"/> took for an enclosure download.</summary>
    internal void ReleaseEnclosureHost() => this._gate.Release();

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Interval(FeedDefinition feed) => feed.Interval ?? FeedDefinition.PodcastInterval;

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset? b) => b > a ? b.Value : a;

    /// <summary>
    /// Whether a podcast feed has had its fetch for a block: the last one was for it or for a later block, whose id sorts after it. A lasting
    /// show has one fetch a day, so one for any block of the day or of a later day counts: that holds also when the on-air hours have moved
    /// since. An id that is not that of a block says nothing about the blocks of a dated show.
    /// </summary>
    private static bool HasHadFetch(FeedDefinition feed, FeedFetchState schedule, string blockId) =>
        schedule.LastFetchFor is { } last
        && (feed.Kind == ShowKind.Lasting
            ? ProgrammeIds.DateOf(last) >= ProgrammeIds.DateOf(blockId)
            : ProgrammeIds.IsBlock(last) && string.CompareOrdinal(last, blockId) >= 0);

    private async Task<FeedFetch> FetchAsync(FeedDefinition feed, string? blockId, DateTimeOffset endBy, DateTimeOffset? nextPreparationStart, bool isAfterRobotsHold, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.AttemptAsync(feed, blockId, endBy, nextPreparationStart, isAfterRobotsHold, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async Task<FeedFetch> AttemptAsync(FeedDefinition feed, string? blockId, DateTimeOffset endBy, DateTimeOffset? nextPreparationStart, bool isAfterRobotsHold, CancellationToken cancellationToken)
    {
        Uri url = feed.Url;
        string key = url.AbsoluteUri;
        DateTimeOffset now = this._time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        FetchState state = await this.LoadAsync(url.Host, now, cancellationToken).ConfigureAwait(false);
        if (state.StopReason is { } stopReason)
        {
            this._logger.LogWarning("Feed source stopped earlier ({Reason}): no request sent for {FeedId}. Delete the host's fetch state to start it again.", stopReason, feed.Id);
            return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
        }

        FeedFetchState schedule = state.Feed(key) ?? new FeedFetchState(now, 0);
        TimeSpan floor = Max(Floor, TimeSpan.FromSeconds(schedule.FeedFloor));

        // A block has one fetch. For another block a stored next fetch outside the windows of this one and the next is left from before a
        // downtime, a floor or a change of the timetable; then only the floor holds the podcast feed. It counts from the last request for the
        // feed or from a failed read of robots.txt, which the next attempt repeats. The end of a hold may come before it.
        DateTimeOffset allowed = schedule.NextFetchAt;
        bool hasHadFetch = blockId is not null && HasHadFetch(feed, schedule, blockId);
        if (hasHadFetch)
        {
            allowed = Later(allowed, endBy);
        }
        else if (nextPreparationStart is { } nextStart && schedule.LastRequestAt is { } lastRequest
            && allowed != state.BackoffUntil && !IsInWindow(feed, endBy, allowed) && !IsInWindow(feed, nextStart, allowed))
        {
            allowed = Later(lastRequest, state.Robots is { Status: RobotsStatus.Unreachable } failed ? failed.FetchedAt : null) + floor;
        }

        // A hold of the host, also one that another feed or an enclosure of the host got, keeps the feed not due.
        DateTimeOffset due = Later(allowed, state.BackoffUntil);
        if (now < due)
        {
            if (due >= endBy && blockId is not null && !hasHadFetch)
            {
                this._logger.LogWarning("Feed {FeedId} is held until {Until}, past the preparation start; no request before this preparation.", feed.Id, due);
            }

            return new FeedFetch(FeedFetchKind.NotDue, due);
        }

        // The work begins here and not before: neither a feed that waits nor one that is stopped is read.
        using PersonaWork work = this._newsroom.NoBlock.Begin(PersonaId.FeedIntake);
        DateTimeOffset? nextBlock = nextPreparationStart is { } start ? this.FetchAt(feed, start) : null;
        FeedFetch fetch = await this.ReadDueAsync(state.ForDay(today).WithFeed(key, schedule), feed, blockId, now, floor, nextBlock, endBy, isAfterRobotsHold, cancellationToken).ConfigureAwait(false);
        switch (fetch.Kind)
        {
            case FeedFetchKind.Fetched:
                work.Add(fetch.Document!.Items.Count);
                work.Done();
                break;
            case FeedFetchKind.NotModified:
                work.Done();
                break;
            case FeedFetchKind.Capped or FeedFetchKind.NotDue:
                // The host did nothing wrong: the rules of this class allow no more requests now.
                work.Undo();
                break;
        }

        return fetch;
    }

    /// <summary>
    /// Reads a feed that is due: robots.txt first when its read is due, then the feed. Each outcome is written into the state of the host
    /// with the next fetch of the feed; not due means here that a request could not end before the caller's end bound.
    /// </summary>
    private async Task<FeedFetch> ReadDueAsync(FetchState state, FeedDefinition feed, string? blockId, DateTimeOffset now, TimeSpan floor, DateTimeOffset? nextBlock, DateTimeOffset endBy, bool isAfterRobotsHold, CancellationToken cancellationToken)
    {
        Uri url = feed.Url;
        string key = url.AbsoluteUri;
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        RobotsCache? stored = state.RobotsGoodRead;
        RobotsTxt? rules = stored?.Rules();
        if (state.IsRobotsReadDue(now))
        {
            (state, FetchExchange robots, bool late) = await this.SendAsync(state, new Uri(url, RobotsPolicy.RobotsPath), validators: null, rules, endBy, cancellationToken).ConfigureAwait(false);

            // A request may wait for the spacing of the last one, so the time is taken again after each send.
            now = this._time.GetUtcNow();
            if (robots.Refused)
            {
                return late
                    ? await this.LateAsync(state, feed, now, floor, nextBlock, endBy, cancellationToken).ConfigureAwait(false)
                    : await this.CappedAsync(state, feed, now, today, floor, nextBlock, cancellationToken).ConfigureAwait(false);
            }

            (state, RobotsDecision decision, rules) = this.ApplyRobots(state, robots, now, feed.Id);
            if (decision.Reply == RobotsReply.Stopped)
            {
                return await this.StoppedAsync(state, feed, StopReasons.Of(robots.Status)!, cancellationToken).ConfigureAwait(false);
            }

            if (decision.InUse is null || decision.HoldUntil > now)
            {
                // No request for the podcast feed was sent for this block, so its fetch is not lost when the first hold ends in time. Every
                // other end is a failed fetch, which is not made again for the block, also not after a restart.
                bool endsInTime = nextBlock is not null && decision.HoldUntil > now && decision.HoldUntil < endBy;
                bool isHeld = endsInTime && !isAfterRobotsHold;
                DateTimeOffset next = isHeld ? decision.HoldUntil!.Value : Later(this.NormalNext(now, feed, floor, nextBlock), decision.HoldUntil);
                state = isHeld ? state : state.WithFeed(key, state.Feeds![key] with { LastFetchFor = blockId });
                await this.WriteNextAsync(state, key, next, cancellationToken).ConfigureAwait(false);
                this._logger.LogWarning("robots.txt answer ({Reply}) allows no request for {FeedId} now; next attempt at {Next}.", decision.Reply, feed.Id, next);
                if (endsInTime && isAfterRobotsHold)
                {
                    this._logger.LogWarning("robots.txt holds {FeedId} a second time: no further attempt before this preparation.", feed.Id);
                }

                return new FeedFetch(isHeld ? FeedFetchKind.Held : FeedFetchKind.Disallowed, next);
            }

            await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
        }

        (state, FetchExchange exchange, bool sendLate) = await this.SendAsync(state, url, state.Validators.GetValueOrDefault(key), rules, endBy, cancellationToken, feed, blockId).ConfigureAwait(false);
        now = this._time.GetUtcNow();
        if (exchange.Failure == RobotsPolicy.DisallowedFailure)
        {
            DateTimeOffset next = this.NormalNext(now, feed, floor, nextBlock);
            await this.WriteNextAsync(state, key, next, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("robots.txt does not allow the path of {FeedId}, or a path that it redirects to; no request for that path.", feed.Id);
            return new FeedFetch(FeedFetchKind.Disallowed, next);
        }

        if (exchange.Refused)
        {
            return sendLate
                ? await this.LateAsync(state, feed, now, floor, nextBlock, endBy, cancellationToken).ConfigureAwait(false)
                : await this.CappedAsync(state, feed, now, today, floor, nextBlock, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.Failure is { } failure)
        {
            return await this.BackoffAsync(state, feed, now, floor, nextBlock, failure, cancellationToken).ConfigureAwait(false);
        }

        if (StopReasons.Of(exchange.Status) is { } refusal)
        {
            return await this.StoppedAsync(state, feed, refusal, cancellationToken).ConfigureAwait(false);
        }

        switch (exchange.Status)
        {
            case HttpStatusCode.OK:
                return await this.FetchedAsync(state, feed, now, key, exchange, floor, nextBlock, cancellationToken).ConfigureAwait(false);
            case HttpStatusCode.NotModified:
            {
                DateTimeOffset next = this.NormalNext(now, feed, floor, nextBlock);
                state = state.WithFeed(key, state.Feeds![key] with { GoneInterval = null });
                await this.WriteNextAsync(state with { CurrentInterval = this.BackoffStart.TotalSeconds, BackoffUntil = null }, key, next, cancellationToken).ConfigureAwait(false);
                return new FeedFetch(FeedFetchKind.NotModified, next);
            }

            case HttpStatusCode.NotFound or HttpStatusCode.Gone:
                return await this.GoneAsync(state, feed, now, exchange, floor, nextBlock, cancellationToken).ConfigureAwait(false);
        }

        if (exchange.RetryAfter is { } retryAfter)
        {
            TimeSpan hold = RetryAfter.Capped(retryAfter);
            DateTimeOffset backoffUntil = now + hold;
            DateTimeOffset next = Later(now + Max(hold, floor), nextBlock);
            await this.WriteNextAsync(state with { BackoffUntil = backoffUntil }, key, next, cancellationToken).ConfigureAwait(false);
            this._logger.LogWarning("Feed {FeedId} answered {Status} with Retry-After; next fetch at {Next}.", feed.Id, (int)exchange.Status, next);
            return new FeedFetch(FeedFetchKind.Failed, next);
        }

        return await this.BackoffAsync(state, feed, now, floor, nextBlock, ((int)exchange.Status).ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    private async Task<FeedFetch> FetchedAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, string key, FetchExchange exchange, TimeSpan floor, DateTimeOffset? nextBlock, CancellationToken cancellationToken)
    {
        FeedDocument document;
        try
        {
            using MemoryStream body = new(exchange.Body!, writable: false);
            document = FeedReader.Read(body, feed.Id, feed.SourceName, now, this._logger);
        }
        catch (XmlException)
        {
            return await this.BackoffAsync(state, feed, now, floor, nextBlock, UnreadableFailure, cancellationToken).ConfigureAwait(false);
        }

        Dictionary<string, FeedValidators> validators = new(state.Validators, StringComparer.Ordinal)
        {
            [key] = new FeedValidators(exchange.ETag, exchange.LastModified),
        };
        DateTimeOffset next = this.NormalNext(now, feed, Max(Floor, document.Floor), nextBlock);
        state = state.WithFeed(key, state.Feeds![key] with { FeedFloor = document.Floor.TotalSeconds, GoneInterval = null });
        await this.WriteNextAsync(state with { CurrentInterval = this.BackoffStart.TotalSeconds, Validators = validators, BackoffUntil = null }, key, next, cancellationToken).ConfigureAwait(false);
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation("Feed {FeedId} fetched: {Count} items; next fetch at {Next}.", feed.Id, document.Items.Count, next);
        }

        return new FeedFetch(FeedFetchKind.Fetched, next, document);
    }

    /// <summary>Stops the host, with all its feeds and enclosures, on a 403 or 451 of a feed or of robots.txt.</summary>
    private async Task<FeedFetch> StoppedAsync(FetchState state, FeedDefinition feed, string reason, CancellationToken cancellationToken)
    {
        await this._store.WriteAsync(state with { StopReason = reason }, cancellationToken).ConfigureAwait(false);
        this._logger.LogError("Feed source stopped ({Reason}): the host refused {FeedId}. Delete the host's fetch state to start it again.", reason, feed.Id);
        return new FeedFetch(FeedFetchKind.Stopped, DateTimeOffset.MaxValue);
    }

    /// <summary>
    /// The next fetch of a feed that is gone (404 or 410): its own wait, doubled at each such answer, or on a podcast feed the next block,
    /// while the host's backoff stays as it is. A <c>Retry-After</c> of the answer still holds the host, and the feed waits at least as long.
    /// </summary>
    private async Task<FeedFetch> GoneAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, FetchExchange exchange, TimeSpan floor, DateTimeOffset? nextBlock, CancellationToken cancellationToken)
    {
        string key = feed.Url.AbsoluteUri;
        FeedFetchState schedule = state.Feeds![key];
        TimeSpan wait = Backoff.Doubled(schedule.GoneInterval is { } last ? TimeSpan.FromSeconds(last) : Interval(feed));
        DateTimeOffset? backoffUntil = exchange.RetryAfter is { } retryAfter ? now + RetryAfter.Capped(retryAfter) : state.BackoffUntil;
        DateTimeOffset next = Later(nextBlock is { } block ? Later(now + floor, block) : now + Max(wait, floor), backoffUntil);
        state = state.WithFeed(key, schedule with { GoneInterval = wait.TotalSeconds });
        await this.WriteNextAsync(state with { BackoffUntil = backoffUntil }, key, next, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Feed {FeedId} is gone ({Status}); it alone waits until {Next}.", feed.Id, (int)exchange.Status, next);
        return new FeedFetch(FeedFetchKind.Failed, next);
    }

    /// <summary>
    /// Doubles the backoff of the host after an error; the feed waits at least that long, and a news feed at least its own interval, which
    /// is longer than the backoff when another feed of the host has a shorter one.
    /// </summary>
    private async Task<FeedFetch> BackoffAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, TimeSpan floor, DateTimeOffset? nextBlock, string failure, CancellationToken cancellationToken)
    {
        TimeSpan interval = this.DoubledBackoff(state);
        DateTimeOffset backoffUntil = now + interval;
        DateTimeOffset next = Later(now + Max(Max(interval, floor), feed.Interval ?? TimeSpan.Zero), nextBlock);
        await this.WriteNextAsync(state with { CurrentInterval = interval.TotalSeconds, BackoffUntil = backoffUntil }, feed.Url.AbsoluteUri, next, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Feed fetch failed ({Failure}) for {FeedId}; next fetch at {Next}.", failure, feed.Id, next);
        return new FeedFetch(FeedFetchKind.Failed, next);
    }

    /// <summary>
    /// The next backoff of the host: twice the present one, which is at least the start of the host. A host that served only audio before
    /// it got a feed has a shorter one in its state.
    /// </summary>
    private TimeSpan DoubledBackoff(FetchState state) => Backoff.Doubled(Max(TimeSpan.FromSeconds(state.CurrentInterval), this.BackoffStart));

    /// <summary>The next fetch after the cap stops an attempt: the later of the next UTC midnight and the normal next fetch.</summary>
    private async Task<FeedFetch> CappedAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, DateOnly today, TimeSpan floor, DateTimeOffset? nextBlock, CancellationToken cancellationToken)
    {
        DateTimeOffset midnight = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset next = Later(midnight, this.NormalNext(now, feed, floor, nextBlock));
        await this.WriteNextAsync(state, feed.Url.AbsoluteUri, next, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("Daily request cap of {Cap} reached; no request for {FeedId} until {Next}.", DailyRequestCap, feed.Id, next);
        return new FeedFetch(FeedFetchKind.Capped, next);
    }

    /// <summary>
    /// The next fetch after a request could not end before the caller's end bound: the normal next fetch, never earlier than the
    /// backoff end; no request is sent.
    /// </summary>
    private async Task<FeedFetch> LateAsync(FetchState state, FeedDefinition feed, DateTimeOffset now, TimeSpan floor, DateTimeOffset? nextBlock, DateTimeOffset endBy, CancellationToken cancellationToken)
    {
        DateTimeOffset next = Later(this.NormalNext(now, feed, floor, nextBlock), state.BackoffUntil);
        await this.WriteNextAsync(state, feed.Url.AbsoluteUri, next, cancellationToken).ConfigureAwait(false);
        this._logger.LogWarning("The next request for {FeedId} cannot end before {EndBy}; no request until {Next}.", feed.Id, endBy, next);
        return new FeedFetch(FeedFetchKind.NotDue, next);
    }

    /// <summary>
    /// The normal next fetch: now plus the jittered interval, at least the floor; on a podcast feed the fetch time of
    /// the next block, at least now plus the floor.
    /// </summary>
    private DateTimeOffset NormalNext(DateTimeOffset now, FeedDefinition feed, TimeSpan floor, DateTimeOffset? nextBlock) =>
        nextBlock is { } block ? Later(now + floor, block) : now + Max(this.Jittered(Interval(feed)), floor);

    /// <summary>Writes the state of the host with a new next fetch of one of its feeds.</summary>
    private Task WriteNextAsync(FetchState state, string key, DateTimeOffset next, CancellationToken cancellationToken) =>
        this._store.WriteAsync(state.WithFeed(key, state.Feeds![key] with { NextFetchAt = next }), cancellationToken);

    /// <summary>
    /// Reads the state of the host, or starts a new one. On a host that serves a feed, a good robots.txt read that stands for a 403 of the
    /// time when the host served only enclosures is dropped, so robots.txt is read before the next request.
    /// </summary>
    private async Task<FetchState> LoadAsync(string host, DateTimeOffset now, CancellationToken cancellationToken)
    {
        FetchState state = await this._store.ReadAsync(host, cancellationToken).ConfigureAwait(false)
            ?? FetchState.New(host, now, this.BackoffStart);
        return state.RobotsForbidden == true && !this._audioOnly ? state with { RobotsGoodRead = null, RobotsForbidden = null } : state;
    }

    /// <summary>
    /// The podcast feed's fetch time for the block whose preparation starts at <paramref name="preparationStart"/>: the
    /// preparation start minus the fetch lead, plus the lead × 0.1 × u with u uniform in [−1, 1], one draw of the jitter source.
    /// </summary>
    /// <param name="feed">The podcast feed.</param>
    /// <param name="preparationStart">The preparation start of the block.</param>
    /// <returns>The fetch time.</returns>
    public DateTimeOffset FetchAt(FeedDefinition feed, DateTimeOffset preparationStart) =>
        BlockFetchAt(feed, preparationStart, (2 * this._random.NextDouble()) - 1);

    /// <summary>
    /// The start of the podcast feed's fetch window for the block whose preparation starts at
    /// <paramref name="preparationStart"/>: the earliest time <see cref="FetchAt"/> gives, at u = −1.
    /// </summary>
    /// <param name="feed">The podcast feed.</param>
    /// <param name="preparationStart">The preparation start of the block.</param>
    /// <returns>The window start.</returns>
    public static DateTimeOffset EarliestFetchAt(FeedDefinition feed, DateTimeOffset preparationStart) =>
        BlockFetchAt(feed, preparationStart, -1);

    /// <summary>Whether <see cref="FetchAt"/> can give a time for the block whose preparation starts at <paramref name="preparationStart"/>.</summary>
    /// <param name="feed">The podcast feed.</param>
    /// <param name="preparationStart">The preparation start of the block.</param>
    /// <param name="at">The time.</param>
    /// <returns>True from u = −1 to u = 1, both included.</returns>
    public static bool IsInWindow(FeedDefinition feed, DateTimeOffset preparationStart, DateTimeOffset at) =>
        at >= EarliestFetchAt(feed, preparationStart) && at <= BlockFetchAt(feed, preparationStart, 1);

    /// <summary>The preparation start minus the fetch lead, plus the lead × 0.1 × <paramref name="u"/>.</summary>
    private static DateTimeOffset BlockFetchAt(FeedDefinition feed, DateTimeOffset preparationStart, double u)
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
    /// before and after it. Late is true when a request was refused because it could not end before the end bound. A request for a feed is
    /// also stored in the state of the feed, and a redirect of it to another host is logged; a path that the robots.txt rules in use
    /// disallow, also that of a redirect hop, gets no request and is the failure <see cref="RobotsPolicy.DisallowedFailure"/>. A read
    /// of robots.txt keeps only the crawl delay of the rules.
    /// </summary>
    private async Task<(FetchState State, FetchExchange Exchange, bool Late)> SendAsync(FetchState state, Uri url, FeedValidators? validators, RobotsTxt? rules, DateTimeOffset endBy, CancellationToken cancellationToken, FeedDefinition? feed = null, string? blockId = null)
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

        string? feedUrl = feed?.Url.AbsoluteUri;
        HostTurn turn = new(this, state, RobotsPolicy.CrawlDelay(rules, TimeSpan.Zero), endBy, feedUrl, blockId);
        bool disallowed = false;
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(url, headers, feed is null ? null : HopAllowed), BeforeAsync, (_, answered) => turn.SpacedAsync(answered, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (disallowed)
        {
            // Nothing was sent to the path, so the state keeps the outcome of the last request.
            return (turn.State, FetchExchange.Fail(RobotsPolicy.DisallowedFailure), turn.Late);
        }

        return (exchange.Refused ? turn.State : turn.State.WithOutcome(LastOutcome(exchange, turn.State.LastOutcome), feedUrl), exchange, turn.Late);

        async Task<bool> BeforeAsync(Uri next, CancellationToken token)
        {
            disallowed = feed is not null && rules?.IsAllowed(UserAgent.ProductToken, next.PathAndQuery) == false;
            return !disallowed && await turn.CountAsync(mark: null, token).ConfigureAwait(false);
        }

        bool HopAllowed(Uri from, Uri to)
        {
            bool sameHost = string.Equals(from.Host, to.Host, StringComparison.OrdinalIgnoreCase);
            if (!sameHost)
            {
                this._logger.LogWarning("Feed {FeedId} redirects to another host, {Host}; the redirect is not followed.", feed.Id, to.Host);
            }

            return sameHost;
        }
    }

    /// <summary>
    /// The stored outcome of the last request of an exchange: the code of a rule failure, <c>transport_error</c> for any other failure,
    /// else the status the after-request hook stored. A refused exchange sent no request and keeps the stored outcome.
    /// </summary>
    private static string? LastOutcome(FetchExchange exchange, string? stored) =>
        exchange.Refused || exchange.Failure is null ? stored
        : exchange.FailureKind == FetchFailureKind.Rule ? exchange.Failure
        : TransportErrorOutcome;

    /// <summary>
    /// Applies a robots.txt reply to the host's state, for the feed and the enclosure path alike: the stored reads and the failure
    /// period; the spacing of the rules now in use, which the next request keeps, also the first one after a hold; and a capped
    /// <c>Retry-After</c> of the reply as the backoff end. It logs a <c>Crawl-delay</c> that is ignored as invalid and the review
    /// warning of a last good read in use after a server error. A 403 that restricts nothing is marked, for the day the host serves a
    /// feed. A stop is left to the caller.
    /// </summary>
    /// <param name="state">The host's state.</param>
    /// <param name="robots">The exchange of the robots.txt request; not a refusal.</param>
    /// <param name="now">The time of the reply.</param>
    /// <param name="subject">What the log lines name: the feed id, or the host of an enclosure.</param>
    /// <returns>The new state, the decision and the rules now in use, or null when none restrict.</returns>
    private (FetchState State, RobotsDecision Decision, RobotsTxt? Rules) ApplyRobots(FetchState state, FetchExchange robots, DateTimeOffset now, string subject)
    {
        RobotsDecision decision = RobotsPolicy.Decide(robots, state.RobotsGoodRead, state.RobotsFailedAt, now, this._audioOnly);
        bool goodRead = decision.Reply is RobotsReply.Rules or RobotsReply.Unavailable;
        RobotsTxt? rules = decision.InUse?.Rules();
        state = state with
        {
            Robots = goodRead ? decision.GoodRead : new RobotsCache(now, RobotsStatus.Unreachable, null),
            RobotsGoodRead = decision.GoodRead,
            RobotsFailedAt = decision.FailedAt,
            NextRequestAt = decision.InUse is null ? state.NextRequestAt : now + RobotsPolicy.CrawlDelay(rules, TimeSpan.Zero),
            BackoffUntil = decision.HoldUntil > now ? decision.HoldUntil : state.BackoffUntil,
            RobotsForbidden = goodRead ? (robots.Status == HttpStatusCode.Forbidden ? true : null) : state.RobotsForbidden,
        };
        if (decision.Reply == RobotsReply.Rules && rules!.HasInvalidCrawlDelay(UserAgent.ProductToken))
        {
            this._logger.LogWarning("{Subject}: " + RobotsPolicy.InvalidCrawlDelayWarning, subject);
        }

        if (decision.Review)
        {
            this._logger.LogWarning(
                "{Subject}: robots.txt answered a server error; requests to the host follow the last good read of {GoodReadAt:O}; review the source's robots.txt, licence and terms.",
                subject,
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
    internal async Task<(EnclosureHost? Host, FetchExchange? Refusal)> OpenEnclosureHostAsync(Uri url, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        EnclosureHost? host = null;
        try
        {
            DateTimeOffset now = this._time.GetUtcNow();
            DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
            FetchState state = await this.LoadAsync(url.Host, now, cancellationToken).ConfigureAwait(false);
            if (state.StopReason is { } stopReason)
            {
                this._logger.LogWarning("Enclosure host stopped earlier ({Reason}); no request sent to {Host}. Delete the host's fetch state to start it again.", stopReason, url.Host);
                return (null, FetchExchange.Fail(HostStoppedFailure));
            }

            if (state.BackoffUntil > now)
            {
                this._logger.LogWarning("Enclosure host held until {Until}; no request sent to {Host}.", state.BackoffUntil, url.Host);
                return (null, FetchExchange.Fail(HostHeldFailure));
            }

            state = state.ForDay(today);
            RobotsTxt? rules = state.RobotsGoodRead?.Rules();
            if (state.IsRobotsReadDue(now))
            {
                (state, FetchExchange robots, _) = await this.SendAsync(state, new Uri(url, RobotsPolicy.RobotsPath), validators: null, rules, DateTimeOffset.MaxValue, cancellationToken).ConfigureAwait(false);
                if (robots.Refused)
                {
                    return (null, robots);
                }

                now = this._time.GetUtcNow();
                (state, RobotsDecision decision, rules) = this.ApplyRobots(state, robots, now, url.Host);
                bool held = decision.HoldUntil > now;
                if (decision.Reply == RobotsReply.Stopped)
                {
                    state = state with { StopReason = StopReasons.Of(robots.Status) };
                }

                await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
                if (state.StopReason is not null)
                {
                    this._logger.LogError("Enclosure host stopped ({Reason}): {Host} refused robots.txt. Delete the host's fetch state to start it again.", state.StopReason, url.Host);
                    return (null, FetchExchange.Fail(HostStoppedFailure));
                }

                if (decision.InUse is null || held)
                {
                    this._logger.LogWarning("robots.txt answer ({Reply}) allows no enclosure request to {Host} now.", decision.Reply, url.Host);

                    // Refused marks that the answer closes the whole host, unlike a rule that disallows one path.
                    return (null, FetchExchange.Fail(held ? HostHeldFailure : RobotsPolicy.DisallowedFailure) with { Refused = true });
                }
            }

            if (rules?.IsAllowed(UserAgent.ProductToken, url.PathAndQuery) == false)
            {
                this._logger.LogWarning("robots.txt does not allow the enclosure path; no request to {Host}.", url.Host);
                return (null, FetchExchange.Fail(RobotsPolicy.DisallowedFailure));
            }

            host = new EnclosureHost(new HostTurn(this, state, RobotsPolicy.CrawlDelay(rules, TimeSpan.Zero), DateTimeOffset.MaxValue), rules);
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
    /// 403 or 451 stops the host; a <c>Retry-After</c>, capped, holds it; any other status or failure, the time limit of the download
    /// included, doubles its backoff.
    /// </summary>
    internal async Task EnclosureOutcomeAsync(EnclosureHost host, FetchExchange exchange, CancellationToken cancellationToken)
    {
        DateTimeOffset now = this._time.GetUtcNow();
        FetchState state = host.Turn.State with { LastOutcome = LastOutcome(exchange, host.Turn.State.LastOutcome) };
        if (exchange.Failure is null && exchange.Status == HttpStatusCode.OK)
        {
            state = state with { CurrentInterval = this.BackoffStart.TotalSeconds, BackoffUntil = null };
        }
        else if (exchange.Failure is null && StopReasons.Of(exchange.Status) is { } refusal)
        {
            state = state with { StopReason = refusal };
            this._logger.LogError("Enclosure host stopped ({Reason}): {Host} refused the enclosure. Delete the host's fetch state to start it again.", state.StopReason, state.Host);
        }
        else if (exchange.Failure is null && exchange.RetryAfter is { } retryAfter)
        {
            state = state with { BackoffUntil = now + RetryAfter.Capped(retryAfter) };
            this._logger.LogWarning("Enclosure answered {Status} with Retry-After; host {Host} held until {Until}.", (int)exchange.Status, state.Host, state.BackoffUntil);
        }
        else
        {
            TimeSpan backoff = this.DoubledBackoff(state);
            state = state with { CurrentInterval = backoff.TotalSeconds, BackoffUntil = now + backoff };
            this._logger.LogWarning("Enclosure request failed ({Status}, {Failure}); host {Host} held until {Until}.", (int)exchange.Status, exchange.Failure ?? "none", state.Host, state.BackoffUntil);
        }

        await this._store.WriteAsync(state, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A host open for an enclosure download: its request turn and the robots.txt rules in use.</summary>
    /// <param name="Turn">The request turn of the host.</param>
    /// <param name="Rules">The robots.txt rules in use, or null when none restrict.</param>
    internal sealed record EnclosureHost(HostTurn Turn, RobotsTxt? Rules);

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
    /// <param name="feedUrl">The URL of the feed whose stored state keeps the time and the outcome of each request; null for robots.txt and an enclosure.</param>
    /// <param name="blockId">The id of the block that a request for a podcast feed is for, else null.</param>
    internal sealed class HostTurn(FetchEtiquette provider, FetchState state, TimeSpan crawlDelay, DateTimeOffset endBy, string? feedUrl = null, string? blockId = null)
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
            if (feedUrl is not null)
            {
                this.State = this.State.WithFeed(feedUrl, this.State.Feeds![feedUrl] with { LastRequestAt = sentAt, LastFetchFor = blockId });
            }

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
            this.State = this.State.WithOutcome(outcome, feedUrl) with { NextRequestAt = provider._time.GetUtcNow() + crawlDelay };
            return provider._store.WriteAsync(this.State, cancellationToken);
        }
    }
}
