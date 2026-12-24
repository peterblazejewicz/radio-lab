// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Source;

/// <summary>The validators of a feed URL, as received.</summary>
/// <param name="Etag">The <c>ETag</c>, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c>, or null.</param>
internal sealed record FeedValidators(string? Etag, string? LastModified);

/// <summary>The fetch state of one feed host.</summary>
/// <param name="Host">The host, lower case.</param>
/// <param name="StopReason"><see cref="StopReasons.Http403"/> or <see cref="StopReasons.Http451"/>; set means no request to the host.</param>
/// <param name="NextFetchAt">The earliest next feed request.</param>
/// <param name="CurrentInterval">The base or the doubled interval in seconds, at most 24 h.</param>
/// <param name="FeedFloor">The larger of the last parsed body's <c>ttl</c> and <c>syn</c> period in seconds; 0 when neither.</param>
/// <param name="RequestDay">The UTC date of <paramref name="RequestCount"/>.</param>
/// <param name="RequestCount">The requests of <paramref name="RequestDay"/>; robots.txt and redirect hops count.</param>
/// <param name="Robots">The last robots.txt read, in the form an earlier build reads; or null before the first. It does not decide whether to fetch.</param>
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
    string? LastOutcome = null)
{
    /// <summary>The state of a host that has none yet.</summary>
    /// <param name="host">The host, lower case.</param>
    /// <param name="now">The time of its first use, its earliest next feed request.</param>
    /// <param name="interval">Its current interval.</param>
    /// <returns>The state.</returns>
    public static FetchState New(string host, DateTimeOffset now, TimeSpan interval) =>
        new(host, null, now, interval.TotalSeconds, 0, DateOnly.FromDateTime(now.UtcDateTime), 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));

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
