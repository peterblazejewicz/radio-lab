// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Storage;

/// <summary>
/// Before the first run, deletes the <c>*.tmp</c> files of cut atomic writes and the <c>*.part</c> files of interrupted downloads, and
/// runs the start-up retention sweep of the podcast feed's episode files; no download is in flight yet. The podcast is optional, so a
/// file error in its sweep is logged and start-up goes on.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="downloader">The audio downloader; it owns the <c>*.part</c> files of the audio folder.</param>
/// <param name="episodes">The episode store; it owns the <c>*.part</c> files of the episodes folder.</param>
/// <param name="asRun">The as-run log: the aired episodes.</param>
/// <param name="feeds">The feed list: the podcast feed, whose episode files the retention sweep keeps or deletes.</param>
/// <param name="logger">The logger.</param>
internal sealed class TempFileCleanup(
    StateRootPaths paths,
    AudioDownloader downloader,
    EpisodeStore episodes,
    AsRunReader asRun,
    IOptions<FeedListSettings> feeds,
    ILogger<TempFileCleanup> logger) : IHostedService
{
    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        AtomicFile.DeleteTempFiles(paths.Root);
        downloader.DeletePartFiles();
        episodes.DeletePartFiles();
        if (feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.Podcast) is { } podcast)
        {
            try
            {
                await EpisodeRetention.SweepAtStartupAsync(episodes, podcast.Id, AsRunReader.EpisodeAirings(asRun.Records(), podcast.Id), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Start-up sweep of the episode files failed ({Failure}); start-up goes on without it.", ex.GetType().Name);
            }
        }
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
