// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the source hosted service: the cold-boot fetch, the store of each feed read, and the test-host default.</summary>
public sealed class FeedSourceServiceTests
{
    private const string FeedId = "mainichi-en";
    private const string PodcastFeedId = "radio-podcast-en";
    private const string FeedHost = "feed.example";
    private const string NewsHost = "news.example";
    private const string PodcastHost = "podcast.example";
    private const string SecondShowId = "second-show";
    private const string ThirdShowId = "third-show";

    /// <summary>The id of the one episode of the podcast fixture.</summary>
    private const string FixtureEpisodeId = "https://podcast.example/episodes/20261214";

    /// <summary>The wait after an attempt with the jitter factor 0.9: 180 min × 0.9, above the fixture feed's floor of 60 min.</summary>
    private static readonly TimeSpan s_jitteredInterval = TimeSpan.FromMinutes(162);
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");

    /// <summary>The timeout of each feed request in the test configuration, 30 s.</summary>
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The clock-sync wait of the test configuration: the start-up checks bound their probe with a timer of this due time.</summary>
    private static readonly TimeSpan s_syncWait = TimeSpan.FromMinutes(5);

    /// <summary>An empty store at start-up gives one fetch as soon as the etiquette allows, and the items are stored.</summary>
    [Fact]
    public async Task Start_EmptyStore_FetchesOnceAndStoresTheItemsAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await Eventually.HoldsAsync(() => File.Exists(new StateRootPaths(stateRoot).Items(DirectorTestHost.MainichiFeedId)));

        // Assert
        IReadOnlyList<FeedItem> items = await TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance).LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(9, items.Count);
        Assert.All(items, i => Assert.Equal(s_start, i.FetchedAt));
        Assert.Single(server.RequestsTo(FakeFeedServer.FeedPath));
    }

    /// <summary>A store whose newest item was fetched more than the 180 min feed interval ago also gives one fetch at start-up.</summary>
    [Fact]
    public async Task Start_StaleStore_FetchesOnceAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        DateTimeOffset old = s_start.AddMinutes(-181);
        await TestSettings.CreateItemStore(stateRoot, time, NullLogger<ItemStore>.Instance).MergeAsync(
            DirectorTestHost.MainichiFeedId,
            [new FeedItem("https://news.example/articles/000", DirectorTestHost.MainichiFeedId, DirectorTestHost.MainichiSourceName, "An older invented title", string.Empty, old, old, "https://news.example/articles/000")],
            TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);

        // The next attempt is waited for only after the items are stored. A read before that can hold the file while it is replaced.
        await time.WaitForTimerAsync(s_jitteredInterval, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(10, ItemCount(stateRoot));
        Assert.Single(server.RequestsTo(FakeFeedServer.FeedPath));
    }

    /// <summary>A 304 to the conditional request leaves the stored items as they were, bytes included.</summary>
    [Fact]
    public async Task Start_NotModifiedAnswer_LeavesTheItemStoreUnchangedAsync()
    {
        // Arrange
        const string ETag = "\"v1\"";
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.FeedPath, FeedAnswer.Feed() with { ETag = ETag }, FeedAnswer.Status(304));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        string itemsPath = Path.Combine(stateRoot, "source", FeedId, "items.json");
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await time.WaitForTimerAsync(s_jitteredInterval, TestContext.Current.CancellationToken);
        byte[] afterFirst = await File.ReadAllBytesAsync(itemsPath, TestContext.Current.CancellationToken);

        // Act
        time.Advance(s_jitteredInterval);
        await time.WaitForTimerAsync(s_jitteredInterval, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ETag, server.RequestsTo(FakeFeedServer.FeedPath)[1].Header("if-none-match"));
        Assert.Equal(afterFirst, await File.ReadAllBytesAsync(itemsPath, TestContext.Current.CancellationToken));
    }

    /// <summary>A stored next-fetch time in the future is waited for: no request until then.</summary>
    [Fact]
    public async Task Start_NextFetchInTheFuture_WaitsForItAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        FetchState state = new(
            "127.0.0.1",
            StopReason: null,
            NextFetchAt: s_start.AddMinutes(60),
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(60), TestContext.Current.CancellationToken);
        int before = server.Requests.Count;

        // Act
        time.Advance(TimeSpan.FromMinutes(60));
        await Eventually.HoldsAsync(() => server.RequestsTo(FakeFeedServer.FeedPath).Count == 1);

        // Assert
        Assert.Equal(0, before);
    }

    /// <summary>
    /// A feed floor beyond the longest timer (a <c>ttl</c> of 100000 min, a yearly <c>syn</c> period) keeps the loop running: it waits at
    /// most 24 h at a time, and the next attempt is not due, so it sends no request.
    /// </summary>
    [Theory]
    [InlineData(100000, null)]
    [InlineData(null, "yearly")]
    public async Task Start_FeedFloorBeyondTheTimerLimit_WaitsInSteps24HoursAsync(int? ttlMinutes, string? synPeriod)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.FeedPath, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes, synPeriod)));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        FeedSourceService service = host.Services.GetServices<IHostedService>().OfType<FeedSourceService>().Single();
        await time.WaitForTimerAsync(TimeSpan.FromHours(24), TestContext.Current.CancellationToken);

        // Act
        time.Advance(TimeSpan.FromHours(24));
        await time.WaitForTimerAsync(TimeSpan.FromHours(24), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(service.ExecuteTask!.IsCompleted);
        Assert.Single(server.RequestsTo(FakeFeedServer.FeedPath));
    }

    /// <summary>
    /// A fetch state that parses but is incomplete (no <c>request_count</c>) fails the attempt, contained and logged, and sends no
    /// request: the source fails closed until the file is replaced.
    /// </summary>
    [Fact]
    public async Task Start_IncompleteFetchState_SendsNoRequestAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        FetchState state = new(
            "127.0.0.1",
            StopReason: null,
            NextFetchAt: s_start,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);
        string path = new StateRootPaths(stateRoot).HostState("127.0.0.1");
        JsonObject json = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        json.Remove("request_count");
        await File.WriteAllTextAsync(path, json.ToJsonString(), TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await Eventually.HoldsAsync(() => host.Logs.Messages.Any(m => m.StartsWith("Feed source attempt failed (JsonException)", StringComparison.Ordinal)));

        // Assert
        Assert.Empty(server.Requests);
    }

    /// <summary>A stopped source ends the service loop with no request.</summary>
    [Fact]
    public async Task Start_StoppedSource_EndsTheLoopWithNoRequestAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        FetchState state = new(
            "127.0.0.1",
            StopReason: "http_451",
            NextFetchAt: s_start,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(new StateRootPaths(stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        FeedSourceService service = host.Services.GetServices<IHostedService>().OfType<FeedSourceService>().Single();
        await service.ExecuteTask!.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        // Assert
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Empty(server.Requests);
    }

    /// <summary>An attempt that throws is logged, and the next attempt waits the 180 min feed interval.</summary>
    [Fact]
    public async Task Start_UnreadableFetchState_LogsAndWaitsTheFeedIntervalAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        string path = new StateRootPaths(stateRoot).HostState("127.0.0.1");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{ not json", TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(180), TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(host.Logs.Messages, m => m.StartsWith("Feed source attempt failed (JsonException)", StringComparison.Ordinal));
        Assert.Empty(server.Requests);
    }

    /// <summary>
    /// A podcast feed read, sent to the podcast feed's own host, is merged into the episode store and not into the item store; the news
    /// feeds are stopped, so the podcast loop is the only one that runs. The start, 06:30, is inside the podcast feed's fetch window, so
    /// the fetch runs at once.
    /// </summary>
    [Fact]
    public async Task Start_PodcastFeedRead_MergesIntoTheEpisodeStoreOnlyAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start.AddMinutes(30));
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, PodcastHost, FeedHost, NewsHost);

        // Act
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot);
        await time.NextTimerAsync(s_requestTimeout, Service(host).ExecuteTask!);

        // Assert
        using EpisodeStore episodes = TestSettings.CreateEpisodeStore(stateRoot, NullLogger<EpisodeStore>.Instance);
        IReadOnlyList<EpisodeRecord>? stored = await episodes.ReadAsync(PodcastFeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://podcast.example/episodes/20261214"], stored!.Select(e => e.EpisodeId));
        Assert.False(File.Exists(new StateRootPaths(stateRoot).Items(PodcastFeedId)));
        Assert.Equal([(PodcastHost, "/robots.txt"), (PodcastHost, FakeFeedServer.PodcastPath)], server.Requests.Select(r => (r.Host, r.Path)));
    }

    /// <summary>
    /// Three podcast feeds with fetch leads of 30, 40 and 20 min are each fetched at a time of their own, 06:12, 06:01 and 06:23, once on
    /// each of two programme days, and each read goes into the episode store of its own feed.
    /// </summary>
    [Fact]
    public async Task Loops_SeveralPodcastFeeds_FetchEachOnceAProgrammeDayAsync()
    {
        // Arrange
        TimeSpan betweenFetches = TimeSpan.FromMinutes(11);
        string[] hosts = [PodcastHost, SecondShowId + ".example", ThirdShowId + ".example"];
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, PodcastHost, FeedHost, NewsHost);
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot, values =>
        {
            AddShow(values, 3, SecondShowId, TimeSpan.FromMinutes(40));
            AddShow(values, 4, ThirdShowId, TimeSpan.FromMinutes(20));
        });
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(12), TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(23), TestContext.Current.CancellationToken);

        // Act
        await FetchesAsync(TimeSpan.FromMinutes(1), betweenFetches, betweenFetches);
        int[] firstDay = Requests();
        await FetchesAsync(TimeSpan.FromHours(24) - betweenFetches - betweenFetches, betweenFetches, betweenFetches);

        // Assert
        Assert.Equal([1, 1, 1], firstDay);
        Assert.Equal([2, 2, 2], Requests());
        Assert.Equal((DirectorTestHost.PodcastShow.Credit, s_start.AddMinutes(12)), await StoredAsync(PodcastFeedId));
        Assert.Equal((DirectorTestHost.Show(SecondShowId).Credit, s_start.AddMinutes(1)), await StoredAsync(SecondShowId));
        Assert.Equal((DirectorTestHost.Show(ThirdShowId).Credit, s_start.AddMinutes(23)), await StoredAsync(ThirdShowId));

        // Each step reaches the fetch time of one feed, whose loop then waits 24 h for the same time of the next day.
        async Task FetchesAsync(params TimeSpan[] steps)
        {
            foreach (TimeSpan step in steps)
            {
                time.Advance(step);
                await time.WaitForTimerAsync(TimeSpan.FromHours(24), TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
        }

        int[] Requests() => [.. hosts.Select(h => server.RequestsTo(h + FakeFeedServer.PodcastPath).Count)];

        async Task<(string? Credit, DateTimeOffset FetchedAt)> StoredAsync(string feedId)
        {
            EpisodeRecord episode = Assert.Single(await EpisodesAsync(stateRoot, feedId).ConfigureAwait(false));
            return (episode.Credit, episode.FetchedAt);
        }
    }

    /// <summary>
    /// A podcast feed that fails at 06:12, with an error that is tried again on the next day or with a refusal that stops it, leaves the
    /// fetch of another podcast feed at its own time, 06:23.
    /// </summary>
    /// <param name="status">The answer of the first podcast feed.</param>
    /// <param name="logged">The start of the log line of the failure.</param>
    [Theory]
    [InlineData(500, "Feed fetch failed (500)")]
    [InlineData(403, "Feed source stopped (http_403)")]
    public async Task Loops_OnePodcastFeedFails_FetchesTheOtherAtItsTimeAsync(int status, string logged)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(PodcastHost + FakeFeedServer.PodcastPath, FeedAnswer.Status(status));
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, PodcastHost, FeedHost, NewsHost);
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot, values => AddShow(values, 3, SecondShowId, TimeSpan.FromMinutes(20)));
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(12), TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(23), TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMinutes(12));
        await Eventually.HoldsAsync(() => host.Logs.Messages.Any(m => m.StartsWith(logged, StringComparison.Ordinal)));

        // Act
        time.Advance(TimeSpan.FromMinutes(11));
        await Eventually.HoldsAsync(() => File.Exists(new StateRootPaths(stateRoot).EpisodeStore(SecondShowId)));

        // Assert
        Assert.Equal(s_start.AddMinutes(23), Assert.Single(await EpisodesAsync(stateRoot, SecondShowId)).FetchedAt);
        Assert.Single(server.RequestsTo(PodcastHost + FakeFeedServer.PodcastPath));
        Assert.False(File.Exists(new StateRootPaths(stateRoot).EpisodeStore(PodcastFeedId)));
    }

    /// <summary>
    /// While the request of one podcast feed has no answer, another podcast feed is fetched and stored, and a preparation runs to its end
    /// with an episode that the late feed's store had before; the late answer is stored after that. The clock stands still from the
    /// start, 06:30, inside the fetch window of both feeds, so no time limit ends the open request.
    /// </summary>
    [Fact]
    public async Task Loops_OnePodcastFeedLate_DelaysNeitherAnotherFeedNorThePreparationAsync()
    {
        // Arrange
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(FakeFeedServer.FeedPath, FeedAnswer.Status(304), FeedAnswer.Status(304));
        server.Script(PodcastHost + FakeFeedServer.PodcastPath, new FeedAnswer(Body: FakeFeedServer.Fixture(FakeFeedServer.PodcastFixture), Hold: answered.Task));
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values =>
            {
                values[ProgrammeSettings.OnAirStartKey] = "07:00";
                values[FeedListSettings.Key(2, FeedListSettings.UrlField)] = "https://" + PodcastHost + FakeFeedServer.PodcastPath;
                values[FeedListSettings.EnclosureHostKey(2, 1)] = DirectorTestHost.PodcastShow.EnclosureHosts[0];
                DirectorTestHost.MakePodcastShowLasting(values);
                AddShow(values, 3, SecondShowId, TimeSpan.FromMinutes(30));
            },
            builder =>
            {
                server.RouteFeedClient(builder.Services);
                AddSource(builder, server);
            },
            now: s_start.AddMinutes(30));
        await rig.SeedEverySegmentAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        await Eventually.HoldsAsync(() => server.RequestsTo(PodcastHost + FakeFeedServer.PodcastPath).Count == 1);

        // Act
        await Eventually.HoldsAsync(() => File.Exists(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(SecondShowId)));
        ProgrammeOutcome outcome = await rig.RunAsync();
        IReadOnlyList<EpisodeRecord> beforeTheAnswer = await rig.StoredEpisodesAsync();
        answered.SetResult();

        // A failed attempt is not repeated while the clock stands still, so it ends the wait too, and the store shows it below.
        await Eventually.HoldsAsync(() => IsStored(rig, FixtureEpisodeId)
            || rig.Host.Logs.Messages.Any(m => m.Contains(" failed (", StringComparison.Ordinal) && m.Contains(PodcastFeedId, StringComparison.Ordinal)));

        // Assert
        Assert.Equal([EpisodeStoreSeed.EpisodeId(1), FixtureEpisodeId], (await rig.StoredEpisodesAsync()).Select(e => e.EpisodeId));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Contains(EpisodeStoreSeed.EpisodeId(1), await rig.OrderTextAsync(), StringComparison.Ordinal);
        Assert.Equal([EpisodeStoreSeed.EpisodeId(1)], beforeTheAnswer.Select(e => e.EpisodeId));
        Assert.Equal([FixtureEpisodeId], (await rig.StoredEpisodesAsync(SecondShowId)).Select(e => e.EpisodeId));
    }

    /// <summary>
    /// A read of each news feed, sent to the feed's own host, is merged into its item store <c>source/&lt;feed-id&gt;/items.json</c> and
    /// not into an episode store: the Mainichi fixture gives 9 items, the nippon.com fixture 3. The other news feed is stopped and the
    /// podcast feed is left out of the feed list, so the feed's loop is the only one that runs.
    /// </summary>
    /// <param name="feedId">The news feed id.</param>
    /// <param name="feedHost">The host of the feed.</param>
    /// <param name="otherHost">The host of the other news feed.</param>
    /// <param name="path">The feed path on the fake server.</param>
    /// <param name="count">The items of the fixture.</param>
    [Theory]
    [InlineData("mainichi-en", FeedHost, NewsHost, "/rss", 9)]
    [InlineData("nippon-en", NewsHost, FeedHost, "/nippon.xml", 3)]
    public async Task Start_NewsFeedRead_MergesIntoItsItemStoreAsync(string feedId, string feedHost, string otherHost, string path, int count)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, feedHost, otherHost);

        // Act
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot, LeaveOutThePodcastFeed);
        await time.NextTimerAsync(s_requestTimeout, Service(host).ExecuteTask!);

        // Assert
        Assert.Equal(count, ItemCount(stateRoot, feedId));
        Assert.False(File.Exists(new StateRootPaths(stateRoot).EpisodeStore(feedId)));
        Assert.Equal([(feedHost, "/robots.txt"), (feedHost, path)], server.Requests.Select(r => (r.Host, r.Path)));
    }

    /// <summary>
    /// The nippon.com feed is fetched on its own interval, 720 min × 0.9 = 648 min, whatever its enabled flag says; the Mainichi feed is
    /// stopped and the podcast feed is left out of the feed list, so its loop is the only one that runs.
    /// </summary>
    /// <param name="enabled">The enabled flag of the nippon.com feed.</param>
    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task Start_NipponFeedEitherEnabledFlag_FetchesOnItsOwnIntervalAsync(string enabled)
    {
        // Arrange
        TimeSpan jitteredInterval = TimeSpan.FromMinutes(648);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, NewsHost, FeedHost);
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot, values =>
        {
            LeaveOutThePodcastFeed(values);
            values[FeedListSettings.Key(1, FeedListSettings.EnabledField)] = enabled;
        });
        FeedSourceService service = Service(host);
        TimeSpan wait = await time.NextTimerAsync(s_requestTimeout, service.ExecuteTask!);
        int first = server.RequestsTo(FakeFeedServer.NipponPath).Count;

        // Act
        time.Advance(wait);
        await time.NextTimerAsync(s_requestTimeout, service.ExecuteTask!);

        // Assert
        Assert.Equal(jitteredInterval, wait);
        Assert.Equal(1, first);
        Assert.Equal(2, server.RequestsTo(FakeFeedServer.NipponPath).Count);
    }

    /// <summary>
    /// The Japanese feed shares the host of the first news feed and is fetched on its own interval: 240 min × 0.9 = 216 min beside
    /// 162 min, never two requests at once and one robots.txt read for both; its items go into its own item store.
    /// </summary>
    [Fact]
    public async Task Start_JapaneseFeedOnTheSharedHost_FetchesOnItsOwnIntervalAsync()
    {
        // Arrange
        const string JapanesePath = "/japanese.rss";
        TimeSpan japaneseInterval = TimeSpan.FromMinutes(216);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(JapanesePath, FeedAnswer.Feed(), FeedAnswer.Feed());
        using TrackingTimeProvider time = new(s_start);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-source-").FullName;
        await SeedHostsAsync(stateRoot, FeedHost, NewsHost);
        using DirectorTestHost host = await StartAllFeedsAsync(server, time, stateRoot, values =>
        {
            LeaveOutThePodcastFeed(values);
            DirectorTestHost.AddJapaneseFeed(values, 2);
        });
        await time.WaitForTimerAsync(s_jitteredInterval, TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(japaneseInterval, TestContext.Current.CancellationToken);

        // Act
        time.Advance(s_jitteredInterval);
        await time.WaitForTimerAsync(s_jitteredInterval, TestContext.Current.CancellationToken);
        int beforeItsInterval = server.RequestsTo(JapanesePath).Count;
        time.Advance(japaneseInterval - s_jitteredInterval);
        await time.WaitForTimerAsync(japaneseInterval, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, beforeItsInterval);
        Assert.Equal((2, 2), (server.RequestsTo(JapanesePath).Count, server.RequestsTo(FakeFeedServer.FeedPath).Count));
        Assert.Single(server.RequestsTo(FakeFeedServer.RobotsPath));
        Assert.Equal(1, server.MaxInFlight);
        Assert.Equal(9, ItemCount(stateRoot, DirectorTestHost.JapaneseFeedId));
    }

    /// <summary>A director test host started with its defaults has no feed source service and a fake clock: 0 requests.</summary>
    [Fact]
    public async Task Start_TestHostDefaults_SendsNoRequestAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: values => values[FeedListSettings.Key(0, FeedListSettings.UrlField)] = server.FeedUrl.ToString(),
            configure: builder => server.PinFeedClient(builder.Services)).ConfigureAwait(true);

        // Assert
        Assert.Empty(host.Services.GetServices<IHostedService>().OfType<FeedSourceService>());
        Assert.IsType<FakeTimeProvider>(host.Services.GetRequiredService<TimeProvider>(), exactMatch: false);
        Assert.Empty(server.Requests);
    }

    /// <summary>
    /// Whether the podcast feed's store holds an episode. The store itself reads the file, under the lock of its writes: on Windows an open
    /// file cannot be replaced, so a read of the file in a wait can make the one write of the feed's attempt fail.
    /// </summary>
    private static bool IsStored(ProgrammeRig rig, string episodeId) =>
        rig.StoredEpisodesAsync().GetAwaiter().GetResult().Any(e => e.EpisodeId == episodeId);

    private static int ItemCount(string stateRoot, string feedId = DirectorTestHost.MainichiFeedId) =>
        File.ReadAllText(new StateRootPaths(stateRoot).Items(feedId)).Split("\"item_id\"").Length - 1;

    /// <summary>
    /// Starts a director host whose feed source service is opted in and pinned to the fake feed server, with the jitter factor 0.9,
    /// so each due time is exact.
    /// </summary>
    private static Task<DirectorTestHost> StartAsync(FakeFeedServer server, TimeProvider time, string stateRoot)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        DirectorTestHost.ServeOnlyFirstFeed(values, server.FeedUrl);
        return DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder => AddSource(builder, server));
    }

    /// <summary>
    /// Starts a director host whose feed source service runs every feed of the test feed list, each on its own host and at its fixture
    /// path, every host routed to the fake feed server, with the jitter factor 0.9; takes the start-up checks' clock-sync timer and the timeout timer of the start-up sink command, so the
    /// next timer is one of the source service.
    /// </summary>
    private static async Task<DirectorTestHost> StartAllFeedsAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, Action<Dictionary<string, string?>>? adjust = null)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        values[FeedListSettings.Key(1, FeedListSettings.UrlField)] = "https://news.example" + FakeFeedServer.NipponPath;
        values[FeedListSettings.Key(2, FeedListSettings.UrlField)] = "https://" + PodcastHost + FakeFeedServer.PodcastPath;
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        DirectorTestHost.MakePodcastShowLasting(values);
        adjust?.Invoke(values);
        DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder =>
        {
            server.RouteFeedClient(builder.Services);
            AddSource(builder, server);
        }).ConfigureAwait(false);
        await time.WaitForTimerAsync(s_syncWait).ConfigureAwait(false);
        await time.WaitForTimerAsync(DirectorTestHost.SinkControlTimeout).ConfigureAwait(false);
        return host;
    }

    /// <summary>Pins the feed client to the server and opts in the source service, with the jitter factor 0.9.</summary>
    private static void AddSource(WebApplicationBuilder builder, FakeFeedServer server)
    {
        server.PinFeedClient(builder.Services);
        builder.Services.AddFeedSourceService();
        builder.Services.AddSingleton(sp => new FetchEtiquetteRegistry(
            sp.GetRequiredService<IOptions<FeedListSettings>>(),
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<FetchStateStore>(),
            sp.GetRequiredService<IOptions<FeedSettings>>(),
            sp.GetRequiredService<TimeProvider>(),
            new FixedRandom(0),
            sp.GetRequiredService<NewsroomStatus>(),
            sp.GetRequiredService<ILogger<FetchEtiquette>>()));
    }

    private static FeedSourceService Service(DirectorTestHost host) =>
        host.Services.GetServices<IHostedService>().OfType<FeedSourceService>().Single();

    /// <summary>Adds a podcast feed on a host of its own at the fixture path, which takes the episode of the fixture.</summary>
    private static void AddShow(IDictionary<string, string?> values, int index, string id, TimeSpan fetchLead) =>
        DirectorTestHost.AddShow(values, index, DirectorTestHost.Show(id) with
        {
            Kind = ShowKind.Lasting,
            MaxItemAge = null,
            Url = new Uri("https://" + id + ".example" + FakeFeedServer.PodcastPath),
            EnclosureHosts = DirectorTestHost.PodcastShow.EnclosureHosts,
            FetchLead = fetchLead,
        });

    private static async Task<IReadOnlyList<EpisodeRecord>> EpisodesAsync(string stateRoot, string feedId)
    {
        using EpisodeStore store = TestSettings.CreateEpisodeStore(stateRoot, NullLogger<EpisodeStore>.Instance);
        return await store.ReadAsync(feedId, TestContext.Current.CancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("The episode store is unreadable.");
    }

    /// <summary>Removes the podcast feed, entry 2, from the test feed list.</summary>
    private static void LeaveOutThePodcastFeed(Dictionary<string, string?> values)
    {
        const string Podcast = FeedListSettings.FeedsKey + ":2:";
        foreach (string key in values.Keys.Where(k => k.StartsWith(Podcast, StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }
    }

    /// <summary>Writes a fetch state that is due at the start for the host under test, and a stopped one for each other host.</summary>
    private static async Task SeedHostsAsync(string stateRoot, string runningHost, params string[] stoppedHosts)
    {
        FetchStateStore states = new(new StateRootPaths(stateRoot));
        await states.WriteAsync(HostState(runningHost, stopReason: null), TestContext.Current.CancellationToken).ConfigureAwait(false);
        foreach (string stopped in stoppedHosts)
        {
            await states.WriteAsync(HostState(stopped, StopReasons.Http451), TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A fetch state of a host that is due at the start, stopped when a stop reason is given.</summary>
    private static FetchState HostState(string host, string? stopReason) => new(
        host,
        stopReason,
        NextFetchAt: s_start,
        CurrentInterval: 10800,
        FeedFloor: 0,
        RequestDay: new DateOnly(2026, 12, 15),
        RequestCount: 0,
        Robots: null,
        Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
}
