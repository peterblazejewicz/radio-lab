// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The source hosted service: one loop per feed of the feed list, each fetching its feed through its host's <see
/// cref="FetchEtiquette"/>. A news feed's loop fetches as soon as the etiquette allows, also at start-up (an empty or stale store is
/// filled by the first allowed fetch), stores the items in <see cref="ItemStore"/>, then waits for the next fetch time in steps of at
/// most <see cref="MaxWait"/>, so a far next fetch time (a large <c>ttl</c> or <c>syn</c> period) never exceeds the longest timer; a
/// step that ends early gives a not-due attempt with no request. An exception of a news attempt is logged and the next attempt waits the
/// feed interval. The loop of each podcast feed goes from block to block, from the day of the start: a dated show is fetched before the
/// preparation of each block with news, a lasting show before the first preparation of the day. A dated show of a timetable with no news
/// has no loop. A block whose preparation has started gets no attempt, and neither does one whose attempt stored a next fetch in the
/// window of the next block. The provider makes no second fetch for a block and none for one before the last block it fetched for, so an
/// attempt after a change of the timetable or a restart sends nothing. Else the fetch time is the next fetch time the provider stored when
/// it is inside the fetch window of the block, else (no state, a downtime, a failed attempt, a floor, or a timetable that changed) a time
/// drawn for the block. A state with no time of a last request, of an earlier build, keeps a stored time that is not before the window. A
/// fetch time at or after the preparation start skips the block; else the loop waits for it in steps of at most <see cref="MaxWait"/> and
/// makes one attempt that must end before the preparation start, with the preparation start of the next block for the provider's next fetch
/// time, whatever its outcome, and stores a read in <see cref="EpisodeStore"/>. An attempt inside a hold of the host sends nothing and is
/// made again at the end of the hold when that is before the preparation start; so is, once for each block, an attempt whose own read of
/// robots.txt got the hold. That count is kept in memory: a restart inside the hold begins it again, and the feed still gets at most one
/// request for the block. An exception of a podcast attempt is logged and the loop waits for the preparation start before the next block. A
/// feed that fails or gives no answer holds only its own loop. A stopped source ends its loop; cancellation of the host ends every loop.
/// </summary>
/// <param name="feeds">The feed list.</param>
/// <param name="programme">The programme settings: the preparation lead and the start of the on-air hours.</param>
/// <param name="entries">The timetable setting, which tells whether a block has news.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="clock">The programme clock.</param>
/// <param name="providers">The etiquette providers by host.</param>
/// <param name="states">The per-host fetch state: the stored next fetch time of each podcast feed.</param>
/// <param name="items">The item store of the news feeds.</param>
/// <param name="episodes">The episode store of the podcast feeds.</param>
/// <param name="newsroom">The status of the newsroom. A read reports itself; the entries that cannot be stored after it are reported here.</param>
/// <param name="time">The clock of the waits.</param>
/// <param name="logger">The logger.</param>
internal sealed class FeedSourceService(
    IOptions<FeedListSettings> feeds,
    IOptions<ProgrammeSettings> programme,
    IOptions<TimetableSettings> entries,
    Timetable timetable,
    ProgrammeClock clock,
    FetchEtiquetteRegistry providers,
    FetchStateStore states,
    ItemStore items,
    EpisodeStore episodes,
    NewsroomStatus newsroom,
    TimeProvider time,
    ILogger<FeedSourceService> logger) : BackgroundService
{
    /// <summary>The longest single wait, 24 h: far below the timer limit of about 49.7 days.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromHours(24);

    /// <inheritdoc/>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(feeds.Value.Feeds.Select(f => f.Role == FeedRole.Podcast ? this.RunPodcastAsync(f, stoppingToken) : this.RunAsync(f, stoppingToken)));

    private async Task RunAsync(FeedDefinition feed, CancellationToken stoppingToken)
    {
        FetchEtiquette etiquette = providers.For(feed.Url.Host);
        while (true)
        {
            DateTimeOffset next;
            FeedFetch? fetch = null;
            try
            {
                fetch = await etiquette.FetchNewsFeedAsync(feed, DateTimeOffset.MaxValue, stoppingToken).ConfigureAwait(false);
                if (fetch.Kind == FeedFetchKind.Stopped)
                {
                    return;
                }

                if (fetch.Document is { } document)
                {
                    await items.MergeAsync(feed.Id, document.Items, stoppingToken).ConfigureAwait(false);
                }

                next = fetch.NextFetchAt;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                this.ReportNotStored(fetch);
                next = time.GetUtcNow() + feed.Interval!.Value;
                logger.LogError("Feed source attempt failed ({Failure}) for {FeedId}; next attempt at {Next}.", ex.GetType().Name, feed.Id, next);
            }

            TimeSpan remaining = next - time.GetUtcNow();
            TimeSpan wait = remaining < MaxWait ? remaining : MaxWait;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunPodcastAsync(FeedDefinition feed, CancellationToken stoppingToken)
    {
        if (feed.Kind == ShowKind.Dated && !entries.Value.Entries.Any(e => e.News))
        {
            return;
        }

        FetchEtiquette etiquette = providers.For(feed.Url.Host);
        IEnumerable<(string Id, DateTimeOffset PreparationStart)> blocks = this.FetchedBlocks(feed, clock.LocalDay(time.GetUtcNow()));
        foreach (((string blockId, DateTimeOffset preparationStart), (_, DateTimeOffset nextPreparationStart)) in blocks.Zip(blocks.Skip(1)))
        {
            // A block whose preparation has started gets no attempt: its write would move the next fetch past the window of the next one.
            if (time.GetUtcNow() >= preparationStart)
            {
                continue;
            }

            FeedFetch? fetch = null;
            try
            {
                FetchState? state = await states.ReadAsync(feed.Url.Host, stoppingToken).ConfigureAwait(false);
                FeedFetchState? schedule = state?.Feed(feed.Url.AbsoluteUri);

                // The windows of two blocks that start close together overlap: a time in both is that of the first one. A time in the window
                // of the next block only leaves this one out: its fetch was made, or it came into the timetable after the time was stored,
                // and then it loses its first fetch.
                DateTimeOffset fetchAt = schedule is not null && IsStoredTimeOfTheBlock(feed, preparationStart, schedule) ? schedule.NextFetchAt
                    : schedule is not null && FetchEtiquette.IsInWindow(feed, nextPreparationStart, schedule.NextFetchAt) ? preparationStart
                    : etiquette.FetchAt(feed, preparationStart);
                bool isAfterRobotsHold = false;
                while (fetchAt < preparationStart)
                {
                    await this.WaitUntilAsync(fetchAt, stoppingToken).ConfigureAwait(false);
                    fetch = await etiquette.FetchPodcastFeedAsync(feed, blockId, preparationStart, nextPreparationStart, isAfterRobotsHold, stoppingToken).ConfigureAwait(false);
                    if (fetch.Kind == FeedFetchKind.Stopped)
                    {
                        return;
                    }

                    if (fetch.Document is { } document)
                    {
                        await episodes.MergeAsync(feed, document, time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                    }

                    isAfterRobotsHold |= fetch.Kind == FeedFetchKind.Held;
                    fetchAt = fetch.Kind is FeedFetchKind.Held or FeedFetchKind.NotDue ? fetch.NextFetchAt : preparationStart;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                this.ReportNotStored(fetch);
                logger.LogError("Podcast feed attempt failed ({Failure}) for {FeedId}; next attempt before the preparation of the next block that needs it.", ex.GetType().Name, feed.Id);
                await this.WaitUntilAsync(preparationStart, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The blocks before whose preparation a podcast feed is fetched, in the order of air and without an end: each block with news for a dated
    /// show; for a lasting show the first block of the day, which starts with the on-air hours, also when nothing is scheduled, because a
    /// development run takes its episodes too.
    /// </summary>
    private IEnumerable<(string Id, DateTimeOffset PreparationStart)> FetchedBlocks(FeedDefinition feed, DateOnly day)
    {
        TimeSpan lead = programme.Value.PreparationLead;
        for (; ; day = day.AddDays(1))
        {
            if (feed.Kind == ShowKind.Lasting)
            {
                yield return (ProgrammeIds.Block(day, programme.Value.OnAirStart), clock.Day(day).OnAirStartAt - lead);
                continue;
            }

            foreach (Block block in timetable.BlocksOf(day).Where(b => b.News))
            {
                yield return (block.Id, block.PlannedStart - lead);
            }
        }
    }

    /// <summary>
    /// Reports the failure of an attempt that had read a document: only its entries were still to be stored. The read reports its own failure,
    /// and an attempt that ends before it, because the fetch state of the host cannot be read, has no work to report.
    /// </summary>
    private void ReportNotStored(FeedFetch? fetch)
    {
        if (fetch?.Document is not null)
        {
            newsroom.NoBlock.Fail(PersonaId.FeedIntake);
        }
    }

    /// <summary>Whether the stored next fetch is the fetch time of the block whose preparation starts at the given time.</summary>
    private static bool IsStoredTimeOfTheBlock(FeedDefinition feed, DateTimeOffset preparationStart, FeedFetchState schedule) =>
        schedule.LastRequestAt is null
            ? schedule.NextFetchAt >= FetchEtiquette.EarliestFetchAt(feed, preparationStart)
            : FetchEtiquette.IsInWindow(feed, preparationStart, schedule.NextFetchAt);

    /// <summary>Waits until an instant in steps of at most <see cref="MaxWait"/>; one in the past returns at once.</summary>
    private async Task WaitUntilAsync(DateTimeOffset due, CancellationToken stoppingToken)
    {
        for (TimeSpan left = due - time.GetUtcNow(); left > TimeSpan.Zero; left = due - time.GetUtcNow())
        {
            await Task.Delay(left < MaxWait ? left : MaxWait, time, stoppingToken).ConfigureAwait(false);
        }
    }
}
