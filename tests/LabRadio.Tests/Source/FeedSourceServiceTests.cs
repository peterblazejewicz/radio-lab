// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the source hosted service: the cold-boot fetch and the test-host default.</summary>
public sealed class FeedSourceServiceTests
{
    private const string FeedId = "mainichi-en";

    /// <summary>The wait after an attempt with the jitter factor 0.9: 180 min × 0.9, above the fixture feed's floor of 60 min.</summary>
    private static readonly TimeSpan s_jitteredInterval = TimeSpan.FromMinutes(162);
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");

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
        IReadOnlyList<FeedItem> items = await new ItemStore(new StateRootPaths(stateRoot), time, NullLogger<ItemStore>.Instance).LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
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
        await new ItemStore(new StateRootPaths(stateRoot), time, NullLogger<ItemStore>.Instance).MergeAsync(
            DirectorTestHost.MainichiFeedId,
            [new FeedItem("https://news.example/articles/000", DirectorTestHost.MainichiFeedId, DirectorTestHost.MainichiSourceName, "An older invented title", string.Empty, old, old, "https://news.example/articles/000")],
            TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await StartAsync(server, time, stateRoot);
        await Eventually.HoldsAsync(() => server.RequestsTo(FakeFeedServer.FeedPath).Count == 1);
        await Eventually.HoldsAsync(() => ItemCount(stateRoot) == 10);

        // Assert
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

    private static int ItemCount(string stateRoot)
    {
        string path = new StateRootPaths(stateRoot).Items(DirectorTestHost.MainichiFeedId);
        try
        {
            return File.ReadAllText(path).Split("\"item_id\"").Length - 1;
        }
        catch (IOException)
        {
            // The file is being replaced; the next check reads it.
            return 0;
        }
    }

    /// <summary>
    /// Starts a director host whose feed source service is opted in and pinned to the fake feed server, with the jitter factor 0.9,
    /// so each due time is exact.
    /// </summary>
    private static Task<DirectorTestHost> StartAsync(FakeFeedServer server, TimeProvider time, string stateRoot)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        DirectorTestHost.ServeOnlyFirstFeed(values, server.FeedUrl);
        return DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder =>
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
                sp.GetRequiredService<ILogger<FetchEtiquette>>()));
        });
    }
}
