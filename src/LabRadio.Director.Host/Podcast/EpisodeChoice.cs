// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Chooses the episode of a programme from the episode store. An episode is eligible when its file is stored, or when its enclosure
/// has never been requested, so no URL is requested twice. The newest eligible episode wins: by publication time, else by the time it
/// was first read, then by episode id in ordinal order.
/// </summary>
internal static class EpisodeChoice
{
    /// <summary>Chooses the episode.</summary>
    /// <param name="episodes">The episodes of the store.</param>
    /// <param name="isStored">Whether the episode file of a SHA-256 is present.</param>
    /// <returns>The chosen episode; null when none is eligible.</returns>
    public static EpisodeRecord? Choose(IEnumerable<EpisodeRecord> episodes, Func<string, bool> isStored) =>
        episodes
            .Where(e => (e.Sha256 is { } sha256 && isStored(sha256)) || e.RequestedAt is null)
            .OrderByDescending(e => e.PublishedAt ?? e.FetchedAt)
            .ThenBy(e => e.EpisodeId, StringComparer.Ordinal)
            .FirstOrDefault();
}
