// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Speech;

namespace LabRadio.Director.Host.Storage;

/// <summary>Deletes the <c>*.tmp</c> files of cut atomic writes and the <c>*.part</c> files of interrupted downloads before the first run (FR-015, FR-041).</summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="downloader">The audio downloader; it owns the <c>*.part</c> files.</param>
internal sealed class TempFileCleanup(StateRootPaths paths, AudioDownloader downloader) : IHostedService
{
    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Directory.Exists(paths.Root))
        {
            foreach (string temp in Directory.EnumerateFiles(paths.Root, "*" + AtomicFile.TempExtension, SearchOption.AllDirectories))
            {
                File.Delete(temp);
            }
        }

        downloader.DeletePartFiles();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
