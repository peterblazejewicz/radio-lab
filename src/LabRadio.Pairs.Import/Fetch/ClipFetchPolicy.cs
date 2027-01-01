// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Shared.Fetch;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import.Fetch;

/// <summary>The answer to one request for a clip or a story after its redirects, or the reason it failed.</summary>
/// <param name="Body">The audio when it passed its checks, else null.</param>
/// <param name="Reason">The failure reason, or null when the body passed.</param>
/// <param name="HttpStatus">The status of the last answer, or null.</param>
/// <param name="ContentType">The media type of the last answer, or null.</param>
/// <param name="FinalHost">The host of the last request, or null when none was sent.</param>
/// <param name="Hops">The redirects followed, or null when no request was sent.</param>
internal sealed record ClipFetch(byte[]? Body, string? Reason, int? HttpStatus = null, string? ContentType = null, string? FinalHost = null, int? Hops = null);

/// <summary>
/// The fetch etiquette of one audio host, that of the clips or one of the stories: every request, robots.txt and redirect hops
/// included, goes over <c>https</c> to that host only, one at a time, each starting no earlier than the end of the previous answer
/// plus the crawl delay and no earlier than the end of a <c>Retry-After</c> or backoff wait. robots.txt is read at the start of a run and again before the next
/// request once its read age has passed, and the shared robots.txt policy decides on each reply: a good read is kept; a 403 or 451
/// stops the source across runs; after a server error the last good read applies once the pause has passed, with a review record
/// and a console warning before each request for audio; when no fetch is allowed the run ends. The crawl delay is the <c>Crawl-delay</c>
/// of the rules in use, at least 8 s. A path of any kind but robots.txt that the rules in use disallow, also that of a redirect hop, gets
/// no request and fails the clip or the story. The spacing, the wait, the stop, the last good read and the first server error since it
/// are kept in the fetch state, written before and after each request.
/// </summary>
internal sealed class ClipFetchPolicy
{
    /// <summary>The path of the audio route, followed by the audio id.</summary>
    public const string ClipPath = "/audio/download/";

    /// <summary>The run stop reason when robots.txt cannot be read and no fetch is allowed.</summary>
    public const string RobotsUnreachable = "robots_unreachable";

    /// <summary>The failure reason of a clip after the source stopped in this run.</summary>
    public const string SourceStopped = "source_stopped";

    /// <summary>The failure reason of a clip answered with a status other than 200.</summary>
    public const string HttpStatusFailure = "http_status";

    private const string RobotsKind = "robots";
    private const string ClipKind = "clip";
    private const string StoryKind = "story";
    private const string RedirectKind = "redirect";
    private const string ContentTypeFailure = "content_type";
    private const string TimeoutFailure = "timeout";
    private const string TransportFailure = "transport";
    private const string AudioMediaPrefix = "audio/";

    /// <summary>The lowest crawl delay, also when robots.txt gives none.</summary>
    private static readonly TimeSpan s_crawlDelayFloor = TimeSpan.FromSeconds(8);

    private readonly EtiquetteSender _sender;
    private readonly ClipFetchStateStore _store;
    private readonly TimeProvider _time;
    private readonly ImportLog _log;
    private readonly TextWriter _console;
    private readonly ILogger _logger;
    private readonly Uri _host;
    private readonly List<DateTimeOffset> _starts = [];
    private ClipFetchState _state;
    private RobotsTxt? _robots;
    private RobotsCache? _review;
    private DateTimeOffset _robotsReadAt;
    private string _kind = ClipKind;
    private DateTimeOffset _start;
    private Uri? _last;
    private int _sent;
    private HttpStatusCode? _lastStatus;

    /// <summary>Initializes a new instance of the <see cref="ClipFetchPolicy"/> class.</summary>
    /// <param name="http">The client; it follows no redirect and decompresses nothing.</param>
    /// <param name="settings">The import settings.</param>
    /// <param name="host">Any address on the host.</param>
    /// <param name="maxBodyBytes">The largest body of an audio file and of robots.txt.</param>
    /// <param name="store">The fetch state store.</param>
    /// <param name="state">The fetch state read at the start of the run.</param>
    /// <param name="time">The clock of the waits and the request timeout.</param>
    /// <param name="log">The import log of the robots, review and request records.</param>
    /// <param name="console">The console of the review warning.</param>
    /// <param name="logger">The logger of an ignored robots.txt value.</param>
    public ClipFetchPolicy(HttpClient http, ImportSettings settings, Uri host, int maxBodyBytes, ClipFetchStateStore store, ClipFetchState state, TimeProvider time, ImportLog log, TextWriter console, ILogger logger)
    {
        string userAgent = UserAgent.Format(typeof(ClipFetchPolicy).Assembly, settings.InfoUrl);
        this._sender = new EtiquetteSender(http, time, userAgent, settings.RedirectLimit, maxBodyBytes, settings.RequestTimeout);
        this._store = store;
        this._state = state;
        this._time = time;
        this._log = log;
        this._console = console;
        this._logger = logger;
        this._host = host;
        this.RunStop = state.StopReason;
    }

    /// <summary>Gets the crawl delay: the floor until robots.txt is read.</summary>
    public TimeSpan Delay { get; private set; } = s_crawlDelayFloor;

    /// <summary>Gets the reason the host gets no further request: a stop of the source, also one of an earlier run, or a robots.txt read that allows no fetch; null while there is none.</summary>
    public string? RunStop { get; private set; }

    /// <summary>Gets the clip requests sent in this run, redirect hops included.</summary>
    public int ClipRequests { get; private set; }

    /// <summary>Gets the earliest start of the next request.</summary>
    public DateTimeOffset NextRequestAt => this._state.BackoffUntil is { } until && until > this._state.NextRequestAt ? until : this._state.NextRequestAt;

    /// <summary>Gets the smallest gap between the starts of consecutive requests of this run, or null with fewer than 2.</summary>
    public TimeSpan? MinRequestGap => this._starts.Count < 2 ? null : this._starts.Zip(this._starts.Skip(1), (a, b) => b - a).Min();

    /// <summary>The end of the console line of a failed fetch that names the current <c>Retry-After</c> or backoff wait; empty when there is none.</summary>
    /// <returns>The text.</returns>
    public string BackoffNote()
    {
        TimeSpan left = this._state.BackoffUntil is { } until ? until - this._time.GetUtcNow() : TimeSpan.Zero;
        return left > TimeSpan.Zero ? string.Create(CultureInfo.InvariantCulture, $"; backoff {left.TotalSeconds:0} s") : string.Empty;
    }

    /// <summary>Reads robots.txt, keeps the decision in the fetch state and sets the rules and the crawl delay; a stop or no fetch allowed ends the run.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The read status.</returns>
    public async Task<RobotsLogStatus> ReadRobotsAsync(CancellationToken cancellationToken)
    {
        FetchExchange exchange = await this.SendAsync(new Uri(this._host, RobotsPolicy.RobotsPath), RobotsKind, cancellationToken).ConfigureAwait(false);
        this._robotsReadAt = this._time.GetUtcNow();
        RobotsDecision decision = RobotsPolicy.Decide(exchange, this._state.RobotsGoodRead, this._state.RobotsFailedAt, this._robotsReadAt);
        this._review = decision.Review ? decision.InUse : null;
        this._robots = decision.InUse?.Rules();
        if (this._robots?.HasInvalidCrawlDelay(UserAgent.ProductToken) == true)
        {
            this._logger.LogWarning(RobotsPolicy.InvalidCrawlDelayWarning);
        }

        this.Delay = RobotsPolicy.CrawlDelay(this._robots, s_crawlDelayFloor);
        this._state = this._state with
        {
            NextRequestAt = this._robotsReadAt + this.Delay,
            RobotsGoodRead = decision.GoodRead,
            RobotsFailedAt = decision.FailedAt,
        };
        if (decision.Reply == RobotsReply.Stopped)
        {
            string stop = StopReasons.Of(exchange.Status)!;
            this.RunStop = stop;
            this._state = this._state with { StopReason = stop };
        }
        else if (decision.InUse is null)
        {
            this.RunStop = RobotsUnreachable;
        }

        if (decision.Reply is RobotsReply.ServerError or RobotsReply.Unreachable || decision.HoldUntil is not null)
        {
            await this.WaitAfterErrorAsync(exchange.RetryAfter).ConfigureAwait(false);
        }
        else
        {
            await this._store.WriteAsync(this._state).ConfigureAwait(false);
        }

        RobotsLogStatus status = decision.Reply switch
        {
            RobotsReply.Rules => RobotsLogStatus.Rules,
            RobotsReply.Unavailable => RobotsLogStatus.Unavailable,
            RobotsReply.Stopped => RobotsLogStatus.Stopped,
            RobotsReply.ServerError => decision.Review ? RobotsLogStatus.StoredRules : RobotsLogStatus.ServerError,
            _ => RobotsLogStatus.Unreachable,
        };
        int? httpStatus = this._lastStatus is { } last ? (int)last : null;
        await this._log.RobotsAsync(status, httpStatus, this.Delay, this._review?.FetchedAt, this._state.RobotsFailedAt).ConfigureAwait(false);
        return status;
    }

    /// <summary>Fetches one clip under the etiquette.</summary>
    /// <param name="audioId">The audio id.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The answer, or the failure reason.</returns>
    public Task<ClipFetch> FetchAsync(long audioId, CancellationToken cancellationToken) =>
        this.FetchAsync(new Uri(this._host, ClipPath + audioId.ToString(CultureInfo.InvariantCulture)), ClipKind, cancellationToken);

    /// <summary>Fetches the recording of one story under the etiquette.</summary>
    /// <param name="audioUrl">The address of the recording, on this host.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The answer, or the failure reason.</returns>
    public Task<ClipFetch> FetchStoryAsync(Uri audioUrl, CancellationToken cancellationToken) => this.FetchAsync(audioUrl, StoryKind, cancellationToken);

    private async Task<ClipFetch> FetchAsync(Uri url, string kind, CancellationToken cancellationToken)
    {
        string path = url.PathAndQuery;
        if (this._robots?.IsAllowed(UserAgent.ProductToken, path) == false)
        {
            return new ClipFetch(null, RobotsPolicy.DisallowedFailure);
        }

        await this.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (this._time.GetUtcNow() - this._robotsReadAt >= RobotsCache.ReadAge)
        {
            await this.ReadRobotsAsync(cancellationToken).ConfigureAwait(false);
            if (this.RunStop is { } stop)
            {
                return new ClipFetch(null, stop);
            }

            if (this._robots?.IsAllowed(UserAgent.ProductToken, path) == false)
            {
                return new ClipFetch(null, RobotsPolicy.DisallowedFailure);
            }
        }

        if (this._review is { } read)
        {
            await this._log.RobotsReviewAsync(path, read.FetchedAt, this._state.RobotsFailedAt).ConfigureAwait(false);
            await this._console.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"robots.txt could not be read: {path} is requested under the rules read at {read.FetchedAt.UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z; review the source's robots.txt, licence and terms.")).ConfigureAwait(false);
        }

        FetchExchange exchange = await this.SendAsync(url, kind, cancellationToken).ConfigureAwait(false);
        this.ClipRequests += this._sent;
        int? status = this._lastStatus is { } last ? (int)last : null;
        ClipFetch fetch = new(null, null, status, exchange.ContentType, this._last?.Host, this._sent - 1);
        if (exchange.Refused)
        {
            return fetch with { Reason = RobotsPolicy.DisallowedFailure };
        }

        if (exchange.Failure is { } failure)
        {
            await this.WaitAfterErrorAsync(retryAfter: null).ConfigureAwait(false);
            string reason = exchange.FailureKind switch
            {
                FetchFailureKind.Timeout => TimeoutFailure,
                FetchFailureKind.Transport => TransportFailure,
                _ => failure,
            };
            return fetch with { Reason = reason };
        }

        if (StopReasons.Of(exchange.Status) is { } refusal)
        {
            this.RunStop = refusal;
            this._state = this._state with { StopReason = refusal };
            await this._store.WriteAsync(this._state).ConfigureAwait(false);
            return fetch with { Reason = HttpStatusFailure };
        }

        if (exchange.Status != HttpStatusCode.OK)
        {
            await this.WaitAfterErrorAsync(exchange.RetryAfter).ConfigureAwait(false);
            return fetch with { Reason = HttpStatusFailure };
        }

        if (exchange.ContentType?.StartsWith(AudioMediaPrefix, StringComparison.OrdinalIgnoreCase) != true)
        {
            await this.WaitAfterErrorAsync(retryAfter: null).ConfigureAwait(false);
            return fetch with { Reason = ContentTypeFailure };
        }

        this._state = this._state with { BackoffUntil = null, Backoff = 0 };
        await this._store.WriteAsync(this._state).ConfigureAwait(false);
        return fetch with { Body = exchange.Body };
    }

    /// <summary>Waits until the next request may start.</summary>
    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        TimeSpan wait = this.NextRequestAt - this._time.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, this._time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends one GET with its redirects, each request after the wait, logged and spaced in the fetch state. A request of any kind but
    /// robots.txt, or a hop of it, to a path that the rules in use disallow is refused, not sent.
    /// </summary>
    private Task<FetchExchange> SendAsync(Uri url, string kind, CancellationToken cancellationToken)
    {
        this._kind = kind;
        this._sent = 0;
        this._last = null;
        this._lastStatus = null;
        RobotsTxt? rules = kind == RobotsKind ? null : this._robots;
        return this._sender.SendAsync(new FetchRequest(url, []), (next, token) => this.BeforeRequestAsync(next, rules, token), this.AfterRequestAsync, cancellationToken);
    }

    private async Task<bool> BeforeRequestAsync(Uri next, RobotsTxt? rules, CancellationToken cancellationToken)
    {
        if (rules?.IsAllowed(UserAgent.ProductToken, next.PathAndQuery) == false)
        {
            return false;
        }

        await this.WaitAsync(cancellationToken).ConfigureAwait(false);
        this._start = this._time.GetUtcNow();
        this._starts.Add(this._start);
        this._state = this._state with { NextRequestAt = this._start + this.Delay };
        await this._store.WriteAsync(this._state).ConfigureAwait(false);
        return true;
    }

    private async Task AfterRequestAsync(Uri url, HttpStatusCode? status)
    {
        DateTimeOffset end = this._time.GetUtcNow();
        this._sent++;
        this._last = url;
        this._lastStatus = status;
        this._state = this._state with { NextRequestAt = end + this.Delay };
        await this._store.WriteAsync(this._state).ConfigureAwait(false);
        await this._log.RequestAsync(this._start, url.PathAndQuery, this._kind, status is { } answered ? (int)answered : null, end).ConfigureAwait(false);
        this._kind = RedirectKind;
    }

    /// <summary>
    /// Sets the wait after an error or a <c>Retry-After</c>: a <c>Retry-After</c> capped at 24 h and raised to the crawl delay; else the backoff, the larger of
    /// the doubled backoff and twice the crawl delay, capped at 24 h.
    /// </summary>
    private Task WaitAfterErrorAsync(TimeSpan? retryAfter)
    {
        DateTimeOffset end = this._time.GetUtcNow();
        if (retryAfter is { } wait)
        {
            TimeSpan capped = RetryAfter.Capped(wait);
            this._state = this._state with { BackoffUntil = end + (capped > this.Delay ? capped : this.Delay) };
        }
        else
        {
            TimeSpan doubled = Backoff.Doubled(TimeSpan.FromSeconds(this._state.Backoff));
            TimeSpan backoff = doubled > 2 * this.Delay ? doubled : 2 * this.Delay;
            backoff = backoff < Backoff.Cap ? backoff : Backoff.Cap;
            this._state = this._state with { BackoffUntil = end + backoff, Backoff = backoff.TotalSeconds };
        }

        return this._store.WriteAsync(this._state);
    }
}
