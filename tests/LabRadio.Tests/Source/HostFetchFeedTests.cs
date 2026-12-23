// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>
/// The fetch etiquette of each feed of the test feed list, against the fake feed server on a fake clock: the Mainichi feed (RSS 1.0,
/// every 180 min), the nippon.com feed (RSS 2.0, every 720 min) and the podcast feed (RSS 2.0, once per programme day). Each podcast
/// fetch must end before the day's preparation start, 06:45 (the 07:00 slot minus the 15 min preparation lead); its next fetch is the
/// next day's preparation start minus the 30 min fetch lead, jittered by 10 % of the lead.
/// </summary>
public sealed class HostFetchFeedTests
{
    private const string InfoUrlKey = "LabRadio:Feed:InfoUrl";
    private const string Robots = FakeFeedServer.RobotsPath;
    private const string RedirectTarget = "/rss2";
    private static readonly DateTimeOffset s_start = FeedRig.Start;
    private static readonly TimeSpan s_slotTime = TimeSpan.FromHours(7);
    private static readonly TimeSpan s_preparationLead = TimeSpan.FromMinutes(15);

    /// <summary>The User-Agent is <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c> on every request.</summary>
    /// <param name="feed">The feed of the test feed list.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi)]
    [InlineData(FeedRig.Nippon)]
    [InlineData(FeedRig.Podcast)]
    public async Task FetchFeedAsync_InfoUrlSet_SendsUserAgentWithCommentAsync(int feed)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[InfoUrlKey] = "https://info.example/radio", feed: feed);

        // Act
        await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.All(rig.Server.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+ \(\+https://info\.example/radio\)$", r.Header("user-agent")));
    }

    /// <summary>
    /// A <c>Retry-After</c> of 600 s holds the host 10 min, keeps the interval, and the next fetch waits the 30 min floor; on the podcast
    /// feed, whose interval is one programme day, the next fetch is the next day's fetch time, 06:12 (1452 min).
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="intervalSeconds">The interval of the feed.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 10800, 30)]
    [InlineData(FeedRig.Nippon, 43200, 30)]
    [InlineData(FeedRig.Podcast, 86400, 1452)]
    public async Task FetchFeedAsync_ShortRetryAfter_WaitsTheFloorAsync(int feed, int intervalSeconds, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(503) with { RetryAfter = "600" });

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddMinutes(nextMinutes), state.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(10), state.BackoffUntil);
        Assert.Equal(intervalSeconds, state.CurrentInterval);
    }

    /// <summary>
    /// A channel <c>ttl</c> above the jittered interval is the next fetch: 240 min over 162, 900 over 648, and on the podcast feed 1800 min
    /// over the next day's fetch time at 1452.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="ttl">The channel <c>ttl</c> in minutes.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 240, 240)]
    [InlineData(FeedRig.Nippon, 900, 900)]
    [InlineData(FeedRig.Podcast, 1800, 1800)]
    public async Task FetchFeedAsync_TtlFloor_RaisesTheNextFetchAsync(int feed, int ttl, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(feed, ttl: ttl));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
    }

    /// <summary>
    /// A <c>syn</c> period above the jittered interval is the next fetch: daily / 8 gives 180 min over 162, daily / 1 gives 1440 over 648,
    /// and on the podcast feed weekly / 4 gives 2520 min over the next day's fetch time at 1452.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="period">The <c>sy:updatePeriod</c>.</param>
    /// <param name="frequency">The <c>sy:updateFrequency</c>.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, "daily", 8, 180)]
    [InlineData(FeedRig.Nippon, "daily", 1, 1440)]
    [InlineData(FeedRig.Podcast, "weekly", 4, 2520)]
    public async Task FetchFeedAsync_SynPeriodFloor_RaisesTheNextFetchAsync(int feed, string period, int frequency, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(feed, period: period, frequency: frequency));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
    }

    /// <summary>
    /// The next fetch is the interval × uniform(0.9, 1.1) after the attempt: the factor 0.9 gives 162 of 180 min and 648 of 720 min. On
    /// the podcast feed the jitter is of the 30 min fetch lead: the draw 0 gives the next day's 06:45 minus 33 min (1452 min), the draw
    /// 0.5 minus 30 min (1455 min).
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="sample">The random draw.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 0.0, 162)]
    [InlineData(FeedRig.Mainichi, 0.5, 180)]
    [InlineData(FeedRig.Nippon, 0.0, 648)]
    [InlineData(FeedRig.Nippon, 0.5, 720)]
    [InlineData(FeedRig.Podcast, 0.0, 1452)]
    [InlineData(FeedRig.Podcast, 0.5, 1455)]
    public async Task FetchFeedAsync_NoTtlNorSyn_WaitsTheJitteredIntervalAsync(int feed, double sample, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(feed));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette(new FixedRandom(sample)));

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(nextMinutes), (await rig.StateAsync()).NextFetchAt);
    }

    /// <summary>
    /// One request at a time per host: a second attempt started while the first request is open sends no request and finds the feed not
    /// due. Limit: the test releases the first request just after it starts the second attempt, so without the lock this test fails only
    /// when the second attempt reads the fetch state before the first attempt writes its result.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi)]
    [InlineData(FeedRig.Nippon)]
    [InlineData(FeedRig.Podcast)]
    public async Task FetchFeedAsync_TwoAttemptsAtOnce_SendsOneRequestAtATimeAsync(int feed)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(path, Fixture(feed) with { Hold = release.Task });
        FetchEtiquette etiquette = rig.Etiquette();
        Task<FeedFetch> first = FetchAsync(rig, etiquette);
        await Task.WhenAny(first, rig.Server.WaitForRequestsAsync(2));

        // Act
        Task<FeedFetch> second = FetchAsync(rig, etiquette);
        release.SetResult();
        FeedFetch firstFetch = await first.ConfigureAwait(true);
        FeedFetch secondFetch = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(1, rig.Server.MaxInFlight);
        Assert.Equal(FeedFetchKind.Fetched, firstFetch.Kind);
        Assert.Equal(FeedFetchKind.NotDue, secondFetch.Kind);
        Assert.Single(rig.Server.RequestsTo(path));
    }

    /// <summary><c>Accept-Encoding: gzip</c> is sent and a gzip body is read.</summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="items">The items of the feed's fixture.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 10)]
    [InlineData(FeedRig.Nippon, 3)]
    [InlineData(FeedRig.Podcast, 1)]
    public async Task FetchFeedAsync_GzipBody_AsksForGzipAndReadsItAsync(int feed, int items)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        rig.Server.Script(path, Fixture(feed) with { Gzip = true });

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Contains("gzip", Assert.Single(rig.Server.RequestsTo(path)).Header("accept-encoding"), StringComparison.Ordinal);
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(items, fetch.Document!.Items.Count);
    }

    /// <summary>
    /// Stored validators are sent as <c>If-None-Match</c> and <c>If-Modified-Since</c>; a 304 changes nothing, and the next fetch is the
    /// jittered interval after it, or on the podcast feed the next day's fetch time.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="nextMinutes">The next fetch after the 304, in minutes after the first next fetch.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 162)]
    [InlineData(FeedRig.Nippon, 648)]
    [InlineData(FeedRig.Podcast, 1440)]
    public async Task FetchFeedAsync_StoredValidators_SendsThemAndA304ChangesNothingAsync(int feed, int nextMinutes)
    {
        // Arrange
        const string ETag = "\"v1\"";
        const string LastModified = "Tue, 15 Dec 2026 05:00:00 GMT";
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        rig.Server.Script(path, Fixture(feed) with { ETag = ETag, LastModified = LastModified }, FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await FetchAsync(rig, etiquette);
        FetchState before = await rig.StateAsync();
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await FetchAsync(rig, etiquette);

        // Assert
        Assert.Null(rig.Server.RequestsTo(path)[0].Header("if-none-match"));
        FeedRequest conditional = rig.Server.RequestsTo(path)[1];
        Assert.Equal(ETag, conditional.Header("if-none-match"));
        Assert.Equal(LastModified, conditional.Header("if-modified-since"));
        Assert.Equal(FeedFetchKind.NotModified, second.Kind);
        Assert.Null(second.Document);
        FetchState after = await rig.StateAsync();
        Assert.Equal(ETag, after.Validators[rig.Feed.Url.ToString()].Etag);
        Assert.Equal(LastModified, after.Validators[rig.Feed.Url.ToString()].LastModified);
        Assert.Equal(before.FeedFloor, after.FeedFloor);
        Assert.Equal(first.NextFetchAt.AddMinutes(nextMinutes), second.NextFetchAt);
    }

    /// <summary>
    /// <c>Retry-After</c> in seconds or as an HTTP date holds the host to its end, capped at 24 h, and keeps the interval; the next fetch
    /// is the end of the hold, or on the podcast feed the next day's fetch time at 1452 min, which is later.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="retryAfter">The <c>Retry-After</c> value.</param>
    /// <param name="backoffMinutes">The end of the hold, in minutes after the start.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    /// <param name="intervalSeconds">The interval of the feed.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, "7200", 120, 120, 10800)]
    [InlineData(FeedRig.Mainichi, "Tue, 15 Dec 2026 09:00:00 GMT", 180, 180, 10800)]
    [InlineData(FeedRig.Mainichi, "172800", 1440, 1440, 10800)]
    [InlineData(FeedRig.Nippon, "7200", 120, 120, 43200)]
    [InlineData(FeedRig.Nippon, "Tue, 15 Dec 2026 09:00:00 GMT", 180, 180, 43200)]
    [InlineData(FeedRig.Nippon, "172800", 1440, 1440, 43200)]
    [InlineData(FeedRig.Podcast, "7200", 120, 1452, 86400)]
    [InlineData(FeedRig.Podcast, "Tue, 15 Dec 2026 09:00:00 GMT", 180, 1452, 86400)]
    [InlineData(FeedRig.Podcast, "172800", 1440, 1452, 86400)]
    public async Task FetchFeedAsync_RetryAfter_HoldsItCappedAsync(int feed, string retryAfter, int backoffMinutes, int nextMinutes, int intervalSeconds)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(503) with { RetryAfter = retryAfter });

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddMinutes(backoffMinutes), state.BackoffUntil);
        Assert.Equal(s_start.AddMinutes(nextMinutes), state.NextFetchAt);
        Assert.Equal(intervalSeconds, state.CurrentInterval);
    }

    /// <summary>
    /// An error without <c>Retry-After</c> doubles the interval up to 24 h; a 200 or a 304 resets it. The podcast feed's interval of one
    /// programme day stays at the cap, and every next fetch is the next day's fetch time: 1452 min after the start, then 1440 min apart.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="waitMinutes">The wait after each of the seven attempts.</param>
    /// <param name="intervalSeconds">The stored interval after each attempt.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, new[] { 360, 720, 1440, 1440, 162, 360, 162 }, new[] { 21600, 43200, 86400, 86400, 10800, 21600, 10800 })]
    [InlineData(FeedRig.Nippon, new[] { 1440, 1440, 1440, 1440, 648, 1440, 648 }, new[] { 86400, 86400, 86400, 86400, 43200, 86400, 43200 })]
    [InlineData(FeedRig.Podcast, new[] { 1452, 1440, 1440, 1440, 1440, 1440, 1440 }, new[] { 86400, 86400, 86400, 86400, 86400, 86400, 86400 })]
    public async Task FetchFeedAsync_ErrorsThenSuccess_DoublesUpTo24HoursThenResetsAsync(int feed, int[] waitMinutes, int[] intervalSeconds)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(500), FeedAnswer.Status(500), FeedAnswer.Status(500), FeedAnswer.Status(500), Fixture(feed), FeedAnswer.Status(500), FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        List<TimeSpan> waits = [];
        List<double> intervals = [];

        // Act
        for (int attempt = 0; attempt < 7; attempt++)
        {
            DateTimeOffset at = rig.Time.GetUtcNow();
            FeedFetch fetch = await FetchAsync(rig, etiquette);
            waits.Add(fetch.NextFetchAt - at);
            intervals.Add((await rig.StateAsync()).CurrentInterval);
            rig.Time.SetUtcNow(fetch.NextFetchAt);
        }

        // Assert
        Assert.Equal(waitMinutes.Select(m => TimeSpan.FromMinutes(m)), waits);
        Assert.Equal(intervalSeconds.Select(s => (double)s), intervals);
    }

    /// <summary>A 403 or 451 stops the source, logs the reason once, and no request is sent after a restart.</summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="status">The status of the feed answer.</param>
    /// <param name="reason">The stored stop reason.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 403, "http_403")]
    [InlineData(FeedRig.Mainichi, 451, "http_451")]
    [InlineData(FeedRig.Nippon, 403, "http_403")]
    [InlineData(FeedRig.Nippon, 451, "http_451")]
    [InlineData(FeedRig.Podcast, 403, "http_403")]
    [InlineData(FeedRig.Podcast, 451, "http_451")]
    public async Task FetchFeedAsync_StopStatus_StopsAndStaysStoppedAfterRestartAsync(int feed, int status, string reason)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(status));
        FeedFetch first = await FetchAsync(rig, rig.Etiquette());
        int requests = rig.Server.Requests.Count;
        int reasonLines = rig.Logs.Messages.Count(m => m.Contains(reason, StringComparison.Ordinal));
        rig.Time.Advance(TimeSpan.FromDays(2));

        // Act
        FeedFetch afterRestart = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Stopped, first.Kind);
        Assert.Equal(1, reasonLines);
        Assert.Equal(reason, (await rig.StateAsync()).StopReason);
        Assert.Equal(FeedFetchKind.Stopped, afterRestart.Kind);
        Assert.Equal(requests, rig.Server.Requests.Count);
    }

    /// <summary>
    /// At most 20 requests to the host in one UTC day, robots.txt and each redirect hop counted: after 18 requests the robots.txt read
    /// and the feed request are sent and the redirect hop is not; the next fetch is the later of the next UTC midnight (1080 min) and the
    /// normal next fetch, the next day's fetch time on the podcast feed (1452 min). On the next UTC day the count starts again.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="nextMinutes">The next fetch after the cap, in minutes after the start.</param>
    /// <param name="nextDayRequests">The requests counted on the next UTC day after its attempt.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 1080, 2)]
    [InlineData(FeedRig.Nippon, 1080, 2)]
    [InlineData(FeedRig.Podcast, 1452, 3)]
    public async Task FetchFeedAsync_TwentyRequestsToday_SendsNoMoreUntilTheNextUtcDayAsync(int feed, int nextMinutes, int nextDayRequests)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        await SeedAsync(rig, requestCount: 18);
        rig.Server.Script(path, FeedAnswer.Redirect(RedirectTarget), FeedAnswer.Redirect(RedirectTarget));
        rig.Server.Script(RedirectTarget, Fixture(feed));
        FetchEtiquette etiquette = rig.Etiquette();

        // Act
        FeedFetch capped = await FetchAsync(rig, etiquette);
        FetchState atTheCap = await rig.StateAsync();
        string[] cappedPaths = [.. rig.Server.Requests.Select(r => r.Path)];
        rig.Time.SetUtcNow(capped.NextFetchAt);
        FeedFetch nextDay = await FetchAsync(rig, etiquette);

        // Assert
        Assert.Equal(FeedFetchKind.Capped, capped.Kind);
        Assert.Equal([Robots, path], cappedPaths);
        Assert.Equal(20, atTheCap.RequestCount);
        Assert.Equal(s_start.AddMinutes(nextMinutes), capped.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(nextMinutes), atTheCap.NextFetchAt);
        Assert.Equal(FeedFetchKind.Fetched, nextDay.Kind);
        FetchState state = await rig.StateAsync();
        Assert.Equal(new DateOnly(2026, 12, 16), state.RequestDay);
        Assert.Equal(nextDayRequests, state.RequestCount);
    }

    /// <summary>robots.txt that disallows the feed path for <c>*</c> or for <c>LabRadio</c> gives no feed request.</summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="robots">The robots.txt body; <c>{path}</c> stands for the feed path.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, "User-agent: *\nDisallow: {path}\n", 162)]
    [InlineData(FeedRig.Mainichi, "User-agent: *\nAllow: /\n\nUser-agent: LabRadio\nDisallow: /\n", 162)]
    [InlineData(FeedRig.Mainichi, "\uFEFFUser-agent: *\nDisallow: /\n", 162)]
    [InlineData(FeedRig.Nippon, "User-agent: *\nDisallow: {path}\n", 648)]
    [InlineData(FeedRig.Nippon, "User-agent: *\nAllow: /\n\nUser-agent: LabRadio\nDisallow: /\n", 648)]
    [InlineData(FeedRig.Nippon, "\uFEFFUser-agent: *\nDisallow: /\n", 648)]
    [InlineData(FeedRig.Podcast, "User-agent: *\nDisallow: {path}\n", 1452)]
    [InlineData(FeedRig.Podcast, "User-agent: *\nAllow: /\n\nUser-agent: LabRadio\nDisallow: /\n", 1452)]
    [InlineData(FeedRig.Podcast, "\uFEFFUser-agent: *\nDisallow: /\n", 1452)]
    public async Task FetchFeedAsync_RobotsDisallows_SendsNoFeedRequestAsync(int feed, string robots, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(Robots, FeedAnswer.Text(robots.Replace("{path}", rig.Feed.Url.AbsolutePath, StringComparison.Ordinal)));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
    }

    /// <summary>
    /// The feed request waits the <c>Crawl-delay</c> of the rules after the robots.txt request, capped at 24 h: the new read and the
    /// spacing are stored before the wait; one second before its end no feed request is sent; the spacing after the feed request is stored.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="crawlDelay">The <c>Crawl-delay</c> value.</param>
    /// <param name="expectedSeconds">The wait in seconds.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, "10", 10)]
    [InlineData(FeedRig.Mainichi, "172800", 86400)]
    [InlineData(FeedRig.Nippon, "10", 10)]
    [InlineData(FeedRig.Nippon, "172800", 86400)]
    [InlineData(FeedRig.Podcast, "10", 10)]
    public async Task FetchFeedAsync_RobotsCrawlDelay_SpacesTheRequestsAsync(int feed, string crawlDelay, int expectedSeconds)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        string body = "User-agent: *\nCrawl-delay: " + crawlDelay + "\nAllow: /\n";
        rig.Server.Script(Robots, FeedAnswer.Text(body));
        Task<FeedFetch> attempt = FetchAsync(rig, rig.Etiquette());
        await Task.WhenAny(attempt, rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(expectedSeconds), TestContext.Current.CancellationToken));

        // Act
        FetchState duringTheWait = await rig.StateAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(expectedSeconds - 1));
        int feedRequestsBeforeTheDelay = rig.Server.RequestsTo(path).Count;
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        FeedFetch fetch = await attempt.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new RobotsCache(s_start, RobotsStatus.Rules, body), duringTheWait.RobotsGoodRead);
        Assert.Equal(s_start.AddSeconds(expectedSeconds), duringTheWait.NextRequestAt);
        Assert.Equal(0, feedRequestsBeforeTheDelay);
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, path], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start.AddSeconds(2 * expectedSeconds), (await rig.StateAsync()).NextRequestAt);
    }

    /// <summary>
    /// On the podcast feed a <c>Crawl-delay</c> of 2 days, capped at 24 h, would send the feed request after the preparation start: it is
    /// not sent and not waited for; the attempt is not due, and the next fetch is the next day's fetch time (1452 min). The attempt ends
    /// with no 24 h spacing timer.
    /// </summary>
    [Fact]
    public async Task FetchFeedAsync_PodcastCrawlDelayPastThePreparationStart_SendsNoFeedRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nCrawl-delay: 172800\nAllow: /\n"));

        // Act
        Task<FeedFetch> attempt = FetchAsync(rig, rig.Etiquette());
        await Task.WhenAny(attempt, rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(86400), TestContext.Current.CancellationToken));

        // Assert
        Assert.True(attempt.IsCompleted, "The attempt waits for the Crawl-delay spacing.");
        FeedFetch fetch = await attempt.ConfigureAwait(true);
        Assert.Equal(FeedFetchKind.NotDue, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start, rig.Time.GetUtcNow());
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddSeconds(86400), state.NextRequestAt);
        Assert.Equal(s_start.AddMinutes(1452), fetch.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(1452), state.NextFetchAt);
    }

    /// <summary>
    /// With the next programme day's preparation start as input, 2027-03-14 10:45 UTC after a spring-forward night (the day's own
    /// preparation start is 11:45 UTC), the podcast feed's next fetch is that start minus the 30 min fetch lead with the draw 0.5:
    /// 10:15 UTC, 23 h after the fetch at 11:15 UTC.
    /// </summary>
    [Fact]
    public async Task FetchFeedAsync_PodcastAcrossSpringForward_NextFetchIs23HoursLaterAsync()
    {
        // Arrange
        DateTimeOffset fetchAt = new(2027, 3, 13, 11, 15, 0, TimeSpan.Zero);
        DateTimeOffset preparationStart = new(2027, 3, 13, 11, 45, 0, TimeSpan.Zero);
        DateTimeOffset nextPreparationStart = new(2027, 3, 14, 10, 45, 0, TimeSpan.Zero);
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(FeedRig.Podcast));
        rig.Time.SetUtcNow(fetchAt);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0.5)).FetchFeedAsync(rig.Feed, preparationStart, nextPreparationStart, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(fetchAt + TimeSpan.FromHours(23), fetch.NextFetchAt);
    }

    /// <summary>The news-feed call refuses the podcast feed, which needs the next programme day's preparation start; no request is sent.</summary>
    [Fact]
    public async Task FetchFeedAsync_PodcastWithoutTheNextPreparationStart_ThrowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        FetchEtiquette etiquette = rig.Etiquette();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken));
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>The podcast-feed call refuses a news feed, which has its own interval and no programme day; no request is sent.</summary>
    [Fact]
    public async Task FetchFeedAsync_NewsFeedWithANextPreparationStart_ThrowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FetchEtiquette etiquette = rig.Etiquette();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => etiquette.FetchFeedAsync(rig.Feed, FeedRig.Start, FeedRig.Start.AddDays(1), TestContext.Current.CancellationToken));
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>
    /// One attempt of the rig's feed, bounded as its caller bounds it: none for a news feed; for the podcast feed the day's preparation
    /// start, with the next day's preparation start one day later in the UTC programme zone of the rig.
    /// </summary>
    private static Task<FeedFetch> FetchAsync(FeedRig rig, FetchEtiquette etiquette) =>
        rig.Feed.Role == FeedRole.Podcast
            ? etiquette.FetchFeedAsync(rig.Feed, EndBy(rig), EndBy(rig).AddDays(1), TestContext.Current.CancellationToken)
            : etiquette.FetchFeedAsync(rig.Feed, EndBy(rig), TestContext.Current.CancellationToken);

    /// <summary>No bound for a news feed; for the podcast feed the next preparation start (the UTC slot minus the preparation lead).</summary>
    private static DateTimeOffset EndBy(FeedRig rig)
    {
        if (rig.Feed.Role != FeedRole.Podcast)
        {
            return DateTimeOffset.MaxValue;
        }

        DateTimeOffset now = rig.Time.GetUtcNow();
        DateTimeOffset today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero) + s_slotTime - s_preparationLead;
        return now < today ? today : today.AddDays(1);
    }

    /// <summary>The fixture of the feed, as the server sends it by default.</summary>
    private static FeedAnswer Fixture(int feed) => feed switch
    {
        FeedRig.Mainichi => FeedAnswer.Feed(),
        FeedRig.Nippon => new FeedAnswer(Body: FakeFeedServer.Fixture(FakeFeedServer.NipponFixture)),
        _ => new FeedAnswer(Body: FakeFeedServer.Fixture(FakeFeedServer.PodcastFixture)),
    };

    /// <summary>A one-item body in the feed's format, RSS 1.0 for the Mainichi feed and RSS 2.0 for the others.</summary>
    private static FeedAnswer Body(int feed, int? ttl = null, string? period = null, int? frequency = null) =>
        FeedAnswer.Text(feed == FeedRig.Mainichi ? FeedBodies.Rdf(ttl, period, frequency) : FeedBodies.Rss(ttl, period, frequency));

    /// <summary>Writes a state with a count of today's requests and no robots.txt read.</summary>
    private static Task SeedAsync(FeedRig rig, int requestCount)
    {
        FetchState state = new(
            rig.Host,
            StopReason: null,
            NextFetchAt: s_start,
            CurrentInterval: (rig.Feed.Interval ?? FeedDefinition.PodcastInterval).TotalSeconds,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: requestCount,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        return rig.Store.WriteAsync(state, TestContext.Current.CancellationToken);
    }
}
