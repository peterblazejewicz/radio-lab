// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Source;

/// <summary>
/// Tests for the fetches of a podcast feed in the source service: the fetch time before the preparation start, its jitter, a fetch that
/// cannot end before the preparation start, one fetch a day for a lasting show and one before each block with news for a dated one. The
/// preparation start of a day is that of its first block, which starts with the on-air hours: here 07:00 in UTC, with a preparation lead of
/// 15 min, a fetch lead of 30 min and a request timeout of 30 s. The podcast feed is a lasting show unless a test has a day with news. The
/// news feeds of the test feed list are stopped, and playout does not run, so the podcast loop is the only one that waits.
/// </summary>
public sealed class PodcastFetchScheduleTests
{
    private const string FeedHost = "feed.example";
    private const string NewsHost = "news.example";
    private const string PodcastHost = "podcast.example";
    private const string PodcastUrl = "https://podcast.example/podcast.xml";
    private const string PodcastFeedId = "radio-podcast-en";
    private const string LastingId = "lasting";
    private const string Robots = "/robots.txt";

    /// <summary>UTC midnight of the first programme day.</summary>
    private static readonly DateTimeOffset s_day = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly s_today = new(2026, 12, 15);
    private static readonly DateOnly s_yesterday = new(2026, 12, 14);
    private static readonly TimeSpan s_onAirStart = TimeSpan.FromHours(7);
    private static readonly TimeSpan s_preparationLead = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_fetchLead = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_oneDay = TimeSpan.FromHours(24);

    /// <summary>The clock-sync wait of the test configuration: the start-up checks bound their probe with a timer of this due time.</summary>
    private static readonly TimeSpan s_syncWait = TimeSpan.FromMinutes(5);

    /// <summary>The first day's preparation start: 06:45.</summary>
    private static readonly DateTimeOffset s_prepStart = s_day + s_onAirStart - s_preparationLead;

    /// <summary>The first day's fetch time with the draw 0 (u = −1): 06:12.</summary>
    private static readonly DateTimeOffset s_earliestFetch = s_prepStart - s_fetchLead - (s_fetchLead / 10);

    private static readonly DateTimeOffset s_start = s_day + TimeSpan.FromHours(6);
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");

    /// <summary>With the draw 0.5 (u = 0) and no fetch state, the fetch runs at the preparation start minus the fetch lead: 06:15.</summary>
    [Fact]
    public async Task Loop_NoJitter_FetchesAtThePreparationStartMinusTheFetchLeadAsync()
    {
        // Arrange
        DateTimeOffset fetchAt = s_prepStart - s_fetchLead;
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5));
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);
        int before = FeedRequests(server);

        // Act
        time.Advance(firstWait);
        TimeSpan nextWait = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(fetchAt - s_start, firstWait);
        Assert.Equal(0, before);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(fetchAt, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
        Assert.Equal(s_oneDay, nextWait);
    }

    /// <summary>
    /// With the draw at its two ends, 0 (u = −1) and its upper limit 1 (u = 1), the fetch runs a tenth of the fetch lead before or after
    /// the preparation start minus the fetch lead: 06:12 or 06:18.
    /// </summary>
    /// <param name="sample">The random draw.</param>
    /// <param name="sign">The sign of the jitter.</param>
    [Theory]
    [InlineData(0.0, -1)]
    [InlineData(1.0, 1)]
    public async Task Loop_DrawAtItsEnds_FetchesATenthOfTheLeadAroundTheFetchTimeAsync(double sample, int sign)
    {
        // Arrange
        DateTimeOffset fetchAt = s_prepStart - s_fetchLead + (sign * (s_fetchLead / 10));
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(sample));
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);

        // Act
        time.Advance(firstWait);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(fetchAt - s_start, firstWait);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(fetchAt, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
    }

    /// <summary>
    /// A fetch held past the preparation start by a <c>Retry-After</c> hold (the hold ends at 06:50), and a send whose earliest time plus
    /// the request timeout is not before the preparation start (the <c>Crawl-delay</c> spacing ends at 06:44:30), send 0 requests that
    /// day; the next fetch is the next day's fetch time. The held attempt is not due and writes nothing, so the stored next fetch stays
    /// the day's; the late send stores the next day's fetch time.
    /// </summary>
    /// <param name="heldByRetryAfter">True for the <c>Retry-After</c> hold, false for the spacing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Loop_SendCannotEndBeforeThePreparationStart_SendsNoRequestThatDayAsync(bool heldByRetryAfter)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedAsync(
            stateRoot,
            PodcastHost,
            stopReason: null,
            nextFetchAt: s_earliestFetch,
            nextRequestAt: heldByRetryAfter ? null : s_prepStart - s_requestTimeout,
            backoffUntil: heldByRetryAfter ? s_prepStart + TimeSpan.FromMinutes(5) : null);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);

        // Act
        time.Advance(firstWait);
        TimeSpan nextWait = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_earliestFetch - s_start, firstWait);
        Assert.DoesNotContain(server.Requests, r => r.Host == PodcastHost);
        Assert.Equal(s_oneDay, nextWait);
        Assert.Equal(heldByRetryAfter ? s_earliestFetch : s_earliestFetch + s_oneDay, (await StateAsync(stateRoot, PodcastHost)).Feed(PodcastUrl)!.NextFetchAt);
    }

    /// <summary>
    /// One fetch per programme day at the fetch time that the provider stored after the day before, also when the draws differ: the
    /// first day's draw 0 gives 06:12; the provider's draw 0.75 for the second day gives 06:16:30 (u = 0.5), waited in a 24 h step to
    /// 06:12, when no request is sent, and a 4.5 min step; its draw 0.25 gives 06:13:30 (u = −0.5) on the third day.
    /// </summary>
    [Fact]
    public async Task Loop_TwoProgrammeDays_FetchesOnceADayAtTheStoredFetchTimeAsync()
    {
        // Arrange
        DateTimeOffset secondFetch = s_prepStart + s_oneDay - s_fetchLead + (s_fetchLead / 20);
        DateTimeOffset thirdFetch = s_prepStart + s_oneDay + s_oneDay - s_fetchLead - (s_fetchLead / 20);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new ScriptedRandom(0.0, 0.75, 0.25));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));
        TimeSpan step = await NextWaitAsync(service, time);
        int afterFirstDay = FeedRequests(server);
        time.Advance(step);
        TimeSpan rest = await NextWaitAsync(service, time);
        int afterStep = FeedRequests(server);

        // Act
        time.Advance(rest);
        TimeSpan thirdWait = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(1, afterFirstDay);
        Assert.Equal(s_oneDay, step);
        Assert.Equal(1, afterStep);
        Assert.Equal(secondFetch - s_earliestFetch - s_oneDay, rest);
        Assert.Equal(2, FeedRequests(server));
        Assert.Equal(thirdFetch - secondFetch, thirdWait);
    }

    /// <summary>
    /// A new source service over the same state root, started at 06:20 after the day's fetch at 06:12, reads the stored next fetch as not
    /// due that day: no request until the next day's fetch time.
    /// </summary>
    [Fact]
    public async Task Loop_RestartAfterTheDaysFetch_FetchesOnlyTheNextDayAsync()
    {
        // Arrange
        TimeSpan restartAfter = TimeSpan.FromMinutes(8);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0), hosted: false);
        using FeedSourceService first = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);
        await first.StartAsync(TestContext.Current.CancellationToken);
        time.Advance(await NextWaitAsync(first, time));
        await NextWaitAsync(first, time);
        await first.StopAsync(TestContext.Current.CancellationToken);
        time.Advance(restartAfter);
        using FeedSourceService second = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);

        // Act
        await second.StartAsync(TestContext.Current.CancellationToken);
        TimeSpan restartWait = await NextWaitAsync(second, time);
        int beforeNextDay = FeedRequests(server);
        time.Advance(restartWait);
        await NextWaitAsync(second, time);
        await second.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_oneDay - restartAfter, restartWait);
        Assert.Equal(1, beforeNextDay);
        Assert.Equal(2, FeedRequests(server));
    }

    /// <summary>A start at 06:30, inside [fetch time, preparation start) with no attempt that day, fetches at once.</summary>
    [Fact]
    public async Task Loop_StartInsideTheFetchWindow_FetchesAtOnceAsync()
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromMinutes((6 * 60) + 30);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt: s_earliestFetch);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        TimeSpan nextWait = await NextWaitAsync(Service(host), time);

        // Assert
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(start, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
        Assert.Equal(s_earliestFetch + s_oneDay - start, nextWait);
    }

    /// <summary>A start at 06:50, after the preparation start, fetches nothing that day and waits for the next day's fetch time.</summary>
    [Fact]
    public async Task Loop_StartAfterThePreparationStart_FetchesNothingThatDayAsync()
    {
        // Arrange
        DateTimeOffset start = s_prepStart + TimeSpan.FromMinutes(5);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt: s_earliestFetch);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        TimeSpan nextWait = await NextWaitAsync(Service(host), time);

        // Assert
        Assert.DoesNotContain(server.Requests, r => r.Host == PodcastHost);
        Assert.Equal(s_earliestFetch + s_oneDay - start, nextWait);
    }

    /// <summary>
    /// Near midnight, with the on-air start at 00:10 and so the preparation start at 23:55 of the day before, a cold start at 23:40 makes no
    /// attempt for its own local day, whose preparation start has passed, and fetches at once for the next day, whose fetch window it is
    /// in; the next fetch is the following day's 23:25 (0.5 gives the preparation start minus the fetch lead).
    /// </summary>
    [Fact]
    public async Task Loop_ColdStartInTheNextDaysWindowNearMidnight_FetchesAtOnceAsync()
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromMinutes((23 * 60) + 40);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5), change: values => values[ProgrammeSettings.OnAirStartKey] = "00:10");
        TimeSpan nextWait = await NextWaitAsync(Service(host), time);

        // Assert
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(start, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
        Assert.Equal(s_oneDay - TimeSpan.FromMinutes(15), nextWait);
    }

    /// <summary>
    /// A stored next fetch older than the day's fetch window (written two days ago, before a downtime) is not the day's fetch time: a
    /// start at 05:00 draws one (0.5 gives 06:15) and fetches then, not at once.
    /// </summary>
    [Fact]
    public async Task Loop_StoredFetchTimeBeforeTheWindow_FetchesAtTheDrawnTimeAsync()
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromHours(5);
        DateTimeOffset fetchAt = s_prepStart - s_fetchLead;
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt: s_earliestFetch - s_oneDay - s_oneDay);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5));
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);
        int before = FeedRequests(server);

        // Act
        time.Advance(firstWait);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(fetchAt - start, firstWait);
        Assert.Equal(0, before);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(fetchAt, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
    }

    /// <summary>
    /// After an attempt that throws (an unreadable fetch state) the loop waits for the day's preparation start; when the next day
    /// starts the state holds the day's old fetch time (06:12), as an attempt that failed before its write leaves it, and the next
    /// day's fetch runs at its drawn time (0.5 gives 06:15), not at once about 24 h early.
    /// </summary>
    [Fact]
    public async Task Loop_AttemptThrows_FetchesTheNextDayInsideItsWindowAsync()
    {
        // Arrange
        DateTimeOffset nextDayFetch = s_prepStart + s_oneDay - s_fetchLead;
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        string statePath = new StateRootPaths(stateRoot).HostState(PodcastHost);
        await File.WriteAllTextAsync(statePath, "{ not json", TestContext.Current.CancellationToken);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5));
        FeedSourceService service = Service(host);
        TimeSpan toPreparation = await NextWaitAsync(service, time);
        File.Delete(statePath);
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt: s_earliestFetch);

        // Act
        time.Advance(toPreparation);
        TimeSpan nextDayWait = await NextWaitAsync(service, time);
        int beforeNextDay = FeedRequests(server);
        time.Advance(nextDayWait);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_prepStart - s_start, toPreparation);
        Assert.Equal(nextDayFetch - s_prepStart, nextDayWait);
        Assert.Equal(0, beforeNextDay);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(nextDayFetch, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
    }

    /// <summary>
    /// A <c>ttl</c> floor above one day (1500 min) stores the next fetch at the second day's 07:12, after its preparation start: the
    /// second day is skipped, and the third day's fetch runs inside its window (0 gives 06:12), not at the stored 07:12 of the day
    /// before.
    /// </summary>
    [Fact]
    public async Task Loop_FloorPastTheNextPreparationStart_SkipsThatDayAndFetchesInsideTheNextWindowAsync()
    {
        // Arrange
        DateTimeOffset thirdDayFetch = s_earliestFetch + s_oneDay + s_oneDay;
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Text(FeedBodies.Rss(1500)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));
        TimeSpan firstStep = await NextWaitAsync(service, time);
        DateTimeOffset stored = (await StateAsync(stateRoot, PodcastHost)).Feed(PodcastUrl)!.NextFetchAt;
        time.Advance(firstStep);
        TimeSpan secondStep = await NextWaitAsync(service, time);
        int beforeThirdDay = FeedRequests(server);

        // Act
        time.Advance(secondStep);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_earliestFetch + TimeSpan.FromMinutes(1500), stored);
        Assert.Equal(s_oneDay, firstStep);
        Assert.Equal(thirdDayFetch - s_earliestFetch - s_oneDay, secondStep);
        Assert.Equal(1, beforeThirdDay);
        Assert.Equal(2, FeedRequests(server));
    }

    /// <summary>
    /// Across the spring-forward day of the programme zone (America/New_York, 2027-03-14) the next fetch after the day's fetch is 23 h
    /// later: the on-air start, 07:00, moves from 12:00 to 11:00 UTC, so with the draw 0.5 the fetch moves from 11:15 to 10:15 UTC.
    /// </summary>
    [Fact]
    public async Task Loop_AcrossSpringForward_NextFetchIs23HoursLaterAsync()
    {
        // Arrange
        DateTimeOffset start = new(2027, 3, 13, 6, 0, 0, TimeSpan.Zero);
        DateTimeOffset fetchAt = new(2027, 3, 13, 11, 15, 0, TimeSpan.Zero);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5), change: values => values[ProgrammeSettings.TimeZoneKey] = "America/New_York");
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);

        // Act
        time.Advance(firstWait);
        TimeSpan nextWait = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(fetchAt - start, firstWait);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(fetchAt + TimeSpan.FromHours(23), (await StateAsync(stateRoot, PodcastHost)).Feed(PodcastUrl)!.NextFetchAt);
        Assert.Equal(TimeSpan.FromHours(23), nextWait);
    }

    /// <summary>
    /// An attempt that throws (a fetch state that does not parse) is logged, sends no request and waits for the day's preparation start
    /// before the next day.
    /// </summary>
    [Fact]
    public async Task Loop_UnreadableFetchState_LogsAndWaitsForThePreparationStartAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await File.WriteAllTextAsync(new StateRootPaths(stateRoot).HostState(PodcastHost), "{ not json", TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        TimeSpan wait = await NextWaitAsync(Service(host), time);

        // Assert
        Assert.Equal(s_prepStart - s_start, wait);
        Assert.Contains(host.Logs.Messages, m => m.StartsWith("Podcast feed attempt failed (JsonException)", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Requests, r => r.Host == PodcastHost);
    }

    /// <summary>
    /// A 403 on the podcast feed stops the source and ends the podcast loop: the service ends, as its stopped news loops do, with no
    /// wait for a next day.
    /// </summary>
    [Fact]
    public async Task Loop_FeedStopped_EndsTheLoopAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Status(403));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));

        // Act
        Task<TimeSpan> nextWait = NextWaitAsync(service, time);
        await Task.WhenAny(service.ExecuteTask!, nextWait);

        // Assert
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully, "The podcast loop went on after the stop.");
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal("http_403", (await StateAsync(stateRoot, PodcastHost)).StopReason);
    }

    /// <summary>
    /// Two shows and a timetable of two blocks: each feed is fetched once, 30 min before the preparation start of the first block, and
    /// again only on the next day; the second block brings no fetch.
    /// </summary>
    [Fact]
    public async Task Loop_TwoShowsInTwoBlocks_FetchesEachFeedOnceBeforeTheFirstPreparationAsync()
    {
        // Arrange
        const string SecondHost = "second.example";
        FeedDefinition second = DirectorTestHost.Show("second") with { Kind = ShowKind.Lasting, MaxItemAge = null, Url = new Uri("https://" + SecondHost + FakeFeedServer.PodcastPath) };
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5), change: values =>
        {
            DirectorTestHost.AddShow(values, 3, second);
            PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00");
        });
        FeedSourceService service = Service(host);
        TimeSpan[] firstWaits = [await NextWaitAsync(service, time), await NextWaitAsync(service, time)];

        // Act
        time.Advance(firstWaits[0]);
        TimeSpan[] nextWaits = [await NextWaitAsync(service, time), await NextWaitAsync(service, time)];

        // Assert
        TimeSpan untilTheFetch = s_prepStart - s_fetchLead - s_start;
        Assert.Equal([untilTheFetch, untilTheFetch], firstWaits);
        Assert.Equal([s_oneDay, s_oneDay], nextWaits);
        Assert.Equal(
            [PodcastHost, SecondHost],
            server.Requests.Where(r => r.Path == FakeFeedServer.PodcastPath).Select(r => r.Host).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An on-air start that moved since the last fetch, on the day before, changes the fetch time and loses no day: the stored next
    /// fetch, 06:12, is outside the window of the new start, 05:00 or 09:00, so the day's fetch runs at a time drawn in it.
    /// </summary>
    /// <param name="onAirStart">The new start of the on-air hours.</param>
    /// <param name="fetchMinutes">The fetch time in minutes after midnight.</param>
    /// <param name="blockId">The id of the first block of the day.</param>
    [Theory]
    [InlineData("05:00", 252, "2026-12-15T0500")]
    [InlineData("09:00", 492, "2026-12-15T0900")]
    public async Task Loop_OnAirStartMovedSinceTheLastFetch_FetchesInTheNewWindowAsync(string onAirStart, int fetchMinutes, string blockId)
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromHours(3);
        DateTimeOffset fetchAt = s_day + TimeSpan.FromMinutes(fetchMinutes);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0), change: values => values[ProgrammeSettings.OnAirStartKey] = onAirStart);
        FeedSourceService service = Service(host);
        TimeSpan firstWait = await NextWaitAsync(service, time);

        // Act
        time.Advance(firstWait);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(fetchAt - start, firstWait);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(fetchAt, (await EpisodesAsync(stateRoot)).Single().FetchedAt);
        Assert.Equal(blockId, (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor);
    }

    /// <summary>
    /// A day with a request for the feed gets no second one, although the on-air start moved to 12:00 and its window has not come: a
    /// start at 08:00 waits for the new window, sends nothing at 11:12, and fetches in the window of the next day. That holds after a full
    /// attempt, which stored a next fetch on the next day, and after one whose process ended with the request open, which left the day's own.
    /// </summary>
    /// <param name="nextFetchStored">Whether the attempt stored its next fetch.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Loop_OnAirStartMovedAfterTheDaysRequest_SendsNoSecondRequestAsync(bool nextFetchStored)
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromHours(8);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_today, nextFetchAt: nextFetchStored ? s_earliestFetch + s_oneDay : s_earliestFetch);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0), change: values => values[ProgrammeSettings.OnAirStartKey] = "12:00");
        FeedSourceService service = Service(host);
        TimeSpan step = await NextWaitAsync(service, time);
        time.Advance(step);
        TimeSpan rest = await NextWaitAsync(service, time);
        int before = FeedRequests(server);

        // Act
        time.Advance(rest);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(192), step);
        Assert.Equal(s_oneDay, rest);
        Assert.Equal(0, before);
        Assert.Equal(1, FeedRequests(server));
    }

    /// <summary>
    /// A hold of the host from an earlier day that is open at the day's fetch time, 06:12, and ends at 06:30, before the preparation start,
    /// delays the fetch to its end: one request that day.
    /// </summary>
    [Fact]
    public async Task Loop_HoldOfAnEarlierDayEndsBeforeThePreparationStart_FetchesOnceAtItsEndAsync()
    {
        // Arrange
        DateTimeOffset holdEnd = s_day + TimeSpan.FromMinutes((6 * 60) + 30);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch, backoffUntil: holdEnd);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        TimeSpan toFetch = await NextWaitAsync(service, time);
        time.Advance(toFetch);
        TimeSpan toHoldEnd = await NextWaitAsync(service, time);
        int held = FeedRequests(server);

        // Act
        time.Advance(toHoldEnd);
        TimeSpan toNextDay = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_earliestFetch - s_start, toFetch);
        Assert.Equal(holdEnd - s_earliestFetch, toHoldEnd);
        Assert.Equal(0, held);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(s_earliestFetch + s_oneDay - holdEnd, toNextDay);
    }

    /// <summary>
    /// A hold of the host from an earlier day that ends at 06:50, after the preparation start, loses the day: no request, and the next
    /// fetch is the next day's. One log line names the feed and the end of the hold.
    /// </summary>
    [Fact]
    public async Task Loop_HoldOfAnEarlierDayEndsAfterThePreparationStart_LosesTheDayAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch, backoffUntil: s_prepStart + TimeSpan.FromMinutes(5));
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));

        // Act
        TimeSpan toNextDay = await NextWaitAsync(service, time);
        int lostDay = server.Requests.Count(r => r.Host == PodcastHost);
        time.Advance(toNextDay);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_oneDay, toNextDay);
        Assert.Equal(0, lostDay);
        Assert.Equal(1, FeedRequests(server));
        string line = Assert.Single(host.Logs.Messages, m => m.Contains("is held until", StringComparison.Ordinal));
        Assert.Contains(PodcastFeedId, line, StringComparison.Ordinal);
        Assert.Contains("06:50:00", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A hold that the feed's own read of robots.txt gets at 06:12 and that ends at 06:30, before the preparation start, delays the fetch to
    /// its end: one feed request that day.
    /// </summary>
    [Fact]
    public async Task Loop_RobotsHoldEndsBeforeThePreparationStart_FetchesOnceAtItsEndAsync()
    {
        // Arrange
        TimeSpan hold = TimeSpan.FromMinutes(18);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "1080" }, FeedAnswer.Text(FakeFeedServer.AllowAll));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));

        // Act
        TimeSpan toHoldEnd = await NextWaitAsync(service, time);
        int early = FeedRequests(server);
        time.Advance(toHoldEnd);
        TimeSpan toNextDay = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(hold, toHoldEnd);
        Assert.Equal(0, early);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal(s_oneDay - hold, toNextDay);
    }

    /// <summary>
    /// When robots.txt gives a second hold at the end of the first one, the day is lost, although this hold too ends before the preparation
    /// start: robots.txt is read twice, no feed request is sent, and one log line says so.
    /// </summary>
    [Fact]
    public async Task Loop_RobotsHoldsAgainAtTheEndOfItsHold_LosesTheDayAsync()
    {
        // Arrange
        TimeSpan hold = TimeSpan.FromMinutes(18);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "1080" }, FeedAnswer.Status(429) with { RetryAfter = "60" }, FeedAnswer.Text(FakeFeedServer.AllowAll));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));
        time.Advance(await NextWaitAsync(service, time));

        // Act
        TimeSpan toNextDay = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_oneDay - hold, toNextDay);
        Assert.Equal([Robots, Robots], server.Requests.Where(r => r.Host == PodcastHost).Select(r => r.Path));
        Assert.Single(host.Logs.Messages, "robots.txt holds radio-podcast-en a second time: no further attempt before this preparation.");
    }

    /// <summary>
    /// A 429 of robots.txt whose hold ends at 06:45, at the preparation start, or that holds nothing (<c>Retry-After: 0</c>), loses the day
    /// after one read of robots.txt; the next day's fetch time is stored, and that day has its own fetch.
    /// </summary>
    /// <param name="retryAfter">The <c>Retry-After</c> of the answer, in seconds.</param>
    [Theory]
    [InlineData("1980")]
    [InlineData("0")]
    public async Task Loop_RobotsAnswerWithNoHoldThatEndsInTime_LosesTheDayAsync(string retryAfter)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = retryAfter }, FeedAnswer.Text(FakeFeedServer.AllowAll));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        FeedSourceService service = Service(host);
        time.Advance(await NextWaitAsync(service, time));

        // Act
        TimeSpan toNextDay = await NextWaitAsync(service, time);
        string[] lostDay = [.. server.Requests.Where(r => r.Host == PodcastHost).Select(r => r.Path)];
        DateTimeOffset stored = (await StateAsync(stateRoot, PodcastHost)).Feed(PodcastUrl)!.NextFetchAt;
        time.Advance(toNextDay);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(s_oneDay, toNextDay);
        Assert.Equal([Robots], lostDay);
        Assert.Equal(s_earliestFetch + s_oneDay, stored);
        Assert.Equal(1, FeedRequests(server));
    }

    /// <summary>
    /// A fetch that failed, with an answer that holds only the feed (404) or the host (500), is not made again that day, also not after a
    /// restart; the next day has its own fetch.
    /// </summary>
    /// <param name="status">The answer of the feed.</param>
    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    public async Task Loop_FetchFailed_IsNotRepeatedThatDayAsync(int status)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Status(status), FeedAnswer.Text(FeedBodies.Rss(null)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0), hosted: false);
        using FeedSourceService first = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);
        await first.StartAsync(TestContext.Current.CancellationToken);
        time.Advance(await NextWaitAsync(first, time));
        TimeSpan toNextDay = await NextWaitAsync(first, time);
        await first.StopAsync(TestContext.Current.CancellationToken);
        using FeedSourceService second = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);

        // Act
        await second.StartAsync(TestContext.Current.CancellationToken);
        TimeSpan toNextDayAfterRestart = await NextWaitAsync(second, time);
        int firstDay = FeedRequests(server);
        time.Advance(toNextDayAfterRestart);
        await NextWaitAsync(second, time);
        await second.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((s_oneDay, s_oneDay), (toNextDay, toNextDayAfterRestart));
        Assert.Equal(1, firstDay);
        Assert.Equal(2, FeedRequests(server));
    }

    /// <summary>
    /// An attempt that was too late sent no request and stored the next day's fetch time; a restart at 06:20, inside the day's window, does
    /// not try the day again.
    /// </summary>
    [Fact]
    public async Task Loop_RestartAfterALateAttempt_WaitsForTheNextDayAsync()
    {
        // Arrange
        DateTimeOffset start = s_day + TimeSpan.FromMinutes((6 * 60) + 20);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch + s_oneDay);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0));
        TimeSpan wait = await NextWaitAsync(Service(host), time);

        // Assert
        Assert.Equal(s_earliestFetch + s_oneDay - start, wait);
        Assert.DoesNotContain(server.Requests, r => r.Host == PodcastHost);
    }

    /// <summary>
    /// A dated show on a day with news in the blocks of 07:00, 11:00, 14:00 and 15:00: one fetch 30 min before the preparation of each, none
    /// for the two blocks without news, and then the first one of the next day. The state names the block of the last fetch.
    /// </summary>
    [Fact]
    [Skill("read_feeds", typeof(FetchEtiquette))]
    public async Task Loop_FourNewsBlocks_FetchesTheDatedShowOnceBeforeEachPreparationAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];
        List<(int Requests, string? Block)> fetches = [];

        // Act
        for (int block = 0; block < 4; block++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
            fetches.Add((FeedRequests(server), (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor));
        }

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(15), TimeSpan.FromHours(4), TimeSpan.FromHours(3), TimeSpan.FromHours(1), TimeSpan.FromHours(16)], waits);
        Assert.Equal([(1, "2026-12-15T0700"), (2, "2026-12-15T1100"), (3, "2026-12-15T1400"), (4, "2026-12-15T1500")], fetches);
    }

    /// <summary>
    /// A fetch that failed for the feed alone (404) is not made again before the next block with news, also not after a restart; that block has
    /// its own fetch.
    /// </summary>
    [Fact]
    public async Task Loop_FetchForANewsBlockFailed_IsNotRepeatedBeforeTheNextOneAsync()
    {
        // Arrange
        TimeSpan restartAfter = TimeSpan.FromMinutes(8);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Status(404), FeedAnswer.Text(FeedBodies.Rss(null)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot, hosted: false);
        using FeedSourceService first = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);
        await first.StartAsync(TestContext.Current.CancellationToken);
        time.Advance(await NextWaitAsync(first, time));
        TimeSpan toNextBlock = await NextWaitAsync(first, time);
        await first.StopAsync(TestContext.Current.CancellationToken);
        time.Advance(restartAfter);
        using FeedSourceService second = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);

        // Act
        await second.StartAsync(TestContext.Current.CancellationToken);
        TimeSpan toNextBlockAfterRestart = await NextWaitAsync(second, time);
        int failed = FeedRequests(server);
        time.Advance(toNextBlockAfterRestart);
        await NextWaitAsync(second, time);
        await second.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        TimeSpan betweenFetches = TimeSpan.FromHours(4);
        Assert.Equal((betweenFetches, betweenFetches - restartAfter), (toNextBlock, toNextBlockAfterRestart));
        Assert.Equal(1, failed);
        Assert.Equal(2, FeedRequests(server));
    }

    /// <summary>
    /// A fetch that failed for the whole host (500) holds it for a day: the later blocks with news of the day get no request, and the first
    /// one of the next day gets its fetch at the end of the hold.
    /// </summary>
    [Fact]
    public async Task Loop_FetchForANewsBlockHoldsTheHost_SendsNothingBeforeTheHoldEndsAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Status(500), FeedAnswer.Text(FeedBodies.Rss(null)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];
        List<int> requests = [];

        // Act
        for (int step = 0; step < 4; step++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
            requests.Add(server.Requests.Count(r => r.Host == PodcastHost && r.Path == FakeFeedServer.PodcastPath));
        }

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(15), TimeSpan.FromHours(4), TimeSpan.FromHours(3), TimeSpan.FromHours(17), TimeSpan.FromHours(4)], waits);
        Assert.Equal([1, 1, 1, 2], requests);
    }

    /// <summary>
    /// A hold of the host that ends at 10:30 leaves out the fetch for the block of 07:00 and delays the one for the block of 11:00 to its end:
    /// one request then, and the next one for the block of 14:00.
    /// </summary>
    [Fact]
    public async Task Loop_HostHeldOverTheFirstNewsBlock_FetchesOnceAtItsEndForTheSecondOneAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch, backoffUntil: s_day + TimeSpan.FromMinutes((10 * 60) + 30));
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];
        List<int> requests = [];

        // Act
        for (int step = 0; step < 4; step++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
            requests.Add(server.Requests.Count(r => r.Host == PodcastHost));
        }

        // Assert: robots.txt and the feed at the end of the hold, then the feed alone.
        Assert.Equal([TimeSpan.FromMinutes(12), TimeSpan.FromMinutes((4 * 60) + 3), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes((2 * 60) + 45), TimeSpan.FromHours(1)], waits);
        Assert.Equal([0, 0, 2, 3], requests);
    }

    /// <summary>
    /// Each block with news has its own second attempt after a hold from robots.txt: two holds lose the block of 07:00, and the hold at the
    /// fetch for the block of 11:00 only delays that fetch.
    /// </summary>
    [Fact]
    public async Task Loop_RobotsHoldsInTwoNewsBlocks_TriesAgainOnceInEachAsync()
    {
        // Arrange
        FeedAnswer hold = FeedAnswer.Status(429) with { RetryAfter = "60" };
        TimeSpan oneMinute = TimeSpan.FromMinutes(1);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, hold, hold, hold, FeedAnswer.Text(FakeFeedServer.AllowAll));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];

        // Act
        for (int step = 0; step < 4; step++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
        }

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(15), oneMinute, TimeSpan.FromHours(4) - oneMinute, oneMinute, TimeSpan.FromHours(3) - oneMinute], waits);
        Assert.Equal([Robots, Robots, Robots, Robots, FakeFeedServer.PodcastPath], server.Requests.Where(r => r.Host == PodcastHost).Select(r => r.Path));
        Assert.Single(host.Logs.Messages, "robots.txt holds radio-podcast-en a second time: no further attempt before this preparation.");
    }

    /// <summary>
    /// A block with a request for the feed gets no second one: a start at 10:00, after a request for the block of 11:00, sends nothing before
    /// the fetch for the block of 14:00. That holds after a full attempt, which stored the next fetch, and after one whose process ended with
    /// the request open, which left the time of its own block.
    /// </summary>
    /// <param name="nextFetchStored">Whether the attempt stored its next fetch.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Loop_RestartAfterTheRequestForANewsBlock_SendsNoSecondOneAsync(bool nextFetchStored)
    {
        // Arrange
        DateTimeOffset fetchAt = s_day + TimeSpan.FromMinutes((10 * 60) + 15);
        DateTimeOffset nextFetchAt = s_day + TimeSpan.FromMinutes((13 * 60) + 15);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(10));
        string stateRoot = await StoppedNewsRootAsync();
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, fetchAt);
        FeedFetchState requested = new(nextFetchStored ? nextFetchAt : fetchAt, 0, LastFetchFor: "2026-12-15T1100", LastRequestAt: time.GetUtcNow(), LastOutcome: "200");
        await new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync((await StateAsync(stateRoot, PodcastHost)).WithFeed(PodcastUrl, requested), TestContext.Current.CancellationToken);
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);

        // Act
        List<int> requests = [];
        while (time.GetUtcNow() < nextFetchAt)
        {
            requests.Add(FeedRequests(server));
            time.Advance(await NextWaitAsync(service, time));
        }

        await NextWaitAsync(service, time);

        // Assert
        Assert.All(requests, count => Assert.Equal(0, count));
        Assert.Equal(nextFetchAt, time.GetUtcNow());
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal("2026-12-15T1400", (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor);
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("is held until", StringComparison.Ordinal));
    }

    /// <summary>
    /// A state of the tenth build, whose last request was in the morning for the whole day, holds back no fetch of the later blocks: a start
    /// at 10:00 fetches at 10:15 for the block of 11:00.
    /// </summary>
    [Fact]
    public async Task Loop_StateOfTheTenthBuild_FetchesBeforeTheNextNewsBlockAsync()
    {
        // Arrange
        const string TenthBuildFile = """{"host":"podcast.example","stop_reason":null,"next_fetch_at":"2026-12-16T06:15:00+00:00","current_interval":86400,"feed_floor":0,"request_day":"2026-12-15","request_count":2,"robots":null,"validators":{},"feeds":{"https://podcast.example/podcast.xml":{"next_fetch_at":"2026-12-16T06:15:00+00:00","feed_floor":0,"last_programme_day":"2026-12-15","last_request_at":"2026-12-15T06:15:00+00:00","last_outcome":"200"}}}""";
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(10));
        string stateRoot = await StoppedNewsRootAsync();
        await File.WriteAllTextAsync(new StateRootPaths(stateRoot).HostState(PodcastHost), TenthBuildFile, TestContext.Current.CancellationToken);
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        TimeSpan wait = await NextWaitAsync(service, time);

        // Act
        time.Advance(wait);
        await NextWaitAsync(service, time);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(15), wait);
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal("2026-12-15T1100", (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor);
    }

    /// <summary>
    /// A <c>ttl</c> of 300 min lets the feed be fetched again at 11:15 only, after the preparation start of the block of 11:00: that block is
    /// left out, and the fetch for the block of 14:00 comes at its own time.
    /// </summary>
    [Fact]
    public async Task Loop_FloorPastTheNextNewsBlock_LeavesOutThatFetchOnlyAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.PodcastPath, FeedAnswer.Text(FeedBodies.Rss(300)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];
        List<int> requests = [];

        // Act
        for (int step = 0; step < 3; step++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
            requests.Add(FeedRequests(server));
        }

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(15), TimeSpan.FromHours(4), TimeSpan.FromHours(3), TimeSpan.FromHours(1)], waits);
        Assert.Equal([1, 1, 2], requests);
    }

    /// <summary>
    /// Two blocks with news that start 10 min apart have fetch windows that overlap at a fetch lead of 2 h: the time that the fetch for the
    /// block of 07:00 stored for the one of 09:00 is in both, and it is that of the first of the two. The one of 09:10 waits for the least time
    /// between two fetches, 30 min.
    /// </summary>
    [Fact]
    public async Task Loop_FetchWindowsOfTwoNewsBlocksOverlap_FetchesForEachAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(5));
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartOverlappingDayAsync(server, time, stateRoot);
        FeedSourceService service = Service(host);

        // Act: the start is in the window of the block of 07:00, so its fetch comes at once.
        List<TimeSpan> waits = [await NextWaitAsync(service, time)];
        List<(int Requests, string? Block)> fetches = [(FeedRequests(server), (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor)];
        for (int step = 0; step < 3; step++)
        {
            time.Advance(waits[^1]);
            waits.Add(await NextWaitAsync(service, time));
            fetches.Add((FeedRequests(server), (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor));
        }

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(105), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes((21 * 60) + 30)], waits);
        Assert.Equal([(1, "2026-12-15T0700"), (2, "2026-12-15T0900"), (2, "2026-12-15T0900"), (3, "2026-12-15T0910")], fetches);
    }

    /// <summary>
    /// A restart at 07:50, after the fetches for the blocks of 09:00 and 09:10 and before their preparations end, asks for nothing again: the
    /// state names the later one only, and the earlier one has had its fetch too. The next request is that for the first block of the next day.
    /// </summary>
    [Fact]
    public async Task Loop_RestartAfterTheFetchesOfOverlappingWindows_SendsNoFurtherRequestAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(5));
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartOverlappingDayAsync(server, time, stateRoot, hosted: false);

        // Act
        List<string> requests = await OverlappingDayRequestsAsync(host, server, time, restartAt: s_day.AddMinutes((7 * 60) + 50), end: s_day.AddHours(24 + 5));

        // Assert
        Assert.Equal(["15 05:00 /robots.txt", "15 05:00 /podcast.xml", "15 06:45 /podcast.xml", "15 07:15 /podcast.xml", "16 04:45 /podcast.xml"], requests);
    }

    /// <summary>
    /// A fetch that ends at robots.txt has failed and is not made again before the next block with news, although its fetch time lies before the
    /// preparation of this one: robots.txt that gives a server error or no answer is asked once for each block, and for the block of 09:10 not
    /// before 07:15, the least time after the read for the one of 09:00. That holds for a feed that was fetched the day before, for one that never
    /// was, and after a restart at 06:50. robots.txt that disallows the path is read once. None of them is a hold: the log has one line for each
    /// block.
    /// </summary>
    /// <param name="robots">What robots.txt gives at each read.</param>
    /// <param name="fetchedBefore">Whether the feed was fetched the day before.</param>
    /// <param name="restart">Whether the service starts again at 06:50.</param>
    /// <param name="expected">The times of the reads of robots.txt.</param>
    [Theory]
    [InlineData("server error", true, false, "05:00 06:45 07:15")]
    [InlineData("server error", false, false, "05:00 06:45 07:15")]
    [InlineData("server error", true, true, "05:00 06:45 07:15")]
    [InlineData("server error", false, true, "05:00 06:45 07:15")]
    [InlineData("no answer", true, false, "05:00 06:45 07:15")]
    [InlineData("disallows", true, false, "05:00")]
    public async Task Loop_RobotsAllowsNoRequestInOverlappingWindows_AsksOnceForEachBlockAsync(string robots, bool fetchedBefore, bool restart, string expected)
    {
        // Arrange
        FeedAnswer answer = robots switch
        {
            "server error" => FeedAnswer.Status(503),
            "no answer" => new FeedAnswer(Abort: true),
            _ => FeedAnswer.Text("User-agent: *\nDisallow: /\n"),
        };
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, [.. Enumerable.Repeat(answer, 10)]);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(5));
        string stateRoot = await StoppedNewsRootAsync();
        if (fetchedBefore)
        {
            await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        }

        using DirectorTestHost host = await StartOverlappingDayAsync(server, time, stateRoot, hosted: false);

        // Act
        List<string> requests = await OverlappingDayRequestsAsync(host, server, time, restart ? s_day.AddMinutes((6 * 60) + 50) : null, end: s_day.AddHours(24 + 4));

        // Assert
        Assert.Equal(expected.Split(' ').Select(at => $"15 {at} /robots.txt"), requests);
        string[] lines = [.. host.Logs.Messages.Where(m => m.StartsWith("robots.txt ", StringComparison.Ordinal))];
        Assert.Equal(3, lines.Length);
        Assert.DoesNotContain(lines, m => m.Contains("a second time", StringComparison.Ordinal));
    }

    /// <summary>
    /// When robots.txt allows no request at the end of its hold either, the fetches for the blocks of 07:00 and 09:00 are used up, by another hold
    /// or by a server error; only another hold is logged as a second one. The second hold for the block of 09:00 ends at 06:47, which is in the
    /// window of the one of 09:10, but that one waits for the least time after the last read, until 07:16; so it does after a restart.
    /// </summary>
    /// <param name="holdsAgain">Whether robots.txt holds again; else it gives a server error.</param>
    /// <param name="restart">Whether the service starts again at 06:50.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Loop_RobotsAllowsNoRequestAtTheEndOfItsHold_KeepsTheLeastTimeForTheNextBlockAsync(bool holdsAgain, bool restart)
    {
        // Arrange
        FeedAnswer hold = FeedAnswer.Status(429) with { RetryAfter = "60" };
        FeedAnswer second = holdsAgain ? hold : FeedAnswer.Status(503);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, hold, second, hold, second);
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(5));
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartOverlappingDayAsync(server, time, stateRoot, hosted: false);

        // Act
        List<string> requests = await OverlappingDayRequestsAsync(host, server, time, restart ? s_day.AddMinutes((6 * 60) + 50) : null, end: s_day.AddHours(24 + 4));

        // Assert
        Assert.Equal(
            ["15 05:00 /robots.txt", "15 05:01 /robots.txt", "15 06:45 /robots.txt", "15 06:46 /robots.txt", "15 07:16 /robots.txt", "15 07:16 /podcast.xml"],
            requests);
        Assert.Equal(holdsAgain ? 2 : 0, host.Logs.Messages.Count(m => m == "robots.txt holds radio-podcast-en a second time: no further attempt before this preparation."));
    }

    /// <summary>
    /// A hold from robots.txt of 25 min for the block of 09:00 gives that block its one more attempt at the end, 07:10, which is outside the fetch
    /// windows and before the least time after a failed read has gone by; also after a restart inside the hold. The block of 09:10 waits 30 min
    /// after that fetch.
    /// </summary>
    /// <param name="restart">Whether the service starts again at 06:50.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Loop_RobotsHoldEndsOutsideTheWindows_FetchesAtItsEndAsync(bool restart)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(Robots, FeedAnswer.Status(503), FeedAnswer.Status(429) with { RetryAfter = "1500" });
        using TrackingTimeProvider time = new(s_day + TimeSpan.FromHours(5));
        string stateRoot = await StoppedNewsRootAsync();
        await SeedFeedAsync(stateRoot, s_yesterday, nextFetchAt: s_earliestFetch);
        using DirectorTestHost host = await StartOverlappingDayAsync(server, time, stateRoot, hosted: false);

        // Act
        List<string> requests = await OverlappingDayRequestsAsync(host, server, time, restart ? s_day.AddMinutes((6 * 60) + 50) : null, end: s_day.AddHours(24 + 4));

        // Assert
        Assert.Equal(["15 05:00 /robots.txt", "15 06:45 /robots.txt", "15 07:10 /robots.txt", "15 07:10 /podcast.xml", "15 07:40 /podcast.xml"], requests);
        Assert.DoesNotContain(host.Logs.Messages, m => m.Contains("a second time", StringComparison.Ordinal));
    }

    /// <summary>
    /// A day with four fetches for blocks with news and a download from the same host after each gives 9 requests with the one read of
    /// robots.txt, below the 20 that a host gets on a UTC day.
    /// </summary>
    [Fact]
    public async Task Loop_FourNewsBlocksWithADownloadEach_StaysBelowTheDailyCapAsync()
    {
        // Arrange
        TimeSpan timeLimit = TimeSpan.FromSeconds(20);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot);
        FetchEtiquetteRegistry registry = host.Services.GetRequiredService<FetchEtiquetteRegistry>();
        FeedSourceService service = Service(host);
        TimeSpan wait = await NextWaitAsync(service, time);
        List<HttpStatusCode> downloads = [];

        // Act
        for (int block = 0; block < 4; block++)
        {
            time.Advance(wait);
            wait = await NextWaitAsync(service, time);
            FetchExchange download = await registry.DownloadEnclosureAsync(
                new Uri($"https://{PodcastHost}/{block}.mp3"), Stream.Null, _ => Task.CompletedTask, _ => true, (_, _) => true, redirectLimit: 3, maxBodyBytes: 1024, timeLimit, TestContext.Current.CancellationToken);
            await time.WaitForTimerAsync(timeLimit, TestContext.Current.CancellationToken);
            await time.WaitForTimerAsync(Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken);
            downloads.Add(download.Status);
        }

        // Assert
        Assert.Equal(4, FeedRequests(server));
        Assert.Equal(Enumerable.Repeat(HttpStatusCode.OK, 4), downloads);
        FetchState state = await StateAsync(stateRoot, PodcastHost);
        Assert.Equal((s_today, 9), (state.RequestDay, state.RequestCount));
    }

    /// <summary>
    /// A lasting show on a day with four blocks with news is fetched once, before the first preparation of the day.
    /// </summary>
    [Fact]
    public async Task Loop_LastingShowOnADayWithFourNewsBlocks_FetchesOnceADayAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot, change: DirectorTestHost.MakePodcastShowLasting);
        FeedSourceService service = Service(host);
        TimeSpan toFetch = await NextWaitAsync(service, time);

        // Act
        time.Advance(toFetch);
        TimeSpan toNextFetch = await NextWaitAsync(service, time);

        // Assert
        Assert.Equal((TimeSpan.FromMinutes(15), s_oneDay), (toFetch, toNextFetch));
        Assert.Equal(1, FeedRequests(server));
        Assert.Equal("2026-12-15T0700", (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastFetchFor);
    }

    /// <summary>A dated show gets no fetch when no block has news, with a timetable or with an empty one: its loop ends.</summary>
    /// <param name="starts">The starts of the blocks.</param>
    [Theory]
    [InlineData("07:00", "09:00")]
    [InlineData]
    public async Task Loop_DatedShowWithNoNewsBlock_IsNeverFetchedAsync(params string[] starts)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = await StoppedNewsRootAsync();

        // Act
        using DirectorTestHost host = await StartNewsDayAsync(server, time, stateRoot, change: values =>
        {
            PlayoutRig.SetBlocks(values, "22:00", starts);
            for (int block = 0; block < starts.Length; block++)
            {
                values[TimetableSettings.ShowKey(block, 0)] = LastingId;
            }
        });
        FeedSourceService service = Service(host);
        Task<TimeSpan> nextWait = NextWaitAsync(service, time);
        await Task.WhenAny(service.ExecuteTask!, nextWait);

        // Assert
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully, "The loop of the dated show waits for a fetch.");
        Assert.DoesNotContain(server.Requests, r => r.Host == PodcastHost);
        await Assert.ThrowsAnyAsync<Exception>(() => nextWait);
    }

    /// <summary>
    /// Writes a podcast host's state whose last request for the feed was at 06:12 of <paramref name="lastDay"/>, for the block of 07:00.
    /// </summary>
    private static async Task SeedFeedAsync(string stateRoot, DateOnly lastDay, DateTimeOffset nextFetchAt, DateTimeOffset? backoffUntil = null)
    {
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt, backoffUntil: backoffUntil).ConfigureAwait(false);
        FetchState state = await StateAsync(stateRoot, PodcastHost).ConfigureAwait(false);
        DateTimeOffset lastRequest = new(lastDay.ToDateTime(TimeOnly.FromTimeSpan(s_earliestFetch.TimeOfDay)), TimeSpan.Zero);
        FeedFetchState feed = new(nextFetchAt, 0, LastFetchFor: ProgrammeIds.Block(lastDay, new TimeOnly(7, 0)), LastRequestAt: lastRequest, LastOutcome: "200");
        await new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync(state.WithFeed(PodcastUrl, feed), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>The podcast feed requests sent so far.</summary>
    private static int FeedRequests(FakeFeedServer server) =>
        server.Requests.Count(r => r.Host == PodcastHost && r.Path == FakeFeedServer.PodcastPath);

    private static FeedSourceService Service(DirectorTestHost host) =>
        host.Services.GetServices<IHostedService>().OfType<FeedSourceService>().Single();

    /// <summary>
    /// The due time of the next wait of the service's loops, request timeouts skipped; fails when the service ends first, as a service
    /// with no podcast loop does once its stopped news feeds end.
    /// </summary>
    private static Task<TimeSpan> NextWaitAsync(FeedSourceService service, TrackingTimeProvider time) =>
        time.NextTimerAsync(s_requestTimeout, service.ExecuteTask!);

    private static async Task<IReadOnlyList<EpisodeRecord>> EpisodesAsync(string stateRoot)
    {
        using EpisodeStore store = TestSettings.CreateEpisodeStore(stateRoot, NullLogger<EpisodeStore>.Instance);
        return await store.ReadAsync(PodcastFeedId, TestContext.Current.CancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("The episode store is unreadable.");
    }

    private static async Task<FetchState> StateAsync(string stateRoot, string host) =>
        await new FetchStateStore(new StateRootPaths(stateRoot)).ReadAsync(host, TestContext.Current.CancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("No fetch state was written.");

    /// <summary>A fresh state root whose two news feed hosts are stopped, so their loops end with no request.</summary>
    private static async Task<string> StoppedNewsRootAsync()
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-podcast-").FullName;
        await SeedAsync(stateRoot, FeedHost, StopReasons.Http451, s_start).ConfigureAwait(false);
        await SeedAsync(stateRoot, NewsHost, StopReasons.Http451, s_start).ConfigureAwait(false);
        return stateRoot;
    }

    private static Task SeedAsync(string stateRoot, string host, string? stopReason, DateTimeOffset nextFetchAt, DateTimeOffset? nextRequestAt = null, DateTimeOffset? backoffUntil = null)
    {
        FetchState state = new(
            host,
            stopReason,
            nextFetchAt,
            CurrentInterval: FeedDefinition.PodcastInterval.TotalSeconds,
            FeedFloor: 0,
            RequestDay: DateOnly.FromDateTime(s_day.UtcDateTime),
            RequestCount: 0,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal),
            NextRequestAt: nextRequestAt,
            BackoffUntil: backoffUntil);
        return new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Starts a director host with the source service and the test feed list, the podcast feed at its fixture path on its own host,
    /// every feed host routed to the fake server, and the given source of the jitter; runs no playout and takes the start-up checks'
    /// clock-sync timer, so the next timer is one of the source service. With <paramref name="hosted"/> false the host runs no source service, so a test
    /// starts and stops its own instances; <paramref name="change"/> changes the configuration values.
    /// </summary>
    private static async Task<DirectorTestHost> StartAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, Random random, bool hosted = true, Action<Dictionary<string, string?>>? change = null)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        values[FeedListSettings.Key(2, FeedListSettings.UrlField)] = new UriBuilder(Uri.UriSchemeHttps, PodcastHost) { Path = FakeFeedServer.PodcastPath }.Uri.ToString();
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        DirectorTestHost.MakePodcastShowLasting(values);
        change?.Invoke(values);
        DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder =>
        {
            server.PinFeedClient(builder.Services);
            server.RouteFeedClient(builder.Services);
            builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).ConfigurePrimaryHttpMessageHandler(() => new OkHandler());
            builder.Services.Remove(builder.Services.Single(d => d.ImplementationFactory is Func<IServiceProvider, PlayoutService>));
            if (hosted)
            {
                builder.Services.AddFeedSourceService();
            }

            builder.Services.AddSingleton(sp => new FetchEtiquetteRegistry(
                sp.GetRequiredService<IOptions<FeedListSettings>>(),
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<FetchStateStore>(),
                sp.GetRequiredService<IOptions<FeedSettings>>(),
                sp.GetRequiredService<TimeProvider>(),
                random,
                sp.GetRequiredService<NewsroomStatus>(),
                sp.GetRequiredService<ILogger<FetchEtiquette>>()));
        }).ConfigureAwait(false);
        await time.WaitForTimerAsync(s_syncWait).ConfigureAwait(false);
        return host;
    }

    /// <summary>
    /// Starts a director host whose podcast feed is a dated show, with a jitter of 0 and a broadcast day with news in the blocks of 07:00,
    /// 11:00, 14:00 and 15:00 and without in those of 09:00 and 17:00; the last two repeat the first two. The blocks take their episodes from a
    /// lasting show on a stopped host, whose fetch lead of 2 h makes its time of the day pass before most tests start, so its loop ends at once; after the
    /// preparation start of 07:00 it waits for the next day, and that timer is taken here. <paramref name="change"/> changes the configuration values after that.
    /// </summary>
    private static async Task<DirectorTestHost> StartNewsDayAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, bool hosted = true, Action<Dictionary<string, string?>>? change = null)
    {
        const string LastingHost = LastingId + ".example";
        TimeSpan lastingLead = TimeSpan.FromHours(2);
        await SeedAsync(stateRoot, LastingHost, StopReasons.Http451, s_day).ConfigureAwait(false);
        DirectorTestHost host = await StartAsync(server, time, stateRoot, new FixedRandom(0.5), hosted, values =>
        {
            DirectorTestHost.AddShow(values, 2, DirectorTestHost.PodcastShow with { Url = new Uri(PodcastUrl) });
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(LastingId) with { Kind = ShowKind.Lasting, MaxItemAge = null, FetchLead = lastingLead });
            TimeOnly first = new(7, 0);
            TimeOnly second = new(9, 0);
            AddBlock(0, first, news: true, repeats: null);
            AddBlock(1, second, news: false, repeats: null);
            AddBlock(2, new TimeOnly(11, 0), news: true, repeats: null);
            AddBlock(3, new TimeOnly(14, 0), news: true, repeats: null);
            AddBlock(4, new TimeOnly(15, 0), news: true, repeats: first);
            AddBlock(5, new TimeOnly(17, 0), news: false, repeats: second);
            change?.Invoke(values);

            void AddBlock(int index, TimeOnly start, bool news, TimeOnly? repeats) =>
                DirectorTestHost.AddBlock(values, index, new TimetableEntry(start, news, Pairs: true, repeats is null ? [LastingId] : [], repeats));
        }).ConfigureAwait(false);
        if (hosted && time.GetUtcNow() >= s_prepStart)
        {
            await time.WaitForTimerAsync(s_prepStart + s_oneDay - lastingLead - time.GetUtcNow()).ConfigureAwait(false);
        }

        return host;
    }

    /// <summary>
    /// Starts a director host as <see cref="StartNewsDayAsync"/>, with news in the blocks of 07:00, 09:00 and 09:10 and a fetch lead of 2 h: the
    /// fetch times are 04:45, 06:45 and 06:55, and the windows of the last two overlap.
    /// </summary>
    private static Task<DirectorTestHost> StartOverlappingDayAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, bool hosted = true) =>
        StartNewsDayAsync(server, time, stateRoot, hosted, change: values =>
        {
            PlayoutRig.SetBlocks(values, "22:00", "07:00", "09:00", "09:10");
            for (int block = 0; block < 3; block++)
            {
                values[TimetableSettings.Key(block, TimetableSettings.NewsField)] = "true";
                values[TimetableSettings.ShowKey(block, 0)] = LastingId;
            }

            values[FeedListSettings.Key(2, FeedListSettings.FetchLeadField)] = "02:00:00";
        });

    /// <summary>
    /// Runs a source service on a host of <see cref="StartOverlappingDayAsync"/> that has none, until its next wait ends at <paramref name="end"/>
    /// or later, and gives the requests to the podcast host. With <paramref name="restartAt"/>, a time after the preparation start of 07:00, a
    /// second service over the same state takes over then. The lasting show waits there for its fetch of the next day, 04:45, and that timer is
    /// taken here.
    /// </summary>
    private static async Task<List<string>> OverlappingDayRequestsAsync(DirectorTestHost host, FakeFeedServer server, TrackingTimeProvider time, DateTimeOffset? restartAt, DateTimeOffset end)
    {
        List<string> requests = [];
        using FeedSourceService first = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);
        await first.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        await AddRequestsUntilAsync(requests, first, server, time, restartAt ?? end).ConfigureAwait(false);
        await first.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        if (restartAt is { } at)
        {
            time.Advance(at - time.GetUtcNow());
            using FeedSourceService second = ActivatorUtilities.CreateInstance<FeedSourceService>(host.Services);
            await second.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            await time.WaitForTimerAsync(s_day.AddMinutes(((24 + 4) * 60) + 45) - at).ConfigureAwait(false);
            await AddRequestsUntilAsync(requests, second, server, time, end).ConfigureAwait(false);
            await second.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return requests;
    }

    /// <summary>
    /// Goes from wait to wait of the podcast loop, up to the one that ends at <paramref name="end"/> or later, and adds each request to the
    /// podcast host that is not in <paramref name="requests"/> yet, with the day and the time at which it was sent: the clock stands still
    /// while the loop works.
    /// </summary>
    private static async Task AddRequestsUntilAsync(List<string> requests, FeedSourceService service, FakeFeedServer server, TrackingTimeProvider time, DateTimeOffset end)
    {
        while (true)
        {
            TimeSpan wait = await NextWaitAsync(service, time).ConfigureAwait(false);
            DateTimeOffset now = time.GetUtcNow();
            requests.AddRange(server.Requests.Where(r => r.Host == PodcastHost).Skip(requests.Count).Select(r => string.Create(CultureInfo.InvariantCulture, $"{now:dd HH:mm} {r.Path}")));
            if (now + wait >= end)
            {
                return;
            }

            time.Advance(wait);
        }
    }

    /// <summary>A host of enclosures that answers each request with 200 and no byte.</summary>
    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    /// <summary>A <see cref="Random"/> whose draws follow a script; after its end the last value repeats.</summary>
    /// <param name="values">The draws in order, each in [0, 1).</param>
    private sealed class ScriptedRandom(params double[] values) : Random
    {
        private int _next;

        /// <inheritdoc/>
        public override double NextDouble() => this.Sample();

        /// <inheritdoc/>
        protected override double Sample() => values[Math.Min(Interlocked.Increment(ref this._next), values.Length) - 1];
    }
}
