// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Source;

/// <summary>The validators of a feed URL, as received.</summary>
/// <param name="Etag">The <c>ETag</c>, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c>, or null.</param>
internal sealed record FeedValidators(string? Etag, string? LastModified);

/// <summary>The part of a host's fetch state that belongs to one of its feeds.</summary>
/// <param name="NextFetchAt">The feed's next fetch.</param>
/// <param name="FeedFloor">The larger of the last parsed body's <c>ttl</c> and <c>syn</c> period in seconds; 0 when neither.</param>
/// <param name="GoneInterval">The present wait in seconds after a 404 or 410 for the feed; null after a good fetch.</param>
/// <param name="LastFetchFor">
/// The id of the block whose preparation the last fetch of a podcast feed was for: one with a request for the feed, or one that failed at
/// robots.txt; null before the first, and for a news feed.
/// </param>
/// <param name="LastRequestAt">The time the last request for the feed itself was sent; null before the first.</param>
/// <param name="LastOutcome">The outcome of that request, in the form of <see cref="FetchState.LastOutcome"/>; null before the first.</param>
internal sealed record FeedFetchState(
    DateTimeOffset NextFetchAt,
    double FeedFloor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? GoneInterval = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LastFetchFor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? LastRequestAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LastOutcome = null);

/// <summary>The fetch state of one host that serves feeds, audio or both.</summary>
/// <param name="Host">The host, lower case.</param>
/// <param name="StopReason"><see cref="StopReasons.Http403"/> or <see cref="StopReasons.Http451"/>; set means no request to the host.</param>
/// <param name="NextFetchAt">The latest next fetch of the feeds, for an earlier build, which knows one feed for each host.</param>
/// <param name="CurrentInterval">The base or the doubled interval in seconds, at most 24 h.</param>
/// <param name="FeedFloor">The largest floor of the feeds in seconds, for an earlier build.</param>
/// <param name="RequestDay">The UTC date of <paramref name="RequestCount"/>.</param>
/// <param name="RequestCount">The requests of <paramref name="RequestDay"/>; robots.txt and redirect hops count.</param>
/// <param name="Robots">
/// The last robots.txt read, in the form an earlier build reads; or null before the first. It gives no rules; the time of a failed one counts
/// for the least time to the next fetch of a podcast feed.
/// </param>
/// <param name="Validators">The validators per feed URL.</param>
/// <param name="RobotsGoodRead">The last good robots.txt read, whose rules apply; null before the first, and in a file without the field.</param>
/// <param name="RobotsFailedAt">The first server error on robots.txt since the last good read; null when none, and in a file without the field.</param>
/// <param name="NextRequestAt">The earliest start of the next request to the host under the rules' <c>Crawl-delay</c>; null in a file without the field.</param>
/// <param name="BackoffUntil">The end of the current <c>Retry-After</c> or backoff hold; null when there is none, and in a file without the field.</param>
/// <param name="LastRequestAt">The time the last request to the host was sent; null in a file without the field.</param>
/// <param name="LastOutcome">
/// The outcome of the last request: its status as three digits, the sender's failure code or <c>transport_error</c>; never an exception
/// name; null in a file without the field.
/// </param>
/// <param name="Feeds">The state of each feed by its URL; null in a file of an earlier build, until the first fetch of a feed.</param>
/// <param name="RobotsForbidden">True when the good robots.txt read stands for a 403 on a host that serves only audio; else null.</param>
internal sealed record FetchState(
    string Host,
    string? StopReason,
    DateTimeOffset NextFetchAt,
    double CurrentInterval,
    double FeedFloor,
    DateOnly RequestDay,
    int RequestCount,
    RobotsCache? Robots,
    IReadOnlyDictionary<string, FeedValidators> Validators,
    RobotsCache? RobotsGoodRead = null,
    DateTimeOffset? RobotsFailedAt = null,
    DateTimeOffset? NextRequestAt = null,
    DateTimeOffset? BackoffUntil = null,
    DateTimeOffset? LastRequestAt = null,
    string? LastOutcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, FeedFetchState>? Feeds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RobotsForbidden = null)
{
    /// <summary>The state of a host that has none yet.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <param name="now">The time of its first use, its earliest next feed request.</param>
    /// <param name="interval">Its current interval.</param>
    /// <returns>The state.</returns>
    public static FetchState New(string host, DateTimeOffset now, TimeSpan interval) =>
        new(host, null, now, interval.TotalSeconds, 0, DateOnly.FromDateTime(now.UtcDateTime), 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));

    /// <summary>
    /// The state of one feed. In a file of an earlier build the next fetch and the floor of the host are those of the feed that has
    /// validators there, or of any feed when none was ever read.
    /// </summary>
    /// <param name="url">The feed URL.</param>
    /// <returns>The state, or null for a feed that has none.</returns>
    public FeedFetchState? Feed(string url) =>
        this.Feeds is not null ? this.Feeds.GetValueOrDefault(url)
        : this.Validators.Count == 0 || this.Validators.ContainsKey(url) ? new FeedFetchState(this.NextFetchAt, this.FeedFloor)
        : null;

    /// <summary>
    /// The state with a new state of one feed. The first one written into a file of an earlier build also gives the feed that has
    /// validators there its own entry, so its wait outlives the change of the host's next fetch.
    /// </summary>
    /// <param name="url">The feed URL.</param>
    /// <param name="feed">The state of the feed.</param>
    /// <returns>The state, with the host's next fetch and floor for an earlier build.</returns>
    public FetchState WithFeed(string url, FeedFetchState feed)
    {
        Dictionary<string, FeedFetchState> feeds = this.Feeds is null
            ? this.Validators.Keys.ToDictionary(key => key, key => this.Feed(key)!, StringComparer.Ordinal)
            : new(this.Feeds, StringComparer.Ordinal);
        feeds[url] = feed;
        return this with { Feeds = feeds, NextFetchAt = feeds.Values.Max(f => f.NextFetchAt), FeedFloor = feeds.Values.Max(f => f.FeedFloor) };
    }

    /// <summary>The state with the outcome of a request to the host, which is also the outcome of a feed when the request was for it.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="feedUrl">The URL of the feed, or null for a request for robots.txt or an enclosure.</param>
    /// <returns>The state.</returns>
    public FetchState WithOutcome(string? outcome, string? feedUrl) =>
        (feedUrl is null ? this : this.WithFeed(feedUrl, this.Feeds![feedUrl] with { LastOutcome = outcome })) with { LastOutcome = outcome };

    /// <summary>The state with the request count of a UTC day: unchanged on the counted day, a count of 0 on another.</summary>
    /// <param name="today">The UTC date.</param>
    /// <returns>The state.</returns>
    public FetchState ForDay(DateOnly today) => this.RequestDay == today ? this : this with { RequestDay = today, RequestCount = 0 };

    /// <summary>Whether robots.txt is read before the next request: no good read, one past its read age, or a server error since it.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>True when it is read.</returns>
    public bool IsRobotsReadDue(DateTimeOffset now) =>
        this.RobotsGoodRead is null || now - this.RobotsGoodRead.FetchedAt >= RobotsCache.ReadAge || this.RobotsFailedAt is not null;
}

/// <summary>Reads and writes <c>source/hosts/&lt;feed-host&gt;.json</c> atomically.</summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class FetchStateStore(StateRootPaths paths)
{
    /// <summary>Lists the hosts that have a fetch state.</summary>
    /// <returns>The hosts, lower case.</returns>
    public IReadOnlyList<string> Hosts() =>
        Directory.Exists(paths.SourceHosts) ? [.. Directory.EnumerateFiles(paths.SourceHosts, "*" + StateRootPaths.JsonExtension).Select(file => Path.GetFileNameWithoutExtension(file))] : [];

    /// <summary>Reads the fetch state of a host.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The state, or null when the host has none.</returns>
    public Task<FetchState?> ReadAsync(string host, CancellationToken cancellationToken) =>
        AtomicFile.ReadJsonAsync<FetchState>(paths.HostState(host), cancellationToken);

    /// <summary>Writes the fetch state of its host.</summary>
    /// <param name="state">The state.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(FetchState state, CancellationToken cancellationToken)
    {
        return AtomicFile.WriteJsonAsync(paths.HostState(state.Host), state, cancellationToken);
    }
}
