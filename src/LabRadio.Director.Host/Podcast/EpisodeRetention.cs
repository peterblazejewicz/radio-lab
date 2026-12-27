// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Decides which episode files go and asks the episode store to delete them. The one file that stays is that of the newest episode,
/// in the order of the episode choice, whose file is stored and that has not aired in a scheduled programme; every other file goes.
/// So a newer record with no file, never requested or spent, or with an aired file, does not make an older file go. A development
/// run's plays do not count as aired, so its file stays for a later scheduled programme.
/// </summary>
internal static class EpisodeRetention
{
    /// <summary>
    /// The sweep at a candidate start: deletes the files that the store's records name and that go. A file that no record names stays,
    /// because a download may have committed it before its record was written.
    /// </summary>
    /// <param name="store">The episode store.</param>
    /// <param name="feedId">The podcast feed id.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the files are deleted; an unreadable store deletes nothing.</returns>
    public static async Task SweepAsync(EpisodeStore store, string feedId, IReadOnlyList<EpisodeAiring> airings, CancellationToken cancellationToken)
    {
        if (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false) is not { } episodes)
        {
            return;
        }

        string? kept = Kept(store, feedId, episodes, airings);
        foreach (string sha256 in episodes.Select(e => e.Sha256).OfType<string>().Where(s => s != kept))
        {
            store.DeleteEpisodeFile(sha256);
        }
    }

    /// <summary>
    /// The sweep at start-up, when no download is in flight: deletes every episode file but the one that stays, so a file that no record
    /// names goes too, as one does when its record failed to be written.
    /// </summary>
    /// <param name="store">The episode store.</param>
    /// <param name="feedId">The podcast feed id.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the files are deleted; an unreadable store deletes nothing.</returns>
    public static async Task SweepAtStartupAsync(EpisodeStore store, string feedId, IReadOnlyList<EpisodeAiring> airings, CancellationToken cancellationToken)
    {
        if (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false) is not { } episodes)
        {
            return;
        }

        store.DeleteEpisodeFilesExcept(Kept(store, feedId, episodes, airings));
    }

    /// <summary>The SHA-256 of the file that stays: that of the newest episode whose file is stored and that has not aired; else null.</summary>
    private static string? Kept(EpisodeStore store, string feedId, IReadOnlyList<EpisodeRecord> episodes, IReadOnlyList<EpisodeAiring> airings) =>
        EpisodeChoice.Newest(episodes.Where(e => e.Sha256 is { } sha256 && store.IsStored(sha256) && !EpisodeAiring.HasAired(airings, feedId, e.EpisodeId)))?.Sha256;
}
