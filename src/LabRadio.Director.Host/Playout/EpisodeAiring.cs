// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playout;

/// <summary>What the scheduled programmes of the as-run log did with one episode: its last airing and its failed plays.</summary>
/// <param name="FeedId">The feed id of the show.</param>
/// <param name="EpisodeId">The episode id, unique within its feed only.</param>
/// <param name="LastPlayedAt">The time of the last play to the end; null when the episode has not aired.</param>
/// <param name="FailedProgrammes">The number of programmes in which the player failed on the episode.</param>
/// <param name="LastFailedAt">The time of the last of these failures; null when there is none.</param>
internal sealed record EpisodeAiring(string FeedId, string EpisodeId, DateTimeOffset? LastPlayedAt, int FailedProgrammes, DateTimeOffset? LastFailedAt)
{
    /// <summary>Whether an episode has aired in a scheduled programme.</summary>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="feedId">The feed id of the episode.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <returns>True when the episode has aired.</returns>
    public static bool HasAired(IReadOnlyList<EpisodeAiring> airings, string feedId, string episodeId) =>
        airings.Any(a => a.FeedId == feedId && a.EpisodeId == episodeId && a.LastPlayedAt is not null);

    /// <summary>
    /// Whether the play of an episode failed in two scheduled programmes, after which it is never chosen again. One failure is not
    /// enough, because a lost audio sink gives the same reason for a good file.
    /// </summary>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="feedId">The feed id of the episode.</param>
    /// <param name="episodeId">The episode id.</param>
    /// <returns>True when the episode failed in two scheduled programmes or more.</returns>
    public static bool HasFailedTwice(IReadOnlyList<EpisodeAiring> airings, string feedId, string episodeId) =>
        airings.Any(a => a.FeedId == feedId && a.EpisodeId == episodeId && a.FailedProgrammes >= 2);
}
