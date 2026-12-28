// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>The fetch etiquette, against the fake feed server.</summary>
public sealed class FetchEtiquetteTests
{
    private const string InfoUrlKey = "LabRadio:Feed:InfoUrl";
    private const string Feed = "/rss";
    private const string Robots = "/robots.txt";
    private const string RedirectTarget = "/rss2";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    /// <summary>With the info URL unset the User-Agent is the product alone, with no <c>+&lt;commit&gt;</c> suffix.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_InfoUrlUnset_SendsUserAgentWithoutCommentAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values.Remove(InfoUrlKey));

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.All(rig.Server.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+$", r.Header("user-agent")));
    }

    /// <summary>Jitter first, then the clamp: a <c>ttl</c> of 20 min and a <c>syn</c> period of 20 min leave the jittered 162 min.</summary>
    [Theory]
    [InlineData(20, "hourly", 3, 162)]
    public async Task FetchNewsFeedAsync_TtlOrSynFloor_ClampsTheJitteredIntervalAsync(int? ttl, string? period, int? frequency, int expectedMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttl, period, frequency)));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(expectedMinutes), fetch.NextFetchAt);
    }

    /// <summary>With a feed <c>ttl</c> of 60 min, a <c>Retry-After</c> of 600 s gives 60 min.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RetryAfterUnderTtl_WaitsTheTtlAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 60)), FeedAnswer.Status(503) with { RetryAfter = "600" });
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(first.NextFetchAt.AddMinutes(60), second.NextFetchAt);
    }

    /// <summary>The feed floor (<c>ttl</c> 480 min) also floors the backoff wait: a 500 after it waits 480 min, not 360.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_ErrorAfterTtlFeed_WaitsTheFeedFloorAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 480)), FeedAnswer.Status(500));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch fetched = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(fetched.NextFetchAt);

        // Act
        FeedFetch failed = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(480), fetched.NextFetchAt);
        Assert.Equal(FeedFetchKind.Failed, failed.Kind);
        Assert.Equal(s_start.AddMinutes(960), failed.NextFetchAt);
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>A robots.txt <c>Retry-After</c> of 18 h sets <c>backoff_until</c> to its end, and the next fetch is at that end.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsRetryAfter_SetsBackoffUntilAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false);
        rig.Server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "64800" });

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddHours(18), state.BackoffUntil);
        Assert.Equal(s_start.AddHours(18), rig.Entry(state).NextFetchAt);
    }

    /// <summary>
    /// An error without <c>Retry-After</c> sets <c>backoff_until</c> to the end of the doubled interval, not floored: 360 min; after
    /// a feed with a <c>ttl</c> of 480 min the next fetch waits the feed floor, later than <c>backoff_until</c>.
    /// </summary>
    [Theory]
    [InlineData(null, 360, 360)]
    [InlineData(480, 360, 480)]
    public async Task FetchNewsFeedAsync_ErrorWithoutRetryAfter_SetsBackoffUntilToTheDoubledIntervalAsync(int? ttl, int backoffMinutes, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttl)), FeedAnswer.Status(500));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch fetched = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(fetched.NextFetchAt);

        // Act
        await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(fetched.NextFetchAt.AddMinutes(backoffMinutes), state.BackoffUntil);
        Assert.Equal(fetched.NextFetchAt.AddMinutes(nextMinutes), rig.Entry(state).NextFetchAt);
    }

    /// <summary>
    /// A robots.txt answer that allows no request and gives no hold keeps the <c>backoff_until</c> that the state already had, here
    /// one that ended an hour before the attempt (a hold that has not ended makes the attempt not due).
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsErrorWithoutHold_KeepsTheStoredBackoffUntilAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false);
        DateTimeOffset held = s_start.AddHours(-1);
        FetchState seeded = (await rig.StateAsync()) with { BackoffUntil = held };
        await rig.Store.WriteAsync(seeded, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, FeedAnswer.Status(500));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal(held, (await rig.StateAsync()).BackoffUntil);
    }

    /// <summary>A 200, or a 304, after a backoff clears <c>backoff_until</c>.</summary>
    [Theory]
    [InlineData(200)]
    [InlineData(304)]
    public async Task FetchNewsFeedAsync_SuccessAfterBackoff_ClearsBackoffUntilAsync(int status)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(500), status == 200 ? FeedAnswer.Feed() : FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch failed = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        DateTimeOffset? held = (await rig.StateAsync()).BackoffUntil;
        rig.Time.SetUtcNow(failed.NextFetchAt);

        // Act
        await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(360), held);
        Assert.Null((await rig.StateAsync()).BackoffUntil);
    }

    /// <summary>A stored feed floor of 240 min also floors the wait after robots.txt disallows the feed: 240 min, not 162.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsDisallowsWithFeedFloor_WaitsTheFeedFloorAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false, feedFloor: 14400);
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nDisallow: /\n"));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(240), fetch.NextFetchAt);
    }

    /// <summary>A 200 body that is not a readable feed (no XML, or a DTD) is an error: the interval doubles.</summary>
    [Theory]
    [InlineData("not a feed")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e \"v\">]><x>&e;</x>")]
    public async Task FetchNewsFeedAsync_UnreadableBody_DoublesTheIntervalAsync(string body)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(body));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(360), fetch.NextFetchAt);
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>
    /// The robots.txt request counts against the cap. At 23:50 UTC the attempt it stops waits the normal next fetch, because
    /// that ends after the next UTC midnight: 162 min after the robots.txt request, or the stored feed floor of 240 min when the cap
    /// already stops the robots.txt request.
    /// </summary>
    [Theory]
    [InlineData(19, 0, 1, 2, 32)]
    [InlineData(20, 14400, 0, 3, 50)]
    public async Task FetchNewsFeedAsync_RobotsRequestReachesCap_SendsNoFeedRequestAsync(int seededCount, int feedFloor, int expectedRobotsRequests, int expectedHour, int expectedMinute)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: seededCount, robotsFresh: false, feedFloor: feedFloor);
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero));
        DateTimeOffset expectedNext = new(2026, 12, 16, expectedHour, expectedMinute, 0, TimeSpan.Zero);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0)).FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Capped, fetch.Kind);
        Assert.Equal(Enumerable.Repeat(Robots, expectedRobotsRequests), rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(expectedNext, fetch.NextFetchAt);
        Assert.Equal(expectedNext, rig.Entry(await rig.StateAsync()).NextFetchAt);
    }

    /// <summary>
    /// Each redirect hop counts against the cap. At 23:50 UTC a hop stopped by the cap waits the normal next fetch, as a
    /// fetch does, because it ends after the next UTC midnight: 162 min, or the stored feed floor of 240 min.
    /// </summary>
    [Theory]
    [InlineData(18, 0, 2, "Fetched", 2, 32)]
    [InlineData(19, 0, 1, "Capped", 2, 32)]
    [InlineData(19, 14400, 1, "Capped", 3, 50)]
    public async Task FetchNewsFeedAsync_RedirectHops_CountAgainstCapAsync(int seededCount, int feedFloor, int expectedRequests, string expectedKind, int expectedHour, int expectedMinute)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: seededCount, robotsFresh: true, feedFloor: feedFloor);
        rig.Server.Script(Feed, FeedAnswer.Redirect(RedirectTarget));
        rig.Server.Script(RedirectTarget, FeedAnswer.Feed());
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero));
        DateTimeOffset expectedNext = new(2026, 12, 16, expectedHour, expectedMinute, 0, TimeSpan.Zero);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0)).FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(expectedKind, fetch.Kind.ToString());
        Assert.Equal(expectedRequests, rig.Server.Requests.Count);
        Assert.Equal(20, state.RequestCount);
        Assert.Equal(expectedNext, fetch.NextFetchAt);
        Assert.Equal(expectedNext, rig.Entry(state).NextFetchAt);
    }

    /// <summary>Robots.txt is read again 24 h after it was read, not before.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsCache_IsReadAgainAfter24HoursAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);
        await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(24));

        // Act
        await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, Feed, Feed, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>A 4xx robots.txt allows the feed.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots4xx_AllowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(404));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>A 5xx or a transport error on robots.txt disallows the feed until the next read, which is the next attempt.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchNewsFeedAsync_RobotsUnreachable_DisallowsUntilNextReadAsync(bool abort)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, abort ? new FeedAnswer(Abort: true) : FeedAnswer.Status(503));
        FetchEtiquette etiquette = rig.Etiquette();

        // Act
        FeedFetch first = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);
        FeedFetch second = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, first.Kind);
        Assert.Equal(s_start.AddMinutes(162), first.NextFetchAt);
        Assert.Equal(FeedFetchKind.Fetched, second.Kind);
        Assert.Equal([Robots, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>Each request is counted and the count written before the request is sent, so a crash cannot lose it.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_OpenRequest_IsAlreadyCountedInTheStateAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Feed, FeedAnswer.Feed() with { Hold = release.Task });
        Task<FeedFetch> fetch = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        FetchState whileOpen = await rig.StateAsync();
        release.SetResult();
        await fetch.ConfigureAwait(true);

        // Assert
        Assert.Equal(2, whileOpen.RequestCount);
        Assert.Equal(new DateOnly(2026, 12, 15), whileOpen.RequestDay);
    }

    /// <summary>The feed floor, the validators, the robots cache and the daily count survive a restart.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Restart_KeepsFloorValidatorsRobotsAndCountAsync()
    {
        // Arrange
        const string ETag = "\"v7\"";
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 240)) with { ETag = ETag }, FeedAnswer.Status(304));
        FeedFetch first = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(240), first.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotModified, second.Kind);
        Assert.Equal(first.NextFetchAt.AddMinutes(240), second.NextFetchAt);
        Assert.Equal(ETag, rig.Server.RequestsTo(Feed)[1].Header("if-none-match"));
        Assert.Equal([Robots, Feed, Feed], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(3, state.RequestCount);
        Assert.Equal(14400, rig.Entry(state).FeedFloor);
    }

    /// <summary>A backoff end survives a restart: no request before it.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RestartDuringBackoff_WaitsForTheBackoffEndAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(500));
        FeedFetch failed = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        int requests = rig.Server.Requests.Count;
        rig.Time.SetUtcNow(s_start.AddMinutes(359));

        // Act
        FeedFetch early = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(360), failed.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotDue, early.Kind);
        Assert.Equal(s_start.AddMinutes(360), early.NextFetchAt);
        Assert.Equal(requests, rig.Server.Requests.Count);
    }

    /// <summary>Only the feed URL and robots.txt are requested.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_NormalFetch_RequestsOnlyRobotsAndFeedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.All(rig.Server.Requests, r => Assert.Equal("https", r.Scheme));
    }

    /// <summary>A redirect to another host or to a non-<c>https</c> URL is refused; nothing more is requested.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchNewsFeedAsync_RedirectOffTheFeedHost_IsRefusedAsync(bool otherHost)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        Uri target = otherHost
            ? new UriBuilder(rig.Server.FeedUrl) { Host = "localhost" }.Uri
            : new Uri(rig.Server.HttpBaseUrl, "rss");
        rig.Server.Script(Feed, FeedAnswer.Redirect(target.ToString()));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>A redirect to <c>https</c> on the feed host is followed.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RedirectOnTheFeedHost_IsFollowedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Redirect(new Uri(rig.Server.BaseUrl, "rss2").ToString()));
        rig.Server.Script(RedirectTarget, FeedAnswer.Feed());

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed, RedirectTarget], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// After robots.txt and the feed, the host state holds the time of the last request (the fake clock's instant) and its outcome:
    /// the feed status as three digits, or <c>transport_error</c> for a closed connection, never an exception type name.
    /// </summary>
    /// <param name="status">The feed status; ignored when <paramref name="abort"/>.</param>
    /// <param name="abort">Whether the feed connection is closed with no response.</param>
    /// <param name="expected">The stored outcome.</param>
    [Theory]
    [InlineData(200, false, "200")]
    [InlineData(304, false, "304")]
    [InlineData(503, false, "503")]
    [InlineData(200, true, "transport_error")]
    public async Task FetchNewsFeedAsync_FeedAnswer_StoresLastRequestAndOutcomeAsync(int status, bool abort, string expected)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedAnswer answer = abort ? new FeedAnswer(Abort: true) : status == 200 ? FeedAnswer.Feed() : FeedAnswer.Status(status);
        rig.Server.Script(Feed, answer);

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.Equal(rig.Time.GetUtcNow(), state.LastRequestAt);
        Assert.Equal(expected, state.LastOutcome);
    }

    /// <summary>A robots.txt request that ends the fetch stores its own time and outcome: 503, with no feed request.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsServerError_StoresRobotsOutcomeAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(503));

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Single(rig.Server.Requests);
        Assert.Equal(rig.Time.GetUtcNow(), state.LastRequestAt);
        Assert.Equal("503", state.LastOutcome);
    }

    private static async Task SeedAsync(FeedRig rig, int requestCount, bool robotsFresh, DateOnly? requestDay = null, double feedFloor = 0)
    {
        RobotsCache? robots = robotsFresh ? new RobotsCache(s_start.AddHours(-1), RobotsStatus.Rules, FakeFeedServer.AllowAll) : null;
        FetchState state = new(
            rig.Host,
            StopReason: null,
            NextFetchAt: s_start,
            CurrentInterval: 10800,
            FeedFloor: feedFloor,
            RequestDay: requestDay ?? new DateOnly(2026, 12, 15),
            RequestCount: requestCount,
            Robots: robots,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal),
            RobotsGoodRead: robots);
        await rig.Store.WriteAsync(state, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
