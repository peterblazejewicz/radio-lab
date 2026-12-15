// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Source;

/// <summary>The status of a robots.txt read (research.md R15). On the wire each is its snake_case name.</summary>
internal enum RobotsStatus
{
    /// <summary>The body was read: its rules apply.</summary>
    Rules,

    /// <summary>A 4xx answer: no rules, everything allowed.</summary>
    Unavailable,

    /// <summary>A 5xx answer, a transport error, a timeout or a refused body: everything disallowed until the next read.</summary>
    Unreachable,
}

/// <summary>The robots.txt cache of a host (data-model.md <c>FetchState.robots</c>).</summary>
/// <param name="FetchedAt">When it was read.</param>
/// <param name="Status">The read status.</param>
/// <param name="Body">The body when <see cref="RobotsStatus.Rules"/>, else null.</param>
internal sealed record RobotsCache(DateTimeOffset FetchedAt, RobotsStatus Status, string? Body);

/// <summary>The validators of a feed URL, as received (data-model.md <c>FetchState.validators</c>).</summary>
/// <param name="Etag">The <c>ETag</c>, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c>, or null.</param>
internal sealed record FeedValidators(string? Etag, string? LastModified);

/// <summary>The fetch state of one feed host (data-model.md "Fetch state"; contracts/state-root.md <c>source/hosts/&lt;feed-host&gt;.json</c>).</summary>
/// <param name="Host">The host, lower case.</param>
/// <param name="StopReason"><see cref="Http403"/> or <see cref="Http451"/>; set means no request to the host.</param>
/// <param name="NextFetchAt">The earliest next feed request.</param>
/// <param name="CurrentInterval">The base or the doubled interval in seconds, at most 24 h.</param>
/// <param name="FeedFloor">The larger of the last parsed body's <c>ttl</c> and <c>syn</c> period in seconds; 0 when neither.</param>
/// <param name="RequestDay">The UTC date of <paramref name="RequestCount"/>.</param>
/// <param name="RequestCount">The requests of <paramref name="RequestDay"/>; robots.txt and redirect hops count.</param>
/// <param name="Robots">The robots.txt cache, or null before the first read.</param>
/// <param name="Validators">The validators per feed URL.</param>
internal sealed record FetchState(
    string Host,
    string? StopReason,
    DateTimeOffset NextFetchAt,
    double CurrentInterval,
    double FeedFloor,
    DateOnly RequestDay,
    int RequestCount,
    RobotsCache? Robots,
    IReadOnlyDictionary<string, FeedValidators> Validators)
{
    /// <summary>The stop reason of a 403 answer.</summary>
    public const string Http403 = "http_403";

    /// <summary>The stop reason of a 451 answer.</summary>
    public const string Http451 = "http_451";
}

/// <summary>Reads and writes <c>source/hosts/&lt;feed-host&gt;.json</c> atomically (FR-003, FR-041).</summary>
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
        ArgumentNullException.ThrowIfNull(state);
        return AtomicFile.WriteJsonAsync(paths.HostState(state.Host), state, cancellationToken);
    }
}
