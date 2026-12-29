// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The instant from which a feed entry is aged and ordered: its publication time, else the time it was fetched. A publication time
/// later than the fetch counts as the fetch time, so a wrong date of a publisher neither keeps an entry past the age limit nor puts
/// it ahead of newer ones.
/// </summary>
internal static class EffectiveTime
{
    /// <summary>The effective instant of a feed entry.</summary>
    /// <param name="publishedAt">The publication time; null when the feed gives none that is readable.</param>
    /// <param name="fetchedAt">The time the entry was fetched.</param>
    /// <returns>The earlier of the two; the fetch time when there is no publication time.</returns>
    public static DateTimeOffset Of(DateTimeOffset? publishedAt, DateTimeOffset fetchedAt) =>
        publishedAt < fetchedAt ? publishedAt.Value : fetchedAt;

    /// <summary>Orders episodes from the newest: by effective instant, then by episode id in ordinal order.</summary>
    /// <param name="episodes">The episodes.</param>
    /// <returns>The episodes, the newest first.</returns>
    public static IEnumerable<EpisodeRecord> NewestFirst(IEnumerable<EpisodeRecord> episodes) =>
        episodes
            .OrderByDescending(e => Of(e.PublishedAt, e.FetchedAt))
            .ThenBy(e => e.EpisodeId, StringComparer.Ordinal);
}
