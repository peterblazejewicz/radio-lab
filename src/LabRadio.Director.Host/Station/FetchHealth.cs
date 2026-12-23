// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Station;

/// <summary>The fetch state of one configured feed, named by its id, never by its host.</summary>
/// <param name="FeedId">The feed.</param>
/// <param name="Role">Its role.</param>
/// <param name="Enabled">Its enabled flag; true for a feed without one.</param>
/// <param name="Stopped">Whether requests to the host have stopped.</param>
/// <param name="StopReason">The stop reason, or null.</param>
/// <param name="LastRequestAt">The time of the last request, or null.</param>
/// <param name="LastOutcome">The outcome code of the last request, or null.</param>
/// <param name="BackoffUntil">The end of the backoff, or null.</param>
/// <param name="RequestsToday">The requests of the current UTC day.</param>
/// <param name="DailyCap">The daily request cap.</param>
internal sealed record FeedHealth(
    string FeedId,
    FeedRole Role,
    bool Enabled,
    bool Stopped,
    string? StopReason,
    DateTimeOffset? LastRequestAt,
    string? LastOutcome,
    DateTimeOffset? BackoffUntil,
    int RequestsToday,
    int DailyCap);

/// <summary>The fetch state of one enclosure host, named by its feed and its position in the feed's list, never by its name.</summary>
/// <param name="FeedId">The podcast feed.</param>
/// <param name="Index">The position of the host in the feed's enclosure hosts.</param>
/// <param name="Stopped">Whether requests to the host have stopped.</param>
/// <param name="StopReason">The stop reason, or null.</param>
/// <param name="LastRequestAt">The time of the last request, or null.</param>
/// <param name="LastOutcome">The outcome code of the last request, or null.</param>
/// <param name="BackoffUntil">The end of the backoff, or null.</param>
/// <param name="RequestsToday">The requests of the current UTC day.</param>
/// <param name="DailyCap">The daily request cap.</param>
internal sealed record EnclosureHostHealth(
    string FeedId,
    int Index,
    bool Stopped,
    string? StopReason,
    DateTimeOffset? LastRequestAt,
    string? LastOutcome,
    DateTimeOffset? BackoffUntil,
    int RequestsToday,
    int DailyCap);

/// <summary>Reads the fetch state of each configured feed and of each enclosure host of a podcast feed.</summary>
/// <param name="feeds">The feed list.</param>
/// <param name="store">The fetch state store.</param>
/// <param name="time">The clock of the current UTC day.</param>
internal sealed class FetchHealth(IOptions<FeedListSettings> feeds, FetchStateStore store, TimeProvider time)
{
    /// <summary>Reads the fetch state of every feed, in feed list order, and of every enclosure host.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The feeds and the enclosure hosts.</returns>
    public async Task<(IReadOnlyList<FeedHealth> Feeds, IReadOnlyList<EnclosureHostHealth> EnclosureHosts)> ReadAsync(CancellationToken cancellationToken)
    {
        DateOnly today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        List<FeedHealth> feedStates = [];
        List<EnclosureHostHealth> hostStates = [];
        foreach (FeedDefinition feed in feeds.Value.Feeds)
        {
            FetchState? state = await store.ReadAsync(feed.Url.Host, cancellationToken).ConfigureAwait(false);
            feedStates.Add(new FeedHealth(
                feed.Id,
                feed.Role,
                feed.Enabled ?? true,
                state?.StopReason is not null,
                state?.StopReason,
                state?.LastRequestAt,
                state?.LastOutcome,
                state?.BackoffUntil,
                RequestsToday(state, today),
                FetchEtiquette.DailyRequestCap));
            for (int index = 0; index < feed.EnclosureHosts.Count; index++)
            {
                FetchState? host = await store.ReadAsync(feed.EnclosureHosts[index], cancellationToken).ConfigureAwait(false);
                hostStates.Add(new EnclosureHostHealth(
                    feed.Id,
                    index,
                    host?.StopReason is not null,
                    host?.StopReason,
                    host?.LastRequestAt,
                    host?.LastOutcome,
                    host?.BackoffUntil,
                    RequestsToday(host, today),
                    FetchEtiquette.DailyRequestCap));
            }
        }

        return (feedStates, hostStates);
    }

    /// <summary>The request count of the current UTC day: 0 when the state counts another day or there is no state.</summary>
    private static int RequestsToday(FetchState? state, DateOnly today) => state is not null && state.RequestDay == today ? state.RequestCount : 0;
}
