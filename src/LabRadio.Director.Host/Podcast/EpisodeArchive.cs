// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// The archive of episode files: it keeps their total size, part files included, within the storage limit, and it alone decides which
/// file goes. A removed file never comes back, because its enclosure is not requested again, so a file stays while a running order names
/// it whose programme has not ended, while a block holds its episode and has not ended the entry with it, while a repeat of a block that
/// names its episode has not ended, and while one of its records is of an episode of a configured show that has neither aired nor failed
/// in two scheduled programmes; a dated show gives up such an episode when it is over the age limit. A file that no record names stays
/// while the store of any show cannot be read, and while an episode that a block holds was requested and has no file yet, because it can
/// be its own. A running order that cannot be read, of a programme with no programme-level record, an as-run log that cannot be opened or
/// a folder that cannot be listed stops every removal and every download. No block chooses an episode during a removal. A running order
/// from two or more UTC days ago counts as ended and is not read.
/// </summary>
/// <param name="store">The episode store: the records and the files.</param>
/// <param name="orders">The running orders, which name the files of programmes that have not ended.</param>
/// <param name="asRun">The as-run log: the airings, the failed plays and the ends of the programmes.</param>
/// <param name="reservations">The episodes that the blocks hold and those that a repeat takes.</param>
/// <param name="clock">The programme clock, which gives the broadcast day.</param>
/// <param name="feeds">The feed list: the configured shows.</param>
/// <param name="settings">The archive settings: the storage limit.</param>
/// <param name="time">The clock of the episode age and of the end of a repeat.</param>
/// <param name="logger">The logger of each removal and each refusal.</param>
internal sealed class EpisodeArchive(
    EpisodeStore store,
    RunningOrderStore orders,
    AsRunIndex asRun,
    Reservations reservations,
    ProgrammeClock clock,
    IOptions<FeedListSettings> feeds,
    IOptions<ArchiveSettings> settings,
    TimeProvider time,
    ILogger<EpisodeArchive> logger)
{
    /// <summary>
    /// Why a file may go, logged by its name in snake_case. Files go in this order; the two reasons of dated shows are first, because
    /// those files go also when there is room.
    /// </summary>
    private enum RemovalReason
    {
        /// <summary>The episode of a dated show is over the age limit.</summary>
        DatedTooOld,

        /// <summary>The episode of a dated show has aired.</summary>
        DatedAired,

        /// <summary>No record names the file.</summary>
        NoRecord,

        /// <summary>The show is not in the feed list.</summary>
        ShowNotConfigured,

        /// <summary>The play failed in two scheduled programmes.</summary>
        PlayFailed,

        /// <summary>The episode of a lasting show has aired.</summary>
        Aired,
    }

    /// <summary>
    /// Removes the files of dated shows whose episodes have aired or are over the age limit, whether or not room is needed. A file stays
    /// that a record of another kind of show also names.
    /// </summary>
    /// <param name="newsroom">The reports of the work for the block whose preparation asks, or for the stock.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the files are removed.</returns>
    public async Task RemoveDatedAsync(NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        try
        {
            _ = await reservations.ReadAsync(
                clock.LocalDay(time.GetUtcNow()),
                async held =>
                {
                    if (await this.ReadAsync(held, keptSha256: null, newsroom, cancellationToken).ConfigureAwait(false) is not { } files)
                    {
                        return false;
                    }

                    long used = files.UsedBytes;
                    foreach (RemovableFile file in files.Removable.Where(f => f.Reason is RemovalReason.DatedTooOld or RemovalReason.DatedAired))
                    {
                        used = this.Remove(file, used, newsroom);
                    }

                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            newsroom.Fail(PersonaId.Recordings);
            this.LogFailure(ex);
        }
    }

    /// <summary>
    /// Makes room for a download of up to a number of bytes: removes files in the order of their reasons, aired ones by their last airing
    /// from the longest ago, until the bytes fit into the storage limit. When all files that may go would not be enough, or while the used
    /// size is over a limit that was lowered, there is no room and nothing is removed. A call for 0 bytes trims the archive to a lowered
    /// limit: it removes files until the limit holds or only protected ones are left.
    /// </summary>
    /// <param name="bytes">The largest size of the download; 0 for a trim.</param>
    /// <param name="keptSha256">The SHA-256 of the stored file that the present preparation plays when the download fails; null for none. It stays.</param>
    /// <param name="newsroom">The reports of the work for the block whose preparation asks, or for the stock.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when a download of these bytes keeps the limit; false when none may start.</returns>
    public async Task<bool> MakeRoomAsync(long bytes, string? keptSha256, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        try
        {
            return await reservations.ReadAsync(
                clock.LocalDay(time.GetUtcNow()),
                async held => await this.ReadAsync(held, keptSha256, newsroom, cancellationToken).ConfigureAwait(false) is { } files && this.MakeRoom(files.UsedBytes, files.Removable, bytes, newsroom),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            newsroom.Fail(PersonaId.Recordings);
            this.LogFailure(ex);
            return false;
        }
    }

    /// <summary>Reads the used size, part files included, and the number of episode files. It changes nothing, so the caller needs no gate.</summary>
    /// <returns>The size in bytes and the number; null when the files cannot be read.</returns>
    public (long UsedBytes, int EpisodeFiles)? ReadUsage()
    {
        try
        {
            IReadOnlyList<FileInfo> files = store.Files();
            return (files.Sum(f => f.Length), files.Count(f => !f.Name.EndsWith(StateRootPaths.EpisodePartSuffix, StringComparison.Ordinal)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Size of the episode archive not read ({Failure}).", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Removes files in their order until the bytes of a download fit into the storage limit.</summary>
    /// <returns>True when they fit.</returns>
    private bool MakeRoom(long usedBytes, IReadOnlyList<RemovableFile> removableFiles, long bytes, NewsroomReports newsroom)
    {
        long max = settings.Value.MaxBytes;
        long used = usedBytes;
        long removable = removableFiles.Sum(f => f.Bytes);
        if (bytes > 0 && (used > max || used - removable + bytes > max))
        {
            logger.LogWarning("No room for a download: {UsedBytes} of {MaxBytes} bytes used, {RemovableBytes} can be removed, {Bytes} needed.", used, max, removable, bytes);
            return false;
        }

        foreach (RemovableFile file in removableFiles)
        {
            if (used + bytes <= max)
            {
                break;
            }

            used = this.Remove(file, used, newsroom);
        }

        if (used + bytes <= max)
        {
            return true;
        }

        logger.LogWarning("Archive over its limit: {UsedBytes} of {MaxBytes} bytes used, and only protected files are left.", used, max);
        return false;
    }

    /// <summary>Reads the used size and the files that may go, in the order in which they go; null when a running order cannot be read.</summary>
    private async Task<(long UsedBytes, IReadOnlyList<RemovableFile> Removable)?> ReadAsync(HeldChoices held, string? keptSha256, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        if (await this.ReadNamedFilesAsync(cancellationToken).ConfigureAwait(false) is not { } named)
        {
            newsroom.Fail(PersonaId.Recordings);
            return null;
        }

        // Fill that playout has aired does not play again in its block, so its file is free from then on; what a running order names is kept above.
        // A repeat that is on air can have chosen nothing yet, so its end counts and not what it holds.
        HashSet<ChosenEpisode> needed =
        [
            .. held.Episodes
                .Where(h => !asRun.RecordsOf(h.BlockId).Any(r => r.Event == AsRunEvent.Ended && r.FeedId == h.Episode.FeedId && r.RefIds.Contains(h.Episode.EpisodeId)))
                .Select(h => h.Episode),
            .. held.Day.Where(b => held.Day.Any(r => r.Block.Repeats == b.Block.Id && r.Block.End > time.GetUtcNow())).SelectMany(b => b.Planned),
        ];

        // After the running orders, so that the last airing of a programme that ends in between counts.
        IReadOnlyList<EpisodeAiring> airings = asRun.EpisodeAirings(feeds.Value.UnnamedEpisodeFeedId);
        List<(string Sha256, (RemovalReason Reason, DateTimeOffset? AiredAt)? MayGo)> verdicts = [];
        bool mayRemoveUnnamed = true;
        foreach (string feedId in store.FeedIds())
        {
            if (await store.TryReadAsync(feedId, cancellationToken).ConfigureAwait(false) is not { } episodes)
            {
                mayRemoveUnnamed = false;
                continue;
            }

            // Between the end of a download and the write of its record the file has no record.
            mayRemoveUnnamed &= !episodes.Any(e => e is { RequestedAt: not null, Sha256: null } && needed.Contains(new ChosenEpisode(feedId, e.EpisodeId)));

            FeedDefinition? show = feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.Podcast && f.Id == feedId);
            verdicts.AddRange(episodes.Where(e => e.Sha256 is not null).Select(e => (e.Sha256!, needed.Contains(new ChosenEpisode(feedId, e.EpisodeId)) ? null : this.MayGo(show, e, airings))));
        }

        ILookup<string, (RemovalReason Reason, DateTimeOffset? AiredAt)?> verdictsOf = verdicts.ToLookup(v => v.Sha256, v => v.MayGo, StringComparer.Ordinal);
        IReadOnlyList<FileInfo> files = store.Files();
        List<RemovableFile> removable = [];
        foreach (FileInfo file in files.Where(f => !f.Name.EndsWith(StateRootPaths.EpisodePartSuffix, StringComparison.Ordinal)))
        {
            string sha256 = Path.GetFileNameWithoutExtension(file.Name);
            if (named.Contains(sha256) || sha256 == keptSha256)
            {
                continue;
            }

            if (!verdictsOf.Contains(sha256))
            {
                if (mayRemoveUnnamed)
                {
                    removable.Add(new RemovableFile(sha256, file.Length, RemovalReason.NoRecord, null));
                }
            }
            else if (verdictsOf[sha256].All(v => v is not null))
            {
                // Each record lets the file go; the one that needs it longest gives the reason and the airing.
                (RemovalReason reason, DateTimeOffset? airedAt) = verdictsOf[sha256].Max()!.Value;
                removable.Add(new RemovableFile(sha256, file.Length, reason, airedAt));
            }
        }

        return (files.Sum(f => f.Length), [.. removable.OrderBy(f => f.Reason).ThenBy(f => f.AiredAt)]);
    }

    /// <summary>The SHA-256 of each episode file that a running order names whose programme has not ended; null when one cannot be read.</summary>
    private async Task<HashSet<string>?> ReadNamedFilesAsync(CancellationToken cancellationToken)
    {
        HashSet<string> named = new(StringComparer.Ordinal);

        // A programme ends at its hard out, less than a day after its start, so one from before yesterday has ended, with or without records.
        DateOnly lastEndedDay = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-2);
        foreach (string programmeId in orders.ProgrammeIds())
        {
            if (ProgrammeIds.DateOf(programmeId) <= lastEndedDay || asRun.HasEnded(programmeId, order: null))
            {
                continue;
            }

            RunningOrder? order = null;
            try
            {
                order = await orders.ReadAsync(programmeId, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // Logged below, as a file that is gone since the listing.
            }

            if (order is null)
            {
                logger.LogError("Running order of {ProgrammeId} is unreadable: no episode file is removed and no download starts.", programmeId);
                return null;
            }

            if (!asRun.HasEnded(programmeId, order))
            {
                named.UnionWith(order.Entries.Where(e => e.Kind == EntryKind.Episode).Select(e => e.AudioKey));
            }
        }

        return named;
    }

    /// <summary>Why the file of an episode may go, with the last airing of an aired one; null while its show still needs it.</summary>
    /// <param name="show">The show; null when it is not configured.</param>
    /// <param name="episode">The record of the episode.</param>
    /// <param name="airings">The airings of the as-run log.</param>
    private (RemovalReason Reason, DateTimeOffset? AiredAt)? MayGo(FeedDefinition? show, EpisodeRecord episode, IReadOnlyList<EpisodeAiring> airings)
    {
        if (show is null)
        {
            return (RemovalReason.ShowNotConfigured, null);
        }

        DateTimeOffset? airedAt = airings.FirstOrDefault(a => a.FeedId == show.Id && a.EpisodeId == episode.EpisodeId)?.LastPlayedAt;
        if (show.Kind == ShowKind.Dated && airedAt is not null)
        {
            return (RemovalReason.DatedAired, null);
        }

        // Never true for a lasting show, which has no age limit.
        if (EffectiveTime.Of(episode.PublishedAt, episode.FetchedAt) < time.GetUtcNow() - show.MaxItemAge)
        {
            return (RemovalReason.DatedTooOld, null);
        }

        if (EpisodeAiring.HasFailedTwice(airings, show.Id, episode.EpisodeId))
        {
            return (RemovalReason.PlayFailed, null);
        }

        return airedAt is null ? null : (RemovalReason.Aired, airedAt);
    }

    /// <summary>Removes a file and logs it.</summary>
    /// <returns>The used size after the removal.</returns>
    private long Remove(RemovableFile file, long usedBytes, NewsroomReports newsroom)
    {
        using PersonaWork removal = newsroom.Begin(PersonaId.Recordings);
        store.DeleteEpisodeFile(file.Sha256);
        removal.Done();
        long used = usedBytes - file.Bytes;
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode file removed: {Sha256}, {Reason}, {UsedBytes} bytes used after it.", file.Sha256, RecordJson.NameOf(file.Reason), used);
        }

        return used;
    }

    private void LogFailure(Exception failure) =>
        logger.LogWarning("Episode archive not read or changed ({Failure}): no download starts.", failure.GetType().Name);

    /// <summary>A file that may go.</summary>
    /// <param name="Sha256">The SHA-256 of the file.</param>
    /// <param name="Bytes">Its size.</param>
    /// <param name="Reason">Why it may go.</param>
    /// <param name="AiredAt">The last airing of an aired episode of a lasting show; else null.</param>
    private sealed record RemovableFile(string Sha256, long Bytes, RemovalReason Reason, DateTimeOffset? AiredAt);
}
