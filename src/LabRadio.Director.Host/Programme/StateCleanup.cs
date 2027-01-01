// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Stories;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Removes old files from the state root at the start and at the end of the on-air hours of each day: the checkpoints of a block once it
/// ended, its other files 7 days later, a speech file that was not used for 30 days and that nothing needs, and the mute state of an earlier
/// build. A file with any other name stays, and so do the pair clips, the stories and the as-run log. A failure is logged, and the next
/// clean-up tries again.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="index">The as-run index, which says whether a block has ended.</param>
/// <param name="bulletins">The last good bulletin.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="feeds">The feed list, which gives the fixed phrases.</param>
/// <param name="stories">The list of the recorded stories, whose links are fixed phrases too.</param>
/// <param name="pool">The pair pool.</param>
/// <param name="speech">The speech files.</param>
/// <param name="timetable">The timetable, for the end of a block without a running order.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class StateCleanup(
    StateRootPaths paths,
    AsRunIndex index,
    LastGoodBulletinStore bulletins,
    PhraseIndex phrases,
    IOptions<FeedListSettings> feeds,
    StoryStore stories,
    PairPool pool,
    SpeechFiles speech,
    Timetable timetable,
    ProgrammeClock clock,
    TimeProvider time,
    ILogger<StateCleanup> logger) : BackgroundService
{
    /// <summary>How long the files of a block stay after its end (policy value).</summary>
    private static readonly TimeSpan s_blockAge = TimeSpan.FromDays(7);

    /// <summary>How long a speech file that nothing needs stays after its last use (policy value).</summary>
    private static readonly TimeSpan s_speechAge = TimeSpan.FromDays(30);

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            DateOnly localDay = clock.LocalDay(time.GetUtcNow());
            await this.CleanUpAsync(stoppingToken).ConfigureAwait(false);
            while (true)
            {
                TimeSpan left = clock.Day(localDay).HardOutAt - time.GetUtcNow();
                if (left > TimeSpan.Zero)
                {
                    await Task.Delay(left, time, stoppingToken).ConfigureAwait(false);
                    await this.CleanUpAsync(stoppingToken).ConfigureAwait(false);
                }

                localDay = localDay.AddDays(1);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    /// <summary>Cleans up once: first the blocks, then the speech files, because a running order that went needs none.</summary>
    /// <param name="cancellationToken">The stopping token.</param>
    /// <returns>A task that completes when the files are removed.</returns>
    internal async Task CleanUpAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        try
        {
            if (File.Exists(paths.Mute))
            {
                this.Delete(paths.Mute);
            }

            foreach (string id in this.BlockIds())
            {
                await this.CleanUpBlockAsync(id, now, cancellationToken).ConfigureAwait(false);
            }

            if (await this.ReadNeededAsync(cancellationToken).ConfigureAwait(false) is { } needed)
            {
                DateTimeOffset oldest = now - s_speechAge;
                int removed = FilesLike(paths.AudioFile("*"))
                    .Select(file => Path.GetFileNameWithoutExtension(file))
                    .Where(id => SpeechEnvelopeCodec.IsValidId(id) && !needed.Contains(id))
                    .Count(id => speech.DeleteUnused(id, oldest));
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("{Count} unused speech file(s) removed.", removed);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // An exception that leaves the service would stop the host.
            logger.LogWarning("Clean-up of the state root ended early ({Failure}).", ex.GetType().Name);
        }
    }

    private static IEnumerable<string> FilesLike(string pattern)
    {
        string folder = Path.GetDirectoryName(pattern)!;
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, Path.GetFileName(pattern)) : [];
    }

    /// <summary>
    /// Removes what is old of one block. With a running order the block has ended when the as-run log says so; without one it has at its
    /// planned end. A running order that cannot be read counts as one with no known entries, so a record of the whole block or records too
    /// old to be kept whole end it; its age is that of the planned end.
    /// </summary>
    private async Task CleanUpBlockAsync(string id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            bool hasOrder = File.Exists(paths.RunningOrder(id));
            RunningOrder? order = null;
            try
            {
                order = await AtomicFile.ReadJsonAsync<RunningOrder>(paths.RunningOrder(id), cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // Logged when the speech files that it needs are read.
            }

            DateTimeOffset end = order?.HardOutAt ?? this.PlannedEndOf(id);
            bool old = end < now - s_blockAge && (!hasOrder || index.HasEnded(id, order));
            bool removed = true;
            if (old)
            {
                foreach (string file in this.FilesOf(id).Where(File.Exists))
                {
                    removed &= this.Delete(file);
                }
            }

            string checkpoints = paths.ProgrammeCheckpoints(id);
            if (end <= now && Directory.Exists(checkpoints))
            {
                Directory.Delete(checkpoints, recursive: true);
            }

            if (old && removed && logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Old files of {ProgrammeId} removed.", id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Files of {ProgrammeId} not removed ({Failure}).", id, ex.GetType().Name);
        }
    }

    /// <summary>Removes one file; a failure is logged.</summary>
    /// <returns>False when the file stays.</returns>
    private bool Delete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("{File} not removed ({Failure}).", paths.Relative(file), ex.GetType().Name);
            return false;
        }
    }

    /// <summary>The files of a block beside its checkpoints; each name is made from the whole id, because one id can be the start of another.</summary>
    private string[] FilesOf(string id) => [paths.RunningOrder(id), paths.FillOrder(id), paths.Segments(id), paths.Preparation(id)];

    /// <summary>The ids of the blocks that have a file or a checkpoint folder; a name that is not made from a programme id gives none.</summary>
    private List<string> BlockIds() =>
    [
        .. this.FilesOf("*")
            .SelectMany(pattern => FilesLike(pattern).Select(file => Path.GetFileName(file)[..^(Path.GetFileName(pattern).Length - 1)]))
            .Concat(Directory.Exists(paths.Checkpoints) ? Directory.EnumerateDirectories(paths.Checkpoints).Select(folder => Path.GetFileName(folder)) : [])
            .Where(ProgrammeIds.IsProgrammeId)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// The end of a block in the timetable. For an id that the timetable does not have it is the end of the on-air hours: the date of an
    /// id without a block is the UTC date of its start, which in a zone east of UTC can be that of the local day before.
    /// </summary>
    private DateTimeOffset PlannedEndOf(string id)
    {
        DateOnly date = ProgrammeIds.DateOf(id)!.Value;
        if (timetable.BlocksOf(date).FirstOrDefault(b => b.Id == id) is { } block)
        {
            return block.End;
        }

        ProgrammeDay next = clock.Day(date.AddDays(1));
        return (DateOnly.FromDateTime(next.OnAirStartAt.UtcDateTime) == date ? next : clock.Day(date)).HardOutAt;
    }

    /// <summary>
    /// Reads which audio files something needs: every pair clip, the fixed phrases, the last good bulletin, and every running order and
    /// fill order that is there.
    /// </summary>
    /// <returns>The audio ids; null when one of these cannot be read, because then any file could be a needed one.</returns>
    private async Task<HashSet<string>?> ReadNeededAsync(CancellationToken cancellationToken)
    {
        string file = paths.PairPool;
        try
        {
            HashSet<string> needed = pool.ClipKeys();
            file = paths.PhraseIndex;
            needed.UnionWith(await phrases.AudioIdsOfAsync(StationPhrases.TextsOf(feeds.Value.Feeds, stories.Read()), cancellationToken).ConfigureAwait(false));
            file = paths.LastGoodBulletin;
            LastGoodBulletin? bulletin = await bulletins.ReadAsync(cancellationToken).ConfigureAwait(false);
            needed.UnionWith(bulletin?.Entries.Select(e => e.AudioKey) ?? []);
            foreach (string orderFile in FilesLike(paths.RunningOrder("*")))
            {
                file = orderFile;
                RunningOrder? order = await AtomicFile.ReadJsonAsync<RunningOrder>(orderFile, cancellationToken).ConfigureAwait(false);
                needed.UnionWith(order?.Entries.Select(e => e.AudioKey) ?? []);
            }

            return needed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("{File} not readable ({Failure}): no speech file is removed.", paths.Relative(file), ex.GetType().Name);
            return null;
        }
    }
}
