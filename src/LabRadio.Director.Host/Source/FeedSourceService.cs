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
/// feed interval. The loop of each podcast feed runs once per programme day, from the day of the start: a day whose preparation start
/// has passed gets no attempt, and so does a day whose attempt stored a next fetch in the window of the next day. The provider sends no
/// second request on a day whose request for the feed is stored, so an attempt after the programme time moved sends nothing. Else the
/// fetch time is the next fetch time the provider stored when it is inside the day's fetch window, else (no state, a downtime, a failed attempt, a floor, or a programme time that
/// moved) a time drawn for the day. A state with no programme day, of an earlier build, keeps a stored time that is not before the
/// window. A fetch time at or after the day's preparation start skips the day; else the loop waits for it in steps of at most <see
/// cref="MaxWait"/> and makes one attempt that must end before the preparation start, with the next programme day's preparation start
/// for the provider's next fetch time, whatever its outcome, and stores a read in <see cref="EpisodeStore"/>. An attempt inside a hold
/// of the host sends nothing and is made again at the end of the hold when that is before the preparation start; so is, once a day, an
/// attempt whose own read of robots.txt got the hold. That count is kept in memory: a restart before the preparation start begins it
/// again, and the feed still gets at most one request a day. An exception of a podcast attempt is logged and the loop waits for the day's
/// preparation start before the next day. A feed that fails or gives no answer holds only its own loop. A stopped source ends its loop;
/// cancellation of the host ends every loop.
/// </summary>
/// <param name="feeds">The feed list.</param>
/// <param name="programme">The programme settings: the preparation lead.</param>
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
        FetchEtiquette etiquette = providers.For(feed.Url.Host);
        DateOnly day = clock.LocalDay(time.GetUtcNow());
        TimeSpan preparationLead = programme.Value.PreparationLead;
        while (true)
        {
            DateTimeOffset preparationStart = clock.Day(day).OnAirStartAt - preparationLead;

            // A day whose preparation start has passed gets no attempt: its write would move the next fetch past the next day's window.
            if (time.GetUtcNow() >= preparationStart)
            {
                day = day.AddDays(1);
                continue;
            }

            FeedFetch? fetch = null;
            try
            {
                // The next programme day by the programme clock, so a daylight-saving change moves its preparation start.
                DateTimeOffset nextPreparationStart = clock.Day(day.AddDays(1)).OnAirStartAt - preparationLead;
                FetchState? state = await states.ReadAsync(feed.Url.Host, stoppingToken).ConfigureAwait(false);
                FeedFetchState? schedule = state?.Feed(feed.Url.AbsoluteUri);
                DateTimeOffset fetchAt = schedule is not null && FetchEtiquette.IsInWindow(feed, nextPreparationStart, schedule.NextFetchAt) ? preparationStart
                    : schedule is not null && IsStoredTimeOfTheDay(feed, preparationStart, schedule) ? schedule.NextFetchAt
                    : etiquette.FetchAt(feed, preparationStart);
                bool isAfterRobotsHold = false;
                while (fetchAt < preparationStart)
                {
                    await this.WaitUntilAsync(fetchAt, stoppingToken).ConfigureAwait(false);
                    fetch = await etiquette.FetchPodcastFeedAsync(feed, day, preparationStart, nextPreparationStart, stoppingToken).ConfigureAwait(false);
                    if (fetch.Kind == FeedFetchKind.Stopped)
                    {
                        return;
                    }

                    if (fetch.Document is { } document)
                    {
                        await episodes.MergeAsync(feed, document, time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                    }

                    // Only a hold from robots.txt that ends in time gives a refused feed a next fetch on the same day.
                    bool isRobotsHold = fetch.Kind == FeedFetchKind.Disallowed && fetch.NextFetchAt < preparationStart;
                    if (isRobotsHold && isAfterRobotsHold)
                    {
                        logger.LogWarning("robots.txt holds {FeedId} a second time: no further attempt on this programme day.", feed.Id);
                        break;
                    }

                    isAfterRobotsHold |= isRobotsHold;
                    fetchAt = isRobotsHold || fetch.Kind == FeedFetchKind.NotDue ? fetch.NextFetchAt : preparationStart;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                this.ReportNotStored(fetch);
                logger.LogError("Podcast feed attempt failed ({Failure}) for {FeedId}; next attempt on the next programme day.", ex.GetType().Name, feed.Id);
                await this.WaitUntilAsync(preparationStart, stoppingToken).ConfigureAwait(false);
            }

            day = day.AddDays(1);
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
            newsroom.Fail(PersonaId.FeedIntake);
        }
    }

    /// <summary>Whether the stored next fetch is the day's fetch time.</summary>
    private static bool IsStoredTimeOfTheDay(FeedDefinition feed, DateTimeOffset preparationStart, FeedFetchState schedule) =>
        schedule.LastProgrammeDay is null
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
