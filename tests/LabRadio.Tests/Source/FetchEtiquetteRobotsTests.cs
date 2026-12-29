// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>The robots.txt replies of the feed host on a fake clock: the reply classes, the server-error pause, the stored rules, the stop, the hold and the crawl delay.</summary>
public sealed class FetchEtiquetteRobotsTests
{
    private const string Feed = "/rss";
    private const string Robots = "/robots.txt";
    private const string RedirectHop = "/r1";
    private const string DisallowAll = "User-agent: *\nDisallow: /\n";
    private const string StoredRules = "User-agent: *\nDisallow: /private\n";
    private const string RedirectLimitKey = "LabRadio:Feed:RedirectLimit";
    private const string MaxBodyBytesKey = "LabRadio:Feed:MaxBodyBytes";
    private const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";
    private const int MaxBodyBytes = 524288;
    private static readonly DateTimeOffset s_start = FeedRig.Start;

    /// <summary>A 404 means no robots.txt: the feed is fetched, the 404 is the new good read and the failure time is cleared.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots404_FetchesWithNoRestrictionsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, new RobotsCache(s_start.AddDays(-2), RobotsStatus.Rules, DisallowAll), failedAt: s_start.AddHours(-1));
        rig.Server.Script(Robots, FeedAnswer.Status(404));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        RobotsCache read = new(s_start, RobotsStatus.Unavailable, null);
        Assert.Equal(read, state.RobotsGoodRead);
        Assert.Equal(read, state.Robots);
        Assert.Null(state.RobotsFailedAt);
    }

    /// <summary>A 429 starts the 12 h pause: up to its last minute each attempt sends robots.txt alone, with a good read stored, and the failure time stays the first one.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots429WithinThePause_SendsOnlyRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Status(429), FeedAnswer.Status(429));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(12).AddMinutes(-1));

        // Act
        FeedFetch second = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, first.Kind);
        Assert.Equal(FeedFetchKind.Disallowed, second.Kind);
        Assert.Equal([Robots, Robots], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start, state.RobotsFailedAt);
        Assert.Equal(goodRead, state.RobotsGoodRead);
        Assert.Equal(new RobotsCache(s_start.AddHours(12).AddMinutes(-1), RobotsStatus.Unreachable, null), state.Robots);
    }

    /// <summary>A 503 starts the 12 h pause: up to its last minute each attempt sends robots.txt alone, with a good read stored.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots5xxWithinThePause_SendsOnlyRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Status(503), FeedAnswer.Status(503));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(12).AddMinutes(-1));

        // Act
        FeedFetch second = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, first.Kind);
        Assert.Equal(FeedFetchKind.Disallowed, second.Kind);
        Assert.Equal([Robots, Robots], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start, state.RobotsFailedAt);
        Assert.Equal(goodRead, state.RobotsGoodRead);
    }

    /// <summary>
    /// A 503 after the 12 h pause, with a good read of 30 days or less, fetches the feed under the stored rules and logs one warning
    /// that names the time of the good read and asks for a review of the source.
    /// </summary>
    /// <param name="goodReadAgeDays">The age of the good read in days.</param>
    /// <param name="goodReadAt">The time of the good read as the warning prints it.</param>
    [Theory]
    [InlineData(1, "2026-12-14T06:00:00.0000000+00:00")]
    [InlineData(30, "2026-11-15T06:00:00.0000000+00:00")]
    public async Task FetchNewsFeedAsync_Robots5xxAfterThePauseWithRecentGoodRead_FetchesUnderStoredRulesAndAsksForReviewAsync(int goodReadAgeDays, string goodReadAt)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        RobotsCache goodRead = new(s_start.AddDays(-goodReadAgeDays), RobotsStatus.Rules, StoredRules);
        await SeedAsync(rig, goodRead, failedAt: s_start.AddHours(-12));
        rig.Server.Script(Robots, FeedAnswer.Status(503));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.Single(rig.Logs.Messages, m => m.Contains(goodReadAt, StringComparison.Ordinal) && m.Contains("review", StringComparison.Ordinal));
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddHours(-12), state.RobotsFailedAt);
        Assert.Equal(goodRead, state.RobotsGoodRead);
    }

    /// <summary>A 503 after the 12 h pause with a good read older than 30 days, or with none, sends robots.txt alone and logs no review warning.</summary>
    /// <param name="goodReadAgeHours">The age of the good read in hours, or null for none.</param>
    [Theory]
    [InlineData(721)]
    [InlineData(null)]
    public async Task FetchNewsFeedAsync_Robots5xxAfterThePauseWithoutRecentGoodRead_SendsOnlyRobotsAsync(int? goodReadAgeHours)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        RobotsCache? goodRead = goodReadAgeHours is { } hours ? new RobotsCache(s_start.AddHours(-hours), RobotsStatus.Rules, FakeFeedServer.AllowAll) : null;
        await SeedAsync(rig, goodRead, failedAt: s_start.AddHours(-12));
        rig.Server.Script(Robots, FeedAnswer.Status(503));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.DoesNotContain(rig.Logs.Messages, m => m.Contains("review", StringComparison.Ordinal));
    }

    /// <summary>A network error on robots.txt sends robots.txt alone although a good read is stored; the good read stays and no failure time starts.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsNetworkError_SendsOnlyRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        rig.Server.Script(Robots, new FeedAnswer(Abort: true));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(goodRead, state.RobotsGoodRead);
        Assert.Null(state.RobotsFailedAt);
        Assert.Equal(new RobotsCache(s_start, RobotsStatus.Unreachable, null), state.Robots);
    }

    /// <summary>A robots.txt request that ends at the request timeout sends robots.txt alone although a good read is stored; the good read stays.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsTimeout_SendsOnlyRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RequestTimeoutKey] = "00:00:20");
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Robots, FeedAnswer.Text(FakeFeedServer.AllowAll) with { Hold = release.Task });
        Task<FeedFetch> attempt = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(1);

        // Act
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20));
        FeedFetch fetch = await attempt.WaitAsync(TestContext.Current.CancellationToken);
        release.SetResult();

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(goodRead, state.RobotsGoodRead);
        Assert.Null(state.RobotsFailedAt);
    }

    /// <summary>
    /// The failure time and the good read survive restarts: 9 h after the first 503 a new instance still sends robots.txt alone, and at
    /// 12 h a new instance fetches under the good read.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RestartAfterServerError_KeepsTheFailureTimeAndTheGoodReadAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedFetch good = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, FeedAnswer.Status(503), FeedAnswer.Status(503), FeedAnswer.Status(503));
        rig.Time.SetUtcNow(s_start.AddHours(24));
        FeedFetch failed = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(33));

        // Act
        FeedFetch paused = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(36));
        FeedFetch stored = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, good.Kind);
        Assert.Equal(FeedFetchKind.Disallowed, failed.Kind);
        Assert.Equal(FeedFetchKind.Disallowed, paused.Kind);
        Assert.Equal(FeedFetchKind.Fetched, stored.Kind);
        Assert.Equal([Robots, Feed, Robots, Robots, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddHours(24), state.RobotsFailedAt);
        Assert.Equal(new RobotsCache(s_start, RobotsStatus.Rules, FakeFeedServer.AllowAll), state.RobotsGoodRead);
    }

    /// <summary>A 403 on robots.txt stops the source: no feed request, and none after a restart two days later.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots403_StopsTheSourceAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(403));
        FeedFetch first = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromDays(2));

        // Act
        FeedFetch afterRestart = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Stopped, first.Kind);
        Assert.Equal(FeedFetchKind.Stopped, afterRestart.Kind);
        Assert.Equal("http_403", (await rig.StateAsync()).StopReason);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>A 451 on robots.txt stops the source: no feed request, and none after a restart two days later.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots451_StopsTheSourceAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(451));
        FeedFetch first = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromDays(2));

        // Act
        FeedFetch afterRestart = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Stopped, first.Kind);
        Assert.Equal(FeedFetchKind.Stopped, afterRestart.Kind);
        Assert.Equal("http_451", (await rig.StateAsync()).StopReason);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// A 429 with a <c>Retry-After</c> of 18 h, which ends after the 12 h pause, sends no request before its end, robots.txt included:
    /// one minute before it the feed is not due; at its end robots.txt is read again.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots429WithRetryAfterPastThePause_SendsNothingBeforeItsEndAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, new RobotsCache(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll), failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "64800" });
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch held = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(18).AddMinutes(-1));

        // Act
        FeedFetch early = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        int requestsBeforeTheEnd = rig.Server.Requests.Count;
        rig.Time.SetUtcNow(s_start.AddHours(18));
        FeedFetch atTheEnd = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, held.Kind);
        Assert.Equal(s_start.AddHours(18), held.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotDue, early.Kind);
        Assert.Equal(1, requestsBeforeTheEnd);
        Assert.Equal(FeedFetchKind.Fetched, atTheEnd.Kind);
        Assert.Equal([Robots, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// A robots.txt 429 with a <c>Retry-After</c> of 10 min, shorter than the feed's interval, does not bring the next fetch of a news feed
    /// forward: it comes after the interval of 3 h less its jitter.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsHoldShorterThanTheInterval_KeepsTheIntervalAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "600" });

        // Act
        FeedFetch held = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, held.Kind);
        Assert.Equal(s_start.AddMinutes(162), held.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(162), rig.Entry(await rig.StateAsync()).NextFetchAt);
    }

    /// <summary>
    /// A robots.txt 200 with a <c>Retry-After</c> of 3 h and a <c>Crawl-delay</c> of 24 h holds the feed; the attempt at the end of the
    /// hold still waits the <c>Crawl-delay</c> from the robots.txt request: one second before its end no feed request is sent.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsHoldShorterThanCrawlDelay_SpacesTheFeedRequestFromRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        const string Body = "User-agent: *\nCrawl-delay: 86400\nAllow: /\n";
        rig.Server.Script(Robots, FeedAnswer.Text(Body) with { RetryAfter = "10800" });
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch held = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(3));
        Task<FeedFetch> attempt = etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        Task spacing = rig.Time.WaitForTimerAsync(TimeSpan.FromHours(21), TestContext.Current.CancellationToken);

        // Act
        Task first = await Task.WhenAny(attempt, spacing);
        rig.Time.Advance(TimeSpan.FromHours(21) - TimeSpan.FromSeconds(1));
        int feedRequestsBeforeTheDelay = rig.Server.RequestsTo(Feed).Count;
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        FeedFetch fetch = await attempt.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, held.Kind);
        Assert.Equal(s_start.AddHours(3), held.NextFetchAt);
        Assert.Same(spacing, first);
        Assert.Equal(0, feedRequestsBeforeTheDelay);
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// A robots.txt request that waits 3 h for the spacing of the last request gets a 429 with a <c>Retry-After</c> of 10 h: the failure
    /// time and the hold count from the reply, not from the start of the attempt.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsReplyAfterTheSpacingWait_CountsTheHoldFromTheReplyAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, new RobotsCache(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll), failedAt: null, nextRequestAt: s_start.AddHours(3));
        rig.Server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "36000" });
        Task<FeedFetch> attempt = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(3), TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromHours(3));
        FeedFetch fetch = await attempt.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal(s_start.AddHours(13), fetch.NextFetchAt);
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddHours(13), rig.Entry(state).NextFetchAt);
        Assert.Equal(s_start.AddHours(3), state.RobotsFailedAt);
    }

    /// <summary>A robots.txt redirect to another host, or one over the redirect limit, sends robots.txt alone although a good read is stored; the good read stays.</summary>
    /// <param name="otherHost">True for a redirect to another host, false for one over a limit of 0.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchNewsFeedAsync_RobotsRedirectOffTheHostOrOverTheLimit_SendsOnlyRobotsAsync(bool otherHost)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RedirectLimitKey] = otherHost ? "5" : "0");
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        string target = otherHost ? new UriBuilder(rig.Server.FeedUrl) { Host = "localhost", Path = Robots }.Uri.ToString() : RedirectHop;
        rig.Server.Script(Robots, FeedAnswer.Redirect(target));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(goodRead, (await rig.StateAsync()).RobotsGoodRead);
    }

    /// <summary>A read of robots.txt that fails with a 503 is followed by the <c>Crawl-delay</c> of the stored rules: the next request to the host waits 10 s.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsServerErrorWithStoredCrawlDelay_KeepsTheSpacingAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, new RobotsCache(s_start.AddDays(-2), RobotsStatus.Rules, "User-agent: *\nCrawl-delay: 10\nAllow: /\n"), failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Status(503));

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start.AddSeconds(10), (await rig.StateAsync()).NextRequestAt);
    }

    /// <summary>A 204 with an empty body is a read with no restrictions: the feed is fetched although the stored read disallowed it.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Robots204EmptyBody_FetchesWithNoRestrictionsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, new RobotsCache(s_start.AddDays(-2), RobotsStatus.Rules, DisallowAll), failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Status(204));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(new RobotsCache(s_start, RobotsStatus.Rules, string.Empty), (await rig.StateAsync()).RobotsGoodRead);
    }

    /// <summary>A robots.txt body over the size cap sends robots.txt alone although a good read is stored; the good read stays.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsBodyOverTheCap_SendsOnlyRobotsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[MaxBodyBytesKey] = "524288");
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);
        rig.Server.Script(Robots, FeedAnswer.Text(FakeFeedServer.AllowAll + "#" + new string('x', MaxBodyBytes)));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(goodRead, (await rig.StateAsync()).RobotsGoodRead);
    }

    /// <summary>A robots.txt reply with a status that the rules do not name (100) sends no feed request although a good read is stored; the good read stays.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsInformationalStatus_SendsNoFeedRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(handler: () => new InformationalRobotsHandler());
        RobotsCache goodRead = new(s_start.AddDays(-2), RobotsStatus.Rules, FakeFeedServer.AllowAll);
        await SeedAsync(rig, goodRead, failedAt: null);

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Empty(rig.Server.Requests);
        FetchState state = await rig.StateAsync();
        Assert.Equal(goodRead, state.RobotsGoodRead);
        Assert.Equal(1, state.RequestCount);
    }

    private static Task SeedAsync(FeedRig rig, RobotsCache? goodRead, DateTimeOffset? failedAt, DateTimeOffset? nextRequestAt = null)
    {
        FetchState state = new(
            rig.Host,
            StopReason: null,
            NextFetchAt: s_start,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 0,
            Robots: goodRead,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal),
            RobotsGoodRead: goodRead,
            RobotsFailedAt: failedAt,
            NextRequestAt: nextRequestAt);
        return rig.Store.WriteAsync(state, TestContext.Current.CancellationToken);
    }

    /// <summary>Answers each robots.txt request with a 100 and passes every other request to the server.</summary>
    private sealed class InformationalRobotsHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri?.AbsolutePath == Robots
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Continue))
                : base.SendAsync(request, cancellationToken);
    }
}
