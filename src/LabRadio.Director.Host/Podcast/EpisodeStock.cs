// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Fills the stock of episodes that can still play as new without a download (see <see cref="StockEpisodes"/>). Once a minute, after the
/// last block of the day has ended and until the first preparation of the next day starts, it downloads at most one episode, while the stock is
/// under its hours and fewer enclosures than the daily number were requested since that end; a request of a development run counts too. It
/// takes the show with the fewest episodes in stock, a tie by turn, and of it the newest episode that <see cref="EpisodeChoice"/> allows
/// for the first block of the next day and that was never requested. Dated shows and shows that have not played get no download, but the stored
/// episodes of a lasting show that has not played count towards the hours. While the store of a configured show is damaged there is no
/// download. It starts no download that could still run, or whose file could still be measured, at the start of the next preparation. While
/// it works no development run starts, and in a pause of the broadcast it begins nothing. While a preparation downloads an episode it waits for its
/// next look. With an empty timetable no day ends, so it does nothing. Its first work after each day, also with the stock off, is to trim
/// the archive to its limit: not earlier, because an unfinished preparation can use a replay that no running order names yet.
/// </summary>
/// <param name="store">The episode store.</param>
/// <param name="archive">The archive of episode files: the trim and the room for a download.</param>
/// <param name="download">The enclosure download.</param>
/// <param name="meter">The meter of a downloaded file, without which no request is sent.</param>
/// <param name="asRun">The as-run log: the end of a block, the airings and the shows that have played.</param>
/// <param name="orders">The running orders, whose last entry ends a block.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air: it counts this work, and in a pause it lets none begin.</param>
/// <param name="locks">The locks that it shares with the preparations: one episode download at a time.</param>
/// <param name="feeds">The feed list: the shows.</param>
/// <param name="programme">The programme settings: the preparation lead.</param>
/// <param name="podcast">The podcast settings: the fit allowance and the size cap.</param>
/// <param name="settings">The archive settings: the hours and the downloads a day.</param>
/// <param name="time">The clock.</param>
/// <param name="lifetime">The host lifetime: its stopping token ends the service and a download.</param>
/// <param name="logger">The logger.</param>
internal sealed class EpisodeStock(
    EpisodeStore store,
    EpisodeArchive archive,
    EnclosureDownload download,
    IEpisodeMeter meter,
    AsRunIndex asRun,
    RunningOrderStore orders,
    ProgrammeClock clock,
    Timetable timetable,
    BroadcastControl control,
    CallLocks locks,
    IOptions<FeedListSettings> feeds,
    IOptions<ProgrammeSettings> programme,
    IOptions<PodcastSettings> podcast,
    IOptions<ArchiveSettings> settings,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<EpisodeStock> logger) : BackgroundService
{
    /// <summary>The time between two looks; it only delays the start of a download.</summary>
    private static readonly TimeSpan s_interval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The hosts that took no request and the enclosure URLs that failed since the end of the day; they are not tried again before the next one.
    /// </summary>
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);

    /// <summary>The last block of the last day that has ended; the two other fields belong to it.</summary>
    private string? _lastBlockId;

    /// <summary>Whether downloads may still start after that day; null before the trim.</summary>
    private bool? _mayFill;

    /// <summary>Looks once whether there is something to do, and does it: the trim, and at most one download.</summary>
    /// <param name="cancellationToken">The token that ends a download.</param>
    /// <returns>A task that completes when the work is done.</returns>
    internal async Task LookAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        TimeSpan lead = programme.Value.PreparationLead;
        DateOnly localDay = clock.LocalDay(now);
        if (now < clock.Day(localDay).OnAirStartAt - lead)
        {
            localDay = localDay.AddDays(-1);
        }

        if (timetable.BlocksOf(localDay) is not [.., Block last] || timetable.BlocksOf(localDay.AddDays(1)) is not [Block next, ..])
        {
            return;
        }

        // A download, and as much time again for the measuring of its file.
        if (next.PlannedStart - lead - now < 2 * download.TimeLimit)
        {
            return;
        }

        if (await this.EndOfAsync(last, now, cancellationToken).ConfigureAwait(false) is not { } endedAt)
        {
            return;
        }

        if (this._lastBlockId != last.Id)
        {
            this._lastBlockId = last.Id;
            this._mayFill = null;
            this._refused.Clear();
        }

        if (this._mayFill == false || !control.TryBegin(BroadcastWork.Download))
        {
            return;
        }

        try
        {
            this._mayFill ??= await archive.MakeRoomAsync(0, keptSha256: null, cancellationToken).ConfigureAwait(false)
                && settings.Value.StockHours > 0 && settings.Value.StockDownloadsPerDay > 0 && meter.IsAvailable;
            if (this._mayFill == true && locks.Enclosures.Wait(0, cancellationToken))
            {
                try
                {
                    await this.FillAsync(new PrepareProgramme(next, SpeechReady: true), endedAt, now, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _ = locks.Enclosures.Release();
                }
            }
        }
        finally
        {
            control.End(BroadcastWork.Download);
        }
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The token of the service comes only after the web server has waited for its requests.
        CancellationToken stopping = lifetime.ApplicationStopping;
        using PeriodicTimer timer = new(s_interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stopping).ConfigureAwait(false))
            {
                try
                {
                    await this.LookAsync(stopping).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stopping.IsCancellationRequested)
                {
                    // An exception that leaves this method would stop the host.
                    logger.LogError("Look at the episode stock failed ({Failure}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The host stops. An episode whose download this cut keeps its request time, so it is not requested again.
        }
    }

    /// <summary>
    /// When the last block of a day ended: at its last record once it has a block-level record or all entries of its running order have
    /// ended, or else at its end; null while it has not ended, and before its planned start, when the block before it can still be on air. An
    /// unreadable running order counts as none.
    /// </summary>
    private async Task<DateTimeOffset?> EndOfAsync(Block last, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (now < last.PlannedStart)
        {
            return null;
        }

        IReadOnlyList<AsRunEntry> records = asRun.RecordsOf(last.Id);
        RunningOrder? order = null;
        try
        {
            order = await orders.ReadAsync(last.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // Playout and the archive log it.
        }

        DateTimeOffset? endedAt = AsRunIndex.HasEnded(records, order) ? records.Max(r => (DateTimeOffset?)r.At) : null;
        return endedAt ?? (now >= last.End ? last.End : null);
    }

    /// <summary>Downloads one episode when the stock and the number of the day allow it.</summary>
    /// <param name="window">The first block of the next day, which decides what fits.</param>
    /// <param name="endedAt">The end of the last block, from which the downloads are counted.</param>
    /// <param name="now">The time of the look.</param>
    /// <param name="cancellationToken">The token that ends the download.</param>
    private async Task FillAsync(PrepareProgramme window, DateTimeOffset endedAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string? unnamedFeedId = feeds.Value.UnnamedEpisodeFeedId;
        IReadOnlyList<EpisodeAiring> airings = asRun.EpisodeAirings(unnamedFeedId);
        List<ShowEpisodes> lasting = [];
        Dictionary<string, IReadOnlyList<EpisodeRecord>> stock = new(StringComparer.Ordinal);
        int downloads = 0;
        foreach (FeedDefinition feed in feeds.Value.Feeds.Where(f => f.Role == FeedRole.Podcast))
        {
            if (await store.ReadAsync(feed.Id, cancellationToken).ConfigureAwait(false) is not { } episodes)
            {
                // Its requests and its stock are not known, and only a repair by hand changes that.
                this._mayFill = false;
                return;
            }

            downloads += episodes.Count(e => e.RequestedAt >= endedAt);
            if (feed.Kind == ShowKind.Lasting)
            {
                lasting.Add(new ShowEpisodes(feed, episodes));
                stock.Add(feed.Id, StockEpisodes.Of(feed, episodes, airings, store.IsStored));
            }
        }

        if (downloads >= settings.Value.StockDownloadsPerDay
            || stock.Values.SelectMany(e => e).Sum(e => e.Seconds) >= TimeSpan.FromHours(settings.Value.StockHours).TotalSeconds)
        {
            return;
        }

        // The candidates come in the order of the turn, each show newest first, and the first of the fewest is taken.
        EpisodeCandidate? candidate = EpisodeChoice
            .Choose(window, lasting, airings, asRun.PlayedFeedIds(unnamedFeedId), now, podcast.Value.FitAllowance, podcast.Value.MaxEnclosureBytes, store.IsStored)
            .Candidates
            .Where(c => !c.IsStored && !this._refused.Contains(c.Episode.EnclosureUrl) && !this._refused.Contains(new Uri(c.Episode.EnclosureUrl).Host))
            .MinBy(c => stock[c.Show.Id].Count);
        if (candidate is null)
        {
            return;
        }

        if (!await archive.MakeRoomAsync(podcast.Value.MaxEnclosureBytes, keptSha256: null, cancellationToken).ConfigureAwait(false))
        {
            this._mayFill = false;
            return;
        }

        (FeedDefinition show, EpisodeRecord episode, _, _) = candidate;
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode for the stock: feed {FeedId}, episode {EpisodeId}; the show has {Count} in stock.", show.Id, episode.EpisodeId, stock[show.Id].Count);
        }

        EnclosureOutcome downloaded = await download.DownloadAsync(show, episode, cancellationToken).ConfigureAwait(false);
        if (downloaded.IsComplete)
        {
            _ = await download.StoreAsync(show.Id, episode, downloaded.Part.Value, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            this._refused.Add(downloaded.IsHostRefused ? new Uri(episode.EnclosureUrl).Host : episode.EnclosureUrl);
        }
    }
}
