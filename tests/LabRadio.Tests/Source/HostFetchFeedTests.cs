// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>
/// The fetch etiquette of each feed of the test feed list, against the fake feed server on a fake clock: the Mainichi feed (RSS 1.0,
/// every 180 min), the nippon.com feed (RSS 2.0, every 720 min) and the podcast feed (RSS 2.0, once for a block). Each podcast
/// fetch must end before the day's preparation start, 06:45 (the 07:00 slot minus the 15 min preparation lead); its next fetch is the
/// next day's preparation start minus the 30 min fetch lead, jittered by 10 % of the lead.
/// </summary>
public sealed class HostFetchFeedTests
{
    private const string InfoUrlKey = "LabRadio:Feed:InfoUrl";
    private const string Robots = "/robots.txt";
    private const string RedirectTarget = "/rss2";
    private const string SecondPath = "/second";

    /// <summary>The minutes after the start at which both feeds of a host are asked for, on two programme days.</summary>
    private static readonly int[] s_visits = [12, 23, 1452, 1463];
    private static readonly DateTimeOffset s_start = FeedRig.Start;
    private static readonly TimeSpan s_slotTime = TimeSpan.FromHours(7);
    private static readonly TimeSpan s_preparationLead = TimeSpan.FromMinutes(15);

    /// <summary>The User-Agent is <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c> on every request.</summary>
    /// <param name="feed">The feed of the test feed list.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi)]
    [InlineData(FeedRig.Nippon)]
    [InlineData(FeedRig.Podcast)]
    public async Task FetchFeed_InfoUrlSet_SendsUserAgentWithCommentAsync(int feed)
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
    public async Task FetchFeed_ShortRetryAfter_WaitsTheFloorAsync(int feed, int intervalSeconds, int nextMinutes)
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
        Assert.Equal(s_start.AddMinutes(nextMinutes), rig.Entry(state).NextFetchAt);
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
    public async Task FetchFeed_TtlFloor_RaisesTheNextFetchAsync(int feed, int ttl, int nextMinutes)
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
    public async Task FetchFeed_SynPeriodFloor_RaisesTheNextFetchAsync(int feed, string period, int frequency, int nextMinutes)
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
    public async Task FetchFeed_NoTtlNorSyn_WaitsTheJitteredIntervalAsync(int feed, double sample, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(feed));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette(new FixedRandom(sample)));

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(nextMinutes), fetch.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(nextMinutes), rig.Entry(await rig.StateAsync()).NextFetchAt);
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
    public async Task FetchFeed_TwoAttemptsAtOnce_SendsOneRequestAtATimeAsync(int feed)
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
    public async Task FetchFeed_GzipBody_AsksForGzipAndReadsItAsync(int feed, int items)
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
    [Skill("read_feeds", typeof(FetchEtiquette))]
    [InlineData(FeedRig.Mainichi, 162)]
    [InlineData(FeedRig.Nippon, 648)]
    [InlineData(FeedRig.Podcast, 1440)]
    public async Task FetchFeed_StoredValidators_SendsThemAndA304ChangesNothingAsync(int feed, int nextMinutes)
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
        Assert.Equal(rig.Entry(before).FeedFloor, rig.Entry(after).FeedFloor);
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
    public async Task FetchFeed_RetryAfter_HoldsItCappedAsync(int feed, string retryAfter, int backoffMinutes, int nextMinutes, int intervalSeconds)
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
        Assert.Equal(s_start.AddMinutes(nextMinutes), rig.Entry(state).NextFetchAt);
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
    public async Task FetchFeed_ErrorsThenSuccess_DoublesUpTo24HoursThenResetsAsync(int feed, int[] waitMinutes, int[] intervalSeconds)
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
    public async Task FetchFeed_StopStatus_StopsAndStaysStoppedAfterRestartAsync(int feed, int status, string reason)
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
    public async Task FetchFeed_TwentyRequestsToday_SendsNoMoreUntilTheNextUtcDayAsync(int feed, int nextMinutes, int nextDayRequests)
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
        Assert.Equal(s_start.AddMinutes(nextMinutes), rig.Entry(atTheCap).NextFetchAt);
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
    public async Task FetchFeed_RobotsDisallows_SendsNoFeedRequestAsync(int feed, string robots, int nextMinutes)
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
    /// A feed that redirects on its own host first to an allowed path and then to one whose query robots.txt disallows: the first redirect
    /// is followed, the second gets no request. The feed waits as after a disallowed feed path: its normal next fetch, with no backoff
    /// of the host. The log names the feed and not the path.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="nextMinutes">The next fetch, in minutes after the start.</param>
    /// <param name="intervalSeconds">The interval of the feed.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 162, 10800)]
    [InlineData(FeedRig.Nippon, 648, 43200)]
    [InlineData(FeedRig.Podcast, 1452, 86400)]
    public async Task FetchFeed_RedirectToADisallowedPath_SendsNoRequestThereAsync(int feed, int nextMinutes, int intervalSeconds)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        string path = rig.Feed.Url.AbsolutePath;
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nDisallow: " + RedirectTarget + "?\n"));
        rig.Server.Script(path, FeedAnswer.Redirect(SecondPath));
        rig.Server.Script(SecondPath, FeedAnswer.Redirect(RedirectTarget + "?full=1"));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal([Robots, path, SecondPath], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal((FeedFetchKind.Disallowed, s_start.AddMinutes(nextMinutes)), (fetch.Kind, fetch.NextFetchAt));
        FetchState state = await rig.StateAsync();
        Assert.Equal((s_start.AddMinutes(nextMinutes), "302"), (rig.Entry(state).NextFetchAt, rig.Entry(state).LastOutcome));
        Assert.Equal((intervalSeconds, null, 3), (state.CurrentInterval, state.BackoffUntil, state.RequestCount));
        Assert.Contains(rig.Feed.Id, Assert.Single(rig.Logs.Messages, m => m.StartsWith("robots.txt does not allow", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Logs.Messages, m => m.Contains(RedirectTarget, StringComparison.Ordinal));
    }

    /// <summary>
    /// The normal next fetch after a redirect to a disallowed path counts from the refusal, not from the start of the attempt: with a
    /// <c>Crawl-delay</c> of 1 h before the feed request it is 162 min after that hour.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RedirectToADisallowedPathAfterACrawlDelay_CountsFromTheRefusalAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nCrawl-delay: 3600\nDisallow: " + RedirectTarget + "\n"));
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Redirect(RedirectTarget));
        Task<FeedFetch> attempt = FetchAsync(rig, rig.Etiquette());
        await Task.WhenAny(attempt, rig.Time.WaitForTimerAsync(TimeSpan.FromHours(1), TestContext.Current.CancellationToken));

        // Act
        rig.Time.Advance(TimeSpan.FromHours(1));
        FeedFetch fetch = await attempt.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal((FeedFetchKind.Disallowed, s_start.AddMinutes(60 + 162)), (fetch.Kind, fetch.NextFetchAt));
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
    public async Task FetchFeed_RobotsCrawlDelay_SpacesTheRequestsAsync(int feed, string crawlDelay, int expectedSeconds)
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
    public async Task FetchPodcastFeedAsync_PodcastCrawlDelayPastThePreparationStart_SendsNoFeedRequestAsync()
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
        Assert.Equal(s_start.AddMinutes(1452), rig.Entry(state).NextFetchAt);
    }

    /// <summary>
    /// With the next programme day's preparation start as input, 2027-03-14 10:45 UTC after a spring-forward night (the day's own
    /// preparation start is 11:45 UTC), the podcast feed's next fetch is that start minus the 30 min fetch lead with the draw 0.5:
    /// 10:15 UTC, 23 h after the fetch at 11:15 UTC.
    /// </summary>
    [Fact]
    public async Task FetchPodcastFeedAsync_PodcastAcrossSpringForward_NextFetchIs23HoursLaterAsync()
    {
        // Arrange
        DateTimeOffset fetchAt = new(2027, 3, 13, 11, 15, 0, TimeSpan.Zero);
        DateTimeOffset preparationStart = new(2027, 3, 13, 11, 45, 0, TimeSpan.Zero);
        DateTimeOffset nextPreparationStart = new(2027, 3, 14, 10, 45, 0, TimeSpan.Zero);
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, Body(FeedRig.Podcast));
        rig.Time.SetUtcNow(fetchAt);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0.5)).FetchPodcastFeedAsync(rig.Feed, "2027-03-13T0700", preparationStart, nextPreparationStart, isAfterRobotsHold: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(fetchAt + TimeSpan.FromHours(23), fetch.NextFetchAt);
    }

    /// <summary>The news-feed call refuses the podcast feed, which needs the next programme day's preparation start; no request is sent.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_PodcastFeed_ThrowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        FetchEtiquette etiquette = rig.Etiquette();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken));
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>The podcast-feed call refuses a news feed, which has its own interval and no programme day; no request is sent.</summary>
    [Fact]
    public async Task FetchPodcastFeedAsync_NewsFeed_ThrowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FetchEtiquette etiquette = rig.Etiquette();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => etiquette.FetchPodcastFeedAsync(rig.Feed, "2026-12-15T0700", FeedRig.Start, FeedRig.Start.AddDays(1), isAfterRobotsHold: false, TestContext.Current.CancellationToken));
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>
    /// Two podcast feeds on one host are each fetched once on each of two programme days, at their own times and with their own
    /// validators; robots.txt is read once a day for both, and each fetch keeps the id of its block.
    /// </summary>
    [Fact]
    public async Task FetchFeed_TwoPodcastsOnOneHost_EachOnceADayAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        FeedDefinition second = Second(rig) with { FetchLead = TimeSpan.FromMinutes(20) };
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        FeedAnswer own = Body(FeedRig.Podcast);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, own with { ETag = "\"first\"" }, own);
        rig.Server.Script(SecondPath, own with { ETag = "\"second\"" }, own);
        List<(TimeSpan At, string Path)> sent = [];

        // Act
        foreach (int minutes in s_visits)
        {
            rig.Time.SetUtcNow(s_start.AddMinutes(minutes));
            foreach (FeedDefinition feed in new[] { rig.Feed, second })
            {
                int before = rig.Server.Requests.Count;
                await FetchAsync(rig, registry.For(rig.Host), feed);
                sent.AddRange(rig.Server.Requests.Skip(before).Select(r => (rig.Time.GetUtcNow() - s_start, r.Path)));
            }
        }

        // Assert
        TimeSpan[] times = [TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(1452), TimeSpan.FromMinutes(1452), TimeSpan.FromMinutes(1463)];
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath, SecondPath, Robots, rig.Feed.Url.AbsolutePath, SecondPath], sent.Select(s => s.Path));
        Assert.Equal(times, sent.Select(s => s.At));
        Assert.Equal("\"first\"", rig.Server.RequestsTo(rig.Feed.Url.AbsolutePath)[1].Header("if-none-match"));
        Assert.Equal("\"second\"", rig.Server.RequestsTo(SecondPath)[1].Header("if-none-match"));
        FetchState state = await rig.StateAsync();
        Assert.Equal(
            [("2026-12-16T0700", s_start.AddMinutes(1452), "200"), ("2026-12-16T0700", s_start.AddMinutes(1463), "200")],
            new[] { rig.Feed, second }.Select(f => state.Feeds![f.Url.AbsoluteUri]).Select(e => (e.LastFetchFor!, e.LastRequestAt!.Value, e.LastOutcome!)));
    }

    /// <summary>
    /// Never two requests at once on a host with two feeds: the open request of one holds the only slot of the request gate that the other
    /// one takes, so the fetch of the other, started meanwhile, sends its request after that one ended.
    /// </summary>
    [Fact]
    public async Task FetchFeed_TwoFeedsOnOneHostAtOnce_SendsOneRequestAtATimeAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Feed() with { Hold = release.Task });
        rig.Server.Script(SecondPath, FeedAnswer.Feed());
        Task<FeedFetch> open = FetchAsync(rig, registry.For(rig.Host));
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        int freeSlots = HostFetchEnclosureTests.GateSlots(registry.For(second.Url.Host));
        Task<FeedFetch> other = FetchAsync(rig, registry.For(second.Url.Host), second);
        release.SetResult();
        FeedFetch[] fetches = [await open.ConfigureAwait(true), await other.ConfigureAwait(true)];

        // Assert
        Assert.Equal(0, freeSlots);
        Assert.Equal(1, rig.Server.MaxInFlight);
        Assert.All(fetches, f => Assert.Equal(FeedFetchKind.Fetched, f.Kind));
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath, SecondPath], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>The feeds of a host share its daily cap: after 18 requests robots.txt and one feed are sent, and the other feed is not.</summary>
    [Fact]
    public async Task FetchFeed_TwoFeedsOnOneHostAtTheCap_ShareTheCapAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        await SeedAsync(rig, requestCount: 18);

        // Act
        FeedFetch first = await FetchAsync(rig, registry.For(rig.Host));
        FeedFetch capped = await FetchAsync(rig, registry.For(rig.Host), second);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, first.Kind);
        Assert.Equal(FeedFetchKind.Capped, capped.Kind);
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(20, (await rig.StateAsync()).RequestCount);
    }

    /// <summary>
    /// A feed that is gone (404 or 410) waits alone: the doubled interval, or on a podcast feed the next programme day. The host is not
    /// held, its backoff stays at its start, and the other feed of the host is fetched at once.
    /// </summary>
    /// <param name="feed">The feed of the test feed list.</param>
    /// <param name="status">The answer of the feed.</param>
    /// <param name="nextMinutes">The next fetch of the feed, in minutes after the start.</param>
    /// <param name="backoffSeconds">The backoff of the host, still at its start.</param>
    [Theory]
    [InlineData(FeedRig.Mainichi, 404, 360, 10800)]
    [InlineData(FeedRig.Mainichi, 410, 360, 10800)]
    [InlineData(FeedRig.Podcast, 404, 1452, 86400)]
    public async Task FetchFeed_OneFeedOfTheHostGone_HoldsOnlyThatFeedAsync(int feed, int status, int nextMinutes, int backoffSeconds)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: feed);
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(status));
        rig.Server.Script(SecondPath, Body(feed));

        // Act
        FeedFetch gone = await FetchAsync(rig, registry.For(rig.Host));
        FetchState afterGone = await rig.StateAsync();
        FeedFetch other = await FetchAsync(rig, registry.For(rig.Host), second);
        FeedFetch again = await FetchAsync(rig, registry.For(rig.Host));

        // Assert
        Assert.Equal((FeedFetchKind.Failed, s_start.AddMinutes(nextMinutes)), (gone.Kind, gone.NextFetchAt));
        Assert.Null(afterGone.BackoffUntil);
        Assert.Equal(backoffSeconds, afterGone.CurrentInterval);
        Assert.Equal(FeedFetchKind.Fetched, other.Kind);
        Assert.Equal((FeedFetchKind.NotDue, s_start.AddMinutes(nextMinutes)), (again.Kind, again.NextFetchAt));
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath, SecondPath], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddMinutes(nextMinutes), rig.Entry(state).NextFetchAt);
        Assert.Null(state.Feeds![second.Url.AbsoluteUri].GoneInterval);
    }

    /// <summary>
    /// The wait of a feed that stays gone doubles from its interval of 180 min: 360 min, 720 min, then 24 h; a good fetch, or a 304, ends
    /// it, so the next 404 waits 360 min again.
    /// </summary>
    /// <param name="good">The status of the good fetch.</param>
    [Theory]
    [InlineData(200)]
    [InlineData(304)]
    public async Task FetchNewsFeedAsync_FeedStaysGone_DoublesItsWaitUntilAGoodFetchAsync(int good)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedAnswer gone = FeedAnswer.Status(404);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, gone, gone, gone, gone, good == 200 ? Body(FeedRig.Mainichi) : FeedAnswer.Status(good), gone);
        FetchEtiquette etiquette = rig.Etiquette();
        List<TimeSpan> waits = [];
        List<double?> goneIntervals = [];

        // Act
        for (int attempt = 0; attempt < 6; attempt++)
        {
            DateTimeOffset at = rig.Time.GetUtcNow();
            FeedFetch fetch = await FetchAsync(rig, etiquette);
            waits.Add(fetch.NextFetchAt - at);
            goneIntervals.Add(rig.Entry(await rig.StateAsync()).GoneInterval);
            rig.Time.SetUtcNow(fetch.NextFetchAt);
        }

        // Assert
        Assert.Equal([360, 720, 1440, 1440, 162, 360], waits.Select(w => (int)w.TotalMinutes));
        Assert.Equal([21600, 43200, 86400, 86400, null, 21600], goneIntervals);
    }

    /// <summary>
    /// A 404 with a <c>Retry-After</c> gets both waits: the host is held to the end of the <c>Retry-After</c>, and the feed waits the
    /// later of that and its doubled interval.
    /// </summary>
    /// <param name="retryAfter">The <c>Retry-After</c> in seconds.</param>
    /// <param name="nextMinutes">The next fetch of the gone feed, in minutes after the start.</param>
    [Theory]
    [InlineData(3600, 360)]
    [InlineData(28800, 480)]
    public async Task FetchFeed_GoneFeedWithRetryAfter_HoldsTheHostTooAsync(int retryAfter, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(404) with { RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture) });

        // Act
        FeedFetch gone = await FetchAsync(rig, registry.For(rig.Host));
        FeedFetch other = await FetchAsync(rig, registry.For(rig.Host), second);

        // Assert
        Assert.Equal(s_start.AddMinutes(nextMinutes), gone.NextFetchAt);
        Assert.Equal((FeedFetchKind.NotDue, s_start.AddSeconds(retryAfter)), (other.Kind, other.NextFetchAt));
        Assert.Empty(rig.Server.RequestsTo(SecondPath));
    }

    /// <summary>A 403 for one feed, or for the robots.txt of a host that serves feeds, stops the host: no request for its other feed.</summary>
    /// <param name="robots">True for the answer to robots.txt, false for that to the feed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchFeed_ForbiddenOnAHostWithTwoFeeds_StopsBothAsync(bool robots)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        rig.Server.Script(robots ? Robots : rig.Feed.Url.AbsolutePath, FeedAnswer.Status(403));

        // Act
        FeedFetch first = await FetchAsync(rig, registry.For(rig.Host));
        int before = rig.Server.Requests.Count;
        rig.Time.Advance(TimeSpan.FromDays(2));
        FeedFetch other = await FetchAsync(rig, registry.For(rig.Host), second);

        // Assert
        Assert.Equal(FeedFetchKind.Stopped, first.Kind);
        Assert.Equal(FeedFetchKind.Stopped, other.Kind);
        Assert.Equal("http_403", (await rig.StateAsync()).StopReason);
        Assert.Equal(robots ? 1 : 2, before);
        Assert.Equal(before, rig.Server.Requests.Count);
    }

    /// <summary>
    /// A <c>Retry-After</c>, or the doubled interval of an error without one, for one feed holds both feeds of the host: the other one
    /// sends nothing before the end of the hold and is fetched at it.
    /// </summary>
    /// <param name="retryAfter">The <c>Retry-After</c> in seconds, or null for none.</param>
    /// <param name="holdMinutes">The hold of the host in minutes.</param>
    [Theory]
    [InlineData("7200", 120)]
    [InlineData(null, 360)]
    public async Task FetchFeed_OneFeedOfTheHostFails_HoldsBothAsync(string? retryAfter, int holdMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig);
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed, second);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(503) with { RetryAfter = retryAfter });
        rig.Server.Script(SecondPath, FeedAnswer.Feed());
        await FetchAsync(rig, registry.For(rig.Host));

        // Act
        FeedFetch held = await FetchAsync(rig, registry.For(rig.Host), second);
        int during = rig.Server.RequestsTo(SecondPath).Count;
        rig.Time.Advance(TimeSpan.FromMinutes(holdMinutes));
        FeedFetch after = await FetchAsync(rig, registry.For(rig.Host), second);

        // Assert
        Assert.Equal((FeedFetchKind.NotDue, s_start.AddMinutes(holdMinutes)), (held.Kind, held.NextFetchAt));
        Assert.Equal(0, during);
        Assert.Equal(FeedFetchKind.Fetched, after.Kind);
    }

    /// <summary>
    /// The backoff of a host starts at the shortest interval of its feeds, whatever their order: an error of the feed of 720 min holds
    /// the host 360 min, twice the 180 min of the other feed. The feed that failed still waits its own interval.
    /// </summary>
    /// <param name="longFirst">Whether the feed with the longer interval is first in the feed list.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchFeed_FeedsOfDifferentIntervals_BackOffFromTheShortestAsync(bool longFirst)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FeedDefinition second = Second(rig) with { Interval = TimeSpan.FromMinutes(720) };
        FetchEtiquetteRegistry registry = longFirst ? rig.Registry(second, rig.Feed) : rig.Registry(rig.Feed, second);
        rig.Server.Script(SecondPath, FeedAnswer.Status(500));

        // Act
        FeedFetch failed = await FetchAsync(rig, registry.For(rig.Host), second);
        FeedFetch other = await FetchAsync(rig, registry.For(rig.Host));

        // Assert
        Assert.Equal(s_start.AddMinutes(720), failed.NextFetchAt);
        Assert.Equal((FeedFetchKind.NotDue, s_start.AddMinutes(360)), (other.Kind, other.NextFetchAt));
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>
    /// A host that served only audio until now backs off from its shortest feed interval, not from the shorter start of an audio host: the
    /// first error of the feed of 180 min holds the host 360 min.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_AudioHostBecomesFeedHost_BacksOffFromTheFeedIntervalAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0);
        await rig.Store.WriteAsync((await rig.StateAsync()) with { CurrentInterval = 1800 }, TestContext.Current.CancellationToken);
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(500));

        // Act
        await FetchAsync(rig, rig.Etiquette());

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(21600, state.CurrentInterval);
        Assert.Equal(s_start.AddMinutes(360), state.BackoffUntil);
    }

    /// <summary>
    /// A podcast feed gets no second request for a block, also when it is asked for directly: the first request ended with the process, so
    /// the stored next fetch is in the past, and the preparation start has moved to 11:45.
    /// </summary>
    [Fact]
    public async Task FetchPodcastFeedAsync_BlockWithARequest_SendsNoSecondOneAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        await SeedAsync(rig, requestCount: 2);
        const string Block = "2026-12-15T0700";
        FeedFetchState requested = new(s_start.AddHours(-3), 0, LastFetchFor: Block, LastRequestAt: s_start.AddHours(-3));
        await rig.Store.WriteAsync((await rig.StateAsync()).WithFeed(rig.Feed.Url.AbsoluteUri, requested), TestContext.Current.CancellationToken);
        DateTimeOffset preparationStart = s_start.AddMinutes(345);

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchPodcastFeedAsync(rig.Feed, Block, preparationStart, preparationStart.AddDays(1), isAfterRobotsHold: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((FeedFetchKind.NotDue, preparationStart), (fetch.Kind, fetch.NextFetchAt));
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>
    /// A block has had its fetch when the last one was for it or for a later block, which happens when the timetable changed or the service
    /// started again; for a lasting show the days count. The id of a development run or of a whole day names no block, so it holds back no
    /// fetch of a dated show, also when its text sorts after the id of the block.
    /// </summary>
    /// <param name="kind">The kind of the show: dated or lasting.</param>
    /// <param name="lastFetchFor">The stored id of the last fetch; null for none.</param>
    /// <param name="isSent">Whether the fetch for the block of 09:00 is sent.</param>
    [Theory]
    [InlineData("Dated", "2026-12-15T0900", false)]
    [InlineData("Dated", "2026-12-15T0910", false)]
    [InlineData("Dated", "2026-12-16T0700", false)]
    [InlineData("Dated", "2026-12-15T0859", true)]
    [InlineData("Dated", "2026-12-14T2200", true)]
    [InlineData("Dated", "2026-12-16", true)]
    [InlineData("Dated", "2026-12-16.1", true)]
    [InlineData("Dated", null, true)]
    [InlineData("Lasting", "2026-12-15T0500", false)]
    [InlineData("Lasting", "2026-12-16T0700", false)]
    [InlineData("Lasting", "2026-12-15", false)]
    [InlineData("Lasting", "2026-12-14T2200", true)]
    [InlineData("Lasting", null, true)]
    public async Task FetchPodcastFeedAsync_LastFetchOfABlock_LeavesOutTheBlocksUpToItAsync(string kind, string? lastFetchFor, bool isSent)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        await SeedAsync(rig, requestCount: 0);
        FeedDefinition feed = rig.Feed with { Kind = Enum.Parse<ShowKind>(kind) };
        FeedFetchState fetched = new(s_start.AddHours(-3), 0, LastFetchFor: lastFetchFor, LastRequestAt: s_start.AddHours(-3));
        await rig.Store.WriteAsync((await rig.StateAsync()).WithFeed(feed.Url.AbsoluteUri, fetched), TestContext.Current.CancellationToken);
        DateTimeOffset preparationStart = s_start.AddMinutes(165);

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchPodcastFeedAsync(feed, "2026-12-15T0900", preparationStart, preparationStart.AddDays(1), isAfterRobotsHold: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(isSent ? FeedFetchKind.Fetched : FeedFetchKind.NotDue, fetch.Kind);
        Assert.Equal(isSent ? 1 : 0, rig.Server.RequestsTo(feed.Url.AbsolutePath).Count);
    }

    /// <summary>
    /// The least time between two fetches of a podcast feed counts from a failed read of robots.txt too, which the attempt would repeat: 10 min
    /// after one the feed is due in 20 min, although its own last request was the day before. A good read is not repeated and holds back nothing.
    /// </summary>
    /// <param name="status">The status of the last read of robots.txt: unreachable or unavailable.</param>
    /// <param name="kind">What the attempt does.</param>
    /// <param name="requests">The requests sent.</param>
    [Theory]
    [InlineData("Unreachable", "NotDue", 0)]
    [InlineData("Unavailable", "Fetched", 1)]
    public async Task FetchPodcastFeedAsync_RobotsReadBeforeAnAttemptOutsideTheWindow_WaitsOnlyAfterAFailedReadAsync(string status, string kind, int requests)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        await SeedAsync(rig, requestCount: 1);
        RobotsCache read = new(s_start.AddMinutes(-10), Enum.Parse<RobotsStatus>(status), null);
        FeedFetchState fetched = new(s_start.AddDays(-1), 0, LastFetchFor: "2026-12-14T0700", LastRequestAt: s_start.AddDays(-1));
        await rig.Store.WriteAsync(
            (await rig.StateAsync() with { Robots = read, RobotsGoodRead = read.Status == RobotsStatus.Unreachable ? null : read }).WithFeed(rig.Feed.Url.AbsoluteUri, fetched),
            TestContext.Current.CancellationToken);

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(kind, fetch.Kind.ToString());
        Assert.Equal(requests, rig.Server.Requests.Count);
        Assert.Equal(requests == 0 ? s_start.AddMinutes(20) : s_start.AddMinutes(1452), fetch.NextFetchAt);
    }

    /// <summary>
    /// A redirect of a feed to another host is not followed, also one to <c>http</c>, and also when the target is the feed's own host with
    /// a final dot: no request goes there, the feed fails, and the log names the feed and the other host, with no path and no query of the
    /// target.
    /// </summary>
    /// <param name="origin">The origin of the target, with PORT for the port of the feed.</param>
    /// <param name="host">The host that the log names.</param>
    [Theory]
    [InlineData("https://moved.example", "moved.example")]
    [InlineData("http://moved.example", "moved.example")]
    [InlineData("https://127.0.0.1.:PORT", "127.0.0.1.;")]
    public async Task FetchFeed_RedirectToAnotherHost_IsNotFollowedAndNamesTheHostAsync(string origin, string host)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Redirect(origin.Replace("PORT", rig.Feed.Url.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) + "/new-path?key=placeholder"));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal([Robots, rig.Feed.Url.AbsolutePath], rig.Server.Requests.Select(r => r.Path));
        Assert.Contains(rig.Feed.Id, Assert.Single(rig.Logs.Messages, m => m.Contains(host, StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Logs.Messages, m => m.Contains("new-path", StringComparison.Ordinal) || m.Contains("placeholder", StringComparison.Ordinal));
    }

    /// <summary>
    /// A host whose robots.txt answered 403 while it served only audio, and that now serves a feed, is asked for robots.txt before the
    /// feed, although the read is an hour old: a 403 stops it, rules replace the read, and after a server error the old read is no good
    /// read to go on with.
    /// </summary>
    /// <param name="status">The new answer to robots.txt.</param>
    /// <param name="kind">What the attempt does.</param>
    /// <param name="requests">The requests sent.</param>
    [Theory]
    [InlineData(403, "Stopped", 1)]
    [InlineData(200, "Fetched", 2)]
    [InlineData(503, "Disallowed", 1)]
    public async Task FetchFeed_AudioHostWithForbiddenRobotsBecomesFeedHost_ReadsRobotsAgainAsync(int status, string kind, int requests)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0);
        RobotsCache forbidden = new(s_start.AddHours(-1), RobotsStatus.Unavailable, null);
        FetchState seeded = (await rig.StateAsync()) with { Robots = forbidden, RobotsGoodRead = forbidden, RobotsForbidden = true, RobotsFailedAt = status == 503 ? s_start.AddHours(-12) : null };
        await rig.Store.WriteAsync(seeded, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, status == 200 ? FeedAnswer.Text(FakeFeedServer.AllowAll) : FeedAnswer.Status(status));

        // Act
        FeedFetch fetch = await FetchAsync(rig, rig.Etiquette());

        // Assert
        Assert.Equal(kind, fetch.Kind.ToString());
        Assert.Equal(requests, rig.Server.Requests.Count);
        Assert.Equal(Robots, rig.Server.Requests[0].Path);
        Assert.Null((await rig.StateAsync()).RobotsForbidden);
    }

    /// <summary>A host that is met for the first time gets a provider when it is asked for, and always the same one, also for many callers at once.</summary>
    [Fact]
    public async Task For_HostThatNoFeedNames_MakesOneProviderAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FetchEtiquetteRegistry registry = rig.Registry(rig.Feed);

        // Act
        FetchEtiquette[] providers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => registry.For("cdn.example"))));

        // Assert
        Assert.Single(providers.Distinct());
        Assert.NotSame(registry.For(rig.Host), providers[0]);
        Assert.Equal(TimeSpan.FromMinutes(30), providers[0].BackoffStart);
    }

    /// <summary>Every line that an attempt writes about a feed has the feed id, whatever the attempt meets.</summary>
    /// <param name="scenario">What the attempt meets.</param>
    [Theory]
    [InlineData("fetched")]
    [InlineData("gone")]
    [InlineData("error")]
    [InlineData("retry_after")]
    [InlineData("unreadable")]
    [InlineData("forbidden")]
    [InlineData("stopped_earlier")]
    [InlineData("capped")]
    [InlineData("late")]
    [InlineData("robots_forbidden")]
    [InlineData("robots_disallows")]
    [InlineData("robots_error")]
    [InlineData("robots_error_stored_read")]
    [InlineData("robots_invalid_delay")]
    public async Task FetchFeed_EachLogLineOfAnAttempt_NamesTheFeedAsync(string scenario)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string path = rig.Feed.Url.AbsolutePath;
        await SeedAsync(rig, requestCount: scenario == "capped" ? 20 : 0);
        switch (scenario)
        {
            case "gone":
                rig.Server.Script(path, FeedAnswer.Status(404));
                break;
            case "error":
                rig.Server.Script(path, FeedAnswer.Status(500));
                break;
            case "retry_after":
                rig.Server.Script(path, FeedAnswer.Status(503) with { RetryAfter = "7200" });
                break;
            case "unreadable":
                rig.Server.Script(path, FeedAnswer.Text("not a feed"));
                break;
            case "forbidden":
                rig.Server.Script(path, FeedAnswer.Status(403));
                break;
            case "stopped_earlier":
                await rig.Store.WriteAsync((await rig.StateAsync()) with { StopReason = "http_403" }, TestContext.Current.CancellationToken);
                break;
            case "robots_forbidden":
                rig.Server.Script(Robots, FeedAnswer.Status(403));
                break;
            case "robots_disallows":
                rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nDisallow: /\n"));
                break;
            case "robots_error":
                rig.Server.Script(Robots, FeedAnswer.Status(503));
                break;
            case "robots_error_stored_read":
                rig.Server.Script(Robots, FeedAnswer.Status(503));
                await rig.Store.WriteAsync(
                    (await rig.StateAsync()) with { RobotsGoodRead = new RobotsCache(s_start.AddDays(-1), RobotsStatus.Unavailable, null), RobotsFailedAt = s_start.AddHours(-12) },
                    TestContext.Current.CancellationToken);
                break;
            case "robots_invalid_delay":
                rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nCrawl-delay: 30s\n"));
                break;
        }

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, scenario == "late" ? s_start : DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        string[] lines = [.. rig.Logs.Messages.Where(m => !m.Contains("HTTP", StringComparison.Ordinal))];
        Assert.NotEmpty(lines);
        Assert.All(lines, m => Assert.Contains(rig.Feed.Id, m, StringComparison.Ordinal));
    }

    /// <summary>A second feed on the host of the rig's feed, with its other values.</summary>
    private static FeedDefinition Second(FeedRig rig) => rig.Feed with { Id = "second-feed", Url = new Uri(rig.Server.BaseUrl, SecondPath) };

    /// <summary>
    /// One attempt of the rig's feed, bounded as its caller bounds it: none for a news feed; for the podcast feed the day's preparation
    /// start, with the next day's preparation start one day later in the UTC programme zone of the rig.
    /// </summary>
    private static Task<FeedFetch> FetchAsync(FeedRig rig, FetchEtiquette etiquette) => FetchAsync(rig, etiquette, rig.Feed);

    /// <summary>One attempt of a feed on the host and with the role of the rig's feed, with the same bounds.</summary>
    private static Task<FeedFetch> FetchAsync(FeedRig rig, FetchEtiquette etiquette, FeedDefinition feed) =>
        feed.Role == FeedRole.Podcast
            ? etiquette.FetchPodcastFeedAsync(feed, ProgrammeIds.Block(DateOnly.FromDateTime(EndBy(rig).UtcDateTime), TimeOnly.FromTimeSpan(s_slotTime)), EndBy(rig), EndBy(rig).AddDays(1), isAfterRobotsHold: false, TestContext.Current.CancellationToken)
            : etiquette.FetchNewsFeedAsync(feed, EndBy(rig), TestContext.Current.CancellationToken);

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
