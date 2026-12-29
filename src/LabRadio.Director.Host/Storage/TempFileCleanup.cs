// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Storage;

/// <summary>
/// Before the first run, deletes the <c>*.tmp</c> files of cut atomic writes and the part files of interrupted downloads; no download is
/// in flight yet. The episode files stay: the archive decides about them when it needs room.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="downloader">The audio downloader; it owns the <c>*.part</c> files of the audio folder.</param>
/// <param name="episodes">The episode store; it owns the <c>*.part.mp3</c> files of the episodes folder, and the <c>*.part</c> files of earlier builds there.</param>
internal sealed class TempFileCleanup(StateRootPaths paths, AudioDownloader downloader, EpisodeStore episodes) : IHostedService
{
    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        AtomicFile.DeleteTempFiles(paths.Root);
        downloader.DeletePartFiles();
        episodes.DeletePartFiles();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
