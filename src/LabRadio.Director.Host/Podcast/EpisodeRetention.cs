// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Decides which episode files go and asks the episode store to delete them, in one sweep over all shows. A file stays while a record
/// that names it, of any show, has neither aired in a scheduled programme nor failed in two of them: a running order can name it, also
/// when a newer file of the show is stored, and its enclosure is never requested again. A development run's plays do not count as aired,
/// so its file stays for a later scheduled programme. While the store of a show cannot be read nothing goes, because its records can name
/// any file.
/// </summary>
internal static class EpisodeRetention
{
    /// <summary>
    /// The sweep at a candidate start: deletes the files that the records of the shows name and that go. A file that no record names
    /// stays, because a download may have committed it before its record was written.
    /// </summary>
    /// <param name="store">The episode store.</param>
    /// <param name="feedIds">The feed ids of all shows.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the files are deleted.</returns>
    public static async Task SweepAsync(EpisodeStore store, IReadOnlyList<string> feedIds, IReadOnlyList<EpisodeAiring> airings, CancellationToken cancellationToken)
    {
        if (await ReadAsync(store, feedIds, airings, cancellationToken).ConfigureAwait(false) is not { } files)
        {
            return;
        }

        foreach (string sha256 in files.Named.Where(s => !files.Kept.Contains(s)))
        {
            store.DeleteEpisodeFile(sha256);
        }
    }

    /// <summary>
    /// The sweep at start-up, when no download is in flight: deletes every episode file but those that stay, so a file that no record
    /// names goes too, as one does when its record failed to be written.
    /// </summary>
    /// <param name="store">The episode store.</param>
    /// <param name="feedIds">The feed ids of all shows.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the files are deleted.</returns>
    public static async Task SweepAtStartupAsync(EpisodeStore store, IReadOnlyList<string> feedIds, IReadOnlyList<EpisodeAiring> airings, CancellationToken cancellationToken)
    {
        if (await ReadAsync(store, feedIds, airings, cancellationToken).ConfigureAwait(false) is { } files)
        {
            store.DeleteEpisodeFilesExcept(files.Kept);
        }
    }

    /// <summary>
    /// Reads the stores of the shows: the SHA-256 of each file that a record names, and of each that stays; null when a store cannot be
    /// read.
    /// </summary>
    private static async Task<(HashSet<string> Named, HashSet<string> Kept)?> ReadAsync(EpisodeStore store, IReadOnlyList<string> feedIds, IReadOnlyList<EpisodeAiring> airings, CancellationToken cancellationToken)
    {
        HashSet<string> named = new(StringComparer.Ordinal);
        HashSet<string> kept = new(StringComparer.Ordinal);
        foreach (string feedId in feedIds)
        {
            if (await store.ReadAsync(feedId, cancellationToken).ConfigureAwait(false) is not { } episodes)
            {
                return null;
            }

            named.UnionWith(episodes.Select(e => e.Sha256).OfType<string>());
            kept.UnionWith(episodes
                .Where(e => !EpisodeAiring.HasAired(airings, feedId, e.EpisodeId) && !EpisodeAiring.HasFailedTwice(airings, feedId, e.EpisodeId))
                .Select(e => e.Sha256)
                .OfType<string>());
        }

        return (named, kept);
    }
}
