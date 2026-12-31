// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Podcast;

/// <summary>
/// Fills the stock of episodes that can still play as new without a download (see <see cref="StockEpisodes"/>). Once a minute, between the
/// preparations and also while a block is on air, it downloads at most one episode, while the stock is under its hours and fewer enclosures
/// than the daily number were requested on this UTC day; a request of a preparation counts too. It takes, of the lasting shows that a block
/// of the timetable names, the one whose stored new episodes last for the fewest of its coming blocks, a tie by turn, and of it the newest
/// episode that was never requested and fits one of its blocks. Dated shows and shows that have not played get no download, but the stored
/// episodes of a lasting show that has not played count towards the hours. While the store of a configured show is damaged there is no
/// download. It starts none while a preparation is due or runs, and none that could still run, or whose file could still be measured, at
/// the start of the next preparation. While it works no development run starts, and in a pause of the broadcast it begins nothing. While
/// a preparation downloads an episode it waits for its next look. With an empty timetable it does nothing. Its first work before each
/// preparation, also with the stock off, is to trim the archive to its limit.
/// </summary>
/// <param name="store">The episode store.</param>
/// <param name="archive">The archive of episode files: the trim and the room for a download.</param>
/// <param name="download">The enclosure download.</param>
/// <param name="meter">The meter of a downloaded file, without which no request is sent.</param>
/// <param name="asRun">The as-run log: the blocks with a record of the whole programme, the airings and the shows that have played.</param>
/// <param name="orders">The running orders, which show the blocks that are prepared.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air: it counts this work, and in a pause it lets none begin.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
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
    Timetable timetable,
    BroadcastControl control,
    NewsroomStatus newsroom,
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
    /// The hosts that took no request and the enclosure URLs that failed; they are not tried again before the next preparation.
    /// </summary>
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);

    /// <summary>The block whose preparation comes next; the two other fields belong to the time before it.</summary>
    private string? _nextBlockId;

    /// <summary>Whether downloads may still start before that preparation; null before the trim.</summary>
    private bool? _mayFill;

    /// <summary>Looks once whether there is something to do, and does it: the trim, and at most one download.</summary>
    /// <param name="cancellationToken">The token that ends a download.</param>
    /// <returns>A task that completes when the work is done.</returns>
    internal async Task LookAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();

        // A block is prepared once it has its running order or a record of the whole programme; until then its preparation is due.
        HashSet<string> written = [.. orders.ProgrammeIds()];
        if (timetable.BlocksFrom(now).FirstOrDefault(b => !written.Contains(b.Id) && !asRun.HasEnded(b.Id, order: null)) is not { } next)
        {
            return;
        }

        // A download, and as much time again for the measuring of its file.
        if (next.PlannedStart - programme.Value.PreparationLead - now < 2 * download.TimeLimit)
        {
            return;
        }

        if (this._nextBlockId != next.Id)
        {
            this._nextBlockId = next.Id;
            this._mayFill = null;
            this._refused.Clear();
        }

        if (this._mayFill == false || !control.TryBegin(BroadcastWork.Download))
        {
            return;
        }

        try
        {
            this._mayFill ??= await archive.MakeRoomAsync(0, keptSha256: null, newsroom.NoBlock, cancellationToken).ConfigureAwait(false)
                && settings.Value.StockHours > 0 && settings.Value.StockDownloadsPerDay > 0 && meter.IsAvailable;
            if (this._mayFill == true && locks.Enclosures.Wait(0, cancellationToken))
            {
                try
                {
                    await this.FillAsync(timetable.BlocksOf(next.BroadcastDay), now, cancellationToken).ConfigureAwait(false);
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

    /// <summary>Downloads one episode when the stock and the number of the day allow it.</summary>
    /// <param name="day">The blocks of a broadcast day, which tell the shows to stock and the time that they have.</param>
    /// <param name="now">The time of the look.</param>
    /// <param name="cancellationToken">The token that ends the download.</param>
    private async Task FillAsync(IReadOnlyList<Block> day, DateTimeOffset now, CancellationToken cancellationToken)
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

            downloads += episodes.Count(e => e.RequestedAt?.UtcDateTime.Date == now.UtcDateTime.Date);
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

        Dictionary<string, Block[]> blocksOf = lasting.ToDictionary(
            s => s.Show.Id,
            s => day.Where(b => b.Shows.Contains(s.Show.Id)).ToArray(),
            StringComparer.Ordinal);
        ShowEpisodes[] named = [.. lasting.Where(s => blocksOf[s.Show.Id].Length > 0)];
        Dictionary<string, Block> longestOf = named.ToDictionary(s => s.Show.Id, s => Longest(blocksOf[s.Show.Id]), StringComparer.Ordinal);
        Block longest = Longest(longestOf.Values);

        // The candidates come in the order of the turn, each show newest first, and the first of the show with the fewest blocks is taken.
        EpisodeCandidate? candidate = EpisodeChoice
            .Choose(longest, namedFeedId: null, named, airings, asRun.PlayedFeedIds(unnamedFeedId), held: [], taken: [], day: [], now, TimeLeft(longest), podcast.Value.MaxEnclosureBytes, store.IsStored)
            .Candidates
            .Where(c => !c.IsStored && !this._refused.Contains(c.Episode.EnclosureUrl) && !this._refused.Contains(new Uri(c.Episode.EnclosureUrl).Host))
            .Where(c => c.Episode.FeedSeconds is not { } seconds || EpisodeChoice.Fits(TimeLeft(longestOf[c.Show.Id]), seconds))
            .MinBy(c => CoveredBlocks(c.Show.Id));
        if (candidate is null)
        {
            return;
        }

        if (!await archive.MakeRoomAsync(podcast.Value.MaxEnclosureBytes, keptSha256: null, newsroom.NoBlock, cancellationToken).ConfigureAwait(false))
        {
            this._mayFill = false;
            return;
        }

        (FeedDefinition show, EpisodeRecord episode, _, _) = candidate;
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Episode for the stock: feed {FeedId}, episode {EpisodeId}; the show has {Count} in stock.", show.Id, episode.EpisodeId, stock[show.Id].Count);
        }

        EnclosureOutcome downloaded = await download.DownloadAsync(show, episode, newsroom.NoBlock, cancellationToken).ConfigureAwait(false);
        if (downloaded.IsComplete)
        {
            _ = await download.StoreAsync(show.Id, episode, downloaded.Part.Value, newsroom.NoBlock, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            this._refused.Add(downloaded.IsHostRefused ? new Uri(episode.EnclosureUrl).Host : episode.EnclosureUrl);
        }

        static Block Longest(IEnumerable<Block> blocks) => blocks.MaxBy(b => b.End - b.PlannedStart)!;

        TimeSpan TimeLeft(Block block) => EpisodeChoice.TimeLeft(block, podcast.Value.FitAllowance, programme.Value.EntryGap, []);

        // The stored new seconds of a show over the mean seconds that a block has for it: its length over the number of its shows.
        double CoveredBlocks(string feedId) =>
            stock[feedId].Sum(e => e.Seconds ?? 0) / blocksOf[feedId].Average(b => (b.End - b.PlannedStart).TotalSeconds / b.Shows.Count);
    }
}
