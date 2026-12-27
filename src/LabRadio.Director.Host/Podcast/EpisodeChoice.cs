// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Chooses the episode of a programme from the episode store. An episode is eligible when its age, by publication time, else by the
/// time it was first read, is within the age limit; when it has not aired in a scheduled programme, a check that a development run
/// skips; and when its file is stored, or its enclosure has never been requested, so no URL is requested twice, and has a URL that may
/// be requested, so an episode that can never be downloaded does not keep an older one from being chosen. The newest eligible episode
/// wins: by publication time, else by the time it was first read, then by episode id in ordinal order. In both, a publication time
/// later than the first read counts as the first read.
/// </summary>
internal static class EpisodeChoice
{
    /// <summary>Chooses the episode of a programme.</summary>
    /// <param name="episodes">The episodes of the store.</param>
    /// <param name="programmeId">The programme id; a development id skips the aired check.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="now">The current time, from which the age is counted.</param>
    /// <param name="feed">The podcast feed: its id, its age limit, at which an episode is still eligible, and its enclosure hosts.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The chosen episode; null when none is eligible.</returns>
    public static EpisodeRecord? Choose(
        IEnumerable<EpisodeRecord> episodes,
        string programmeId,
        IReadOnlyList<EpisodeAiring> airings,
        DateTimeOffset now,
        FeedDefinition feed,
        Func<string, bool> isStored)
    {
        bool development = ProgrammeIds.IsDevelopment(programmeId);
        DateTimeOffset oldest = now - feed.MaxItemAge;
        return Newest(episodes.Where(e =>
            EffectiveTime.Of(e.PublishedAt, e.FetchedAt) >= oldest
            && (development || !EpisodeAiring.HasAired(airings, feed.Id, e.EpisodeId))
            && ((e.Sha256 is { } sha256 && isStored(sha256)) || (e.RequestedAt is null && MayBeRequested(e)))));

        bool MayBeRequested(EpisodeRecord episode) =>
            feed.FailedEnclosureCheck(Uri.TryCreate(episode.EnclosureUrl, UriKind.Absolute, out Uri? url) ? url : null) is null;
    }

    /// <summary>The newest episode: by effective time (see <see cref="EffectiveTime"/>), then by episode id in ordinal order.</summary>
    /// <param name="episodes">The episodes.</param>
    /// <returns>The newest episode; null when there is none.</returns>
    public static EpisodeRecord? Newest(IEnumerable<EpisodeRecord> episodes) =>
        episodes
            .OrderByDescending(e => EffectiveTime.Of(e.PublishedAt, e.FetchedAt))
            .ThenBy(e => e.EpisodeId, StringComparer.Ordinal)
            .FirstOrDefault();
}
