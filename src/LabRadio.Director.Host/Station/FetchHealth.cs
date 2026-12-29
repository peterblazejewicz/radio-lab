// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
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
/// <param name="LastRequestAt">The time of the last request for the feed itself, or null.</param>
/// <param name="LastOutcome">The outcome code of that request, or null.</param>
/// <param name="BackoffUntil">The end of the backoff of the host, or null.</param>
/// <param name="RequestsToday">The requests to the host in the current UTC day.</param>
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

/// <summary>
/// The fetch state of one enclosure host, named by its feed and its position in the feed's list, never by its name. For a family of hosts
/// it is the state of its worst host.
/// </summary>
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
/// <param name="logger">The logger.</param>
internal sealed class FetchHealth(IOptions<FeedListSettings> feeds, FetchStateStore store, TimeProvider time, ILogger<FetchHealth> logger)
{
    /// <summary>
    /// Reads the fetch state of every feed, in feed list order, and of every enclosure host; the file of a host is read once. An unreadable
    /// file of a host that the settings name fails the call; one of a host that only a family covers is logged and skipped.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The feeds and the enclosure hosts.</returns>
    public async Task<(IReadOnlyList<FeedHealth> Feeds, IReadOnlyList<EnclosureHostHealth> EnclosureHosts)> ReadAsync(CancellationToken cancellationToken)
    {
        DateOnly today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Dictionary<string, FetchState> states = await this.ReadHostsAsync(cancellationToken).ConfigureAwait(false);
        List<FeedHealth> feedStates = [];
        List<EnclosureHostHealth> hostStates = [];
        foreach (FeedDefinition feed in feeds.Value.Feeds)
        {
            FetchState? state = states.GetValueOrDefault(feed.Url.Host);
            FeedFetchState? own = state?.Feed(feed.Url.AbsoluteUri);
            if (own is not null && state!.Feeds is null && state.Validators.ContainsKey(feed.Url.AbsoluteUri))
            {
                // A file of an earlier build has only the last request to the host, whose one feed is the one with validators.
                own = own with { LastRequestAt = state.LastRequestAt, LastOutcome = state.LastOutcome };
            }

            feedStates.Add(new FeedHealth(
                feed.Id,
                feed.Role,
                feed.Enabled ?? true,
                state?.StopReason is not null,
                state?.StopReason,
                own?.LastRequestAt,
                own?.LastOutcome,
                state?.BackoffUntil,
                state?.ForDay(today).RequestCount ?? 0,
                FetchEtiquette.DailyRequestCap));
            for (int index = 0; index < feed.EnclosureHosts.Count; index++)
            {
                FetchState? host = this.Worst(states.Values.Where(s => Covers(feed.EnclosureHosts[index], s.Host)));
                hostStates.Add(new EnclosureHostHealth(
                    feed.Id,
                    index,
                    host?.StopReason is not null,
                    host?.StopReason,
                    host?.LastRequestAt,
                    host?.LastOutcome,
                    host?.BackoffUntil,
                    host?.ForDay(today).RequestCount ?? 0,
                    FetchEtiquette.DailyRequestCap));
            }
        }

        return (feedStates, hostStates);
    }

    private static bool Covers(string rule, string host) =>
        Uri.TryCreate(Uri.UriSchemeHttps + Uri.SchemeDelimiter + host, UriKind.Absolute, out Uri? url) && EnclosureHostRule.Matches(rule, url);

    /// <summary>Reads the state of each host that a feed or an entry of its enclosure hosts names or covers.</summary>
    private async Task<Dictionary<string, FetchState>> ReadHostsAsync(CancellationToken cancellationToken)
    {
        string[] rules = [.. feeds.Value.Feeds.SelectMany(f => f.EnclosureHosts)];
        HashSet<string> named = [.. rules, .. feeds.Value.Feeds.Select(f => f.Url.Host)];
        Dictionary<string, FetchState> states = [];
        foreach (string host in store.Hosts().Where(h => named.Contains(h) || rules.Any(rule => Covers(rule, h))))
        {
            try
            {
                if (await store.ReadAsync(host, cancellationToken).ConfigureAwait(false) is { } state)
                {
                    states[host] = state;
                }
            }
            catch (Exception ex) when (!named.Contains(host) && ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("The fetch state of {Host} is unreadable ({Failure}); the status of its family leaves it out.", host, ex.GetType().Name);
            }
        }

        return states;
    }

    /// <summary>
    /// The worst of the states of the hosts that one entry covers: a stopped host, then the latest end of an open hold, then the most
    /// requests of the day, then the latest request. Null for no state.
    /// </summary>
    private FetchState? Worst(IEnumerable<FetchState> states)
    {
        DateTimeOffset now = time.GetUtcNow();
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        return states
            .OrderByDescending(s => s.StopReason is not null)
            .ThenByDescending(s => s.BackoffUntil > now ? s.BackoffUntil : null)
            .ThenByDescending(s => s.ForDay(today).RequestCount)
            .ThenByDescending(s => s.LastRequestAt)
            .FirstOrDefault();
    }
}
