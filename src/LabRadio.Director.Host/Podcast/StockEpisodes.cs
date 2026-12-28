// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Podcast;

/// <summary>The stock of a show: the episodes that a programme can still play as new without a download.</summary>
internal static class StockEpisodes
{
    /// <summary>
    /// Finds the stock of a show: of a lasting show the episodes whose file is there, that have not aired and that did not fail in two
    /// scheduled programmes; a dated show has none.
    /// </summary>
    /// <param name="show">The show.</param>
    /// <param name="episodes">The episodes of its store.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The episodes, each with its measured seconds.</returns>
    public static IReadOnlyList<EpisodeRecord> Of(
        FeedDefinition show,
        IReadOnlyList<EpisodeRecord> episodes,
        IReadOnlyList<EpisodeAiring> airings,
        Func<string, bool> isStored) =>
        show.Kind != ShowKind.Lasting
            ? []
            :
            [
                .. episodes.Where(e => e.Sha256 is { } sha256
                    && !EpisodeAiring.HasAired(airings, show.Id, e.EpisodeId)
                    && !EpisodeAiring.HasFailedTwice(airings, show.Id, e.EpisodeId)
                    && isStored(sha256)),
            ];
}
