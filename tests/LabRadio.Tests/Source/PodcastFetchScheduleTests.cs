// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Source;

/// <summary>
/// Tests for the podcast feed's daily fetch in the source service: the fetch time before the preparation start, its jitter, a fetch
/// that cannot end before the preparation start, and one fetch per programme day. The preparation start is that of the first block of the
/// day, which starts with the on-air hours: here 07:00 in UTC, with a preparation lead of 15 min, a fetch lead of 30 min and a request timeout of 30 s. The news feeds of the test feed list are
/// stopped, so the podcast loop is the only one that waits.
/// </summary>
public sealed class PodcastFetchScheduleTests
{
    private const string FeedHost = "feed.example";
    private const string NewsHost = "news.example";
    private const string PodcastHost = "podcast.example";
    private const string PodcastUrl = "https://podcast.example/podcast.xml";
    private const string PodcastFeedId = "radio-podcast-en";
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
            DirectorTestHost.MakePodcastShowLasting(values);
            DirectorTestHost.AddShow(values, 3, second);
            PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00");
        });
        FeedSourceService service = Service(host);

        // Playout has nothing to air and waits for the start of the first block.
        await time.WaitForTimerAsync(TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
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
    [Theory]
    [InlineData("05:00", 252)]
    [InlineData("09:00", 492)]
    public async Task Loop_OnAirStartMovedSinceTheLastFetch_FetchesInTheNewWindowAsync(string onAirStart, int fetchMinutes)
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
        Assert.Equal(s_today, (await StateAsync(stateRoot, PodcastHost)).Feeds![PodcastUrl].LastProgrammeDay);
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
        Assert.Single(host.Logs.Messages, "robots.txt holds radio-podcast-en a second time: no further attempt on this programme day.");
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
    /// Writes a podcast host's state whose last request for the feed was at 06:12 of <paramref name="lastDay"/>.
    /// </summary>
    private static async Task SeedFeedAsync(string stateRoot, DateOnly lastDay, DateTimeOffset nextFetchAt, DateTimeOffset? backoffUntil = null)
    {
        await SeedAsync(stateRoot, PodcastHost, stopReason: null, nextFetchAt, backoffUntil: backoffUntil).ConfigureAwait(false);
        FetchState state = await StateAsync(stateRoot, PodcastHost).ConfigureAwait(false);
        DateTimeOffset lastRequest = new(lastDay.ToDateTime(TimeOnly.FromTimeSpan(s_earliestFetch.TimeOfDay)), TimeSpan.Zero);
        FeedFetchState feed = new(nextFetchAt, 0, LastProgrammeDay: lastDay, LastRequestAt: lastRequest, LastOutcome: "200");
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
    /// every feed host routed to the fake server, and the given source of the jitter; takes the start-up checks' clock-sync timer and the timeout timer of the start-up sink command, so
    /// the next timer is one of the source service. With <paramref name="hosted"/> false the host runs no source service, so a test
    /// starts and stops its own instances; <paramref name="change"/> changes the configuration values.
    /// </summary>
    private static async Task<DirectorTestHost> StartAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, Random random, bool hosted = true, Action<Dictionary<string, string?>>? change = null)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        values[FeedListSettings.Key(2, FeedListSettings.UrlField)] = new UriBuilder(Uri.UriSchemeHttps, PodcastHost) { Path = FakeFeedServer.PodcastPath }.Uri.ToString();
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        change?.Invoke(values);
        DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder =>
        {
            server.PinFeedClient(builder.Services);
            server.RouteFeedClient(builder.Services);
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
        await time.WaitForTimerAsync(DirectorTestHost.SinkControlTimeout).ConfigureAwait(false);
        return host;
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
