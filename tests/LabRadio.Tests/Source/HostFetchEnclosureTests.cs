// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Reflection;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Source;

/// <summary>
/// The enclosure path of the per-host fetch provider, against the fake clip server on the fake clock. The server answers on two
/// hosts: its loopback IP literal, the host of the first news feed, and <c>localhost</c>, an enclosure-only host of the podcast feed
/// unless a test moves the second news feed onto it.
/// </summary>
public sealed class HostFetchEnclosureTests
{
    private const string Robots = "/robots.txt";
    private const string Feed = "/rss";
    private const string EpisodeName = "0001.mp3";
    private const string Episode = "/episodes/0001.mp3";
    private const string HopName = "0002.mp3";
    private const string Hop = "/episodes/0002.mp3";
    private const string ThirdName = "0003.mp3";
    private const string Third = "/episodes/0003.mp3";
    private const string EnclosureOnlyHost = "localhost";
    private const string HostStopped = "host_stopped";
    private const string HostHeld = "host_held";
    private const string RobotsDisallowed = "robots_disallowed";
    private const string TimeLimitReached = "time_limit";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    /// <summary>A host of the family <c>*.cdn.example</c> with 246 characters.</summary>
    private static readonly string s_longestHost = string.Concat(Enumerable.Repeat("a1234567890123.", 15)) + "a12345678.cdn.example";

    /// <summary>The radio's User-Agent is on every request of a download, robots.txt included.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_FreshHost_SendsTheUserAgentOnRobotsAndEnclosureAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal([Robots, Episode], rig.Server.Requests.Select(r => r.Path));
        Assert.All(rig.Server.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+ \(\+https://info\.example/radio\)$", r.Header("user-agent")));
    }

    /// <summary>
    /// One request at a time per host: after a download that has read robots.txt, a download started while the enclosure request of
    /// another is open sends its request after that one ends. Limit: the test releases the open request just after it starts the second
    /// download, so without the request gate it fails only when the second request arrives before the first answer ends.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_TwoDownloadsAtOnce_SendsOneRequestAtATimeAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));
        int before = rig.Server.Requests.Count;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Episode, ClipAnswer.Bytes(GeneratedMp3.Build(1)) with { Hold = release.Task });
        Task<FetchExchange> first = rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));
        await rig.Server.WaitForRequestsAsync(before + 1);

        // Act
        Task<FetchExchange> second = rig.DownloadAsync(rig.Server.EnclosureUrl(ThirdName));
        release.SetResult();
        FetchExchange firstExchange = await first.ConfigureAwait(true);
        FetchExchange secondExchange = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(1, rig.Server.MaxInFlight);
        Assert.Equal(HttpStatusCode.OK, firstExchange.Status);
        Assert.Equal(HttpStatusCode.OK, secondExchange.Status);
        Assert.Equal([Robots, Hop, Episode, Third], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// A feed and an enclosure on one host count in one daily request count; a download at the cap sends no request and does not
    /// mark the URL requested.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_HostSharedWithFeed_SharesTheDailyCapAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Feed, EnclosureRig.FeedAnswer());
        await rig.FetchNewsFeedAsync();
        await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));
        FetchState shared = await rig.StateAsync(rig.FeedHost);
        await rig.Store.WriteAsync(shared with { RequestCount = 20 }, TestContext.Current.CancellationToken);

        // Act
        FetchExchange capped = await rig.DownloadAsync(new Uri(rig.Server.Origin, Hop));

        // Assert
        Assert.Equal(3, shared.RequestCount);
        Assert.True(capped.Refused);
        Assert.Equal([Robots, Feed, Episode], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(1, rig.Marks);
        Assert.Equal(20, (await rig.StateAsync(rig.FeedHost)).RequestCount);
    }

    /// <summary>A robots.txt rule that disallows the enclosure path gives no enclosure request and no mark.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RobotsDisallowsPath_SendsNoEnclosureRequestAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Robots = "User-agent: *\nDisallow: /episodes/\n";

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(RobotsDisallowed, exchange.Failure);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(0, rig.Marks);
    }

    /// <summary>The <c>Crawl-delay</c> of robots.txt is waited on the fake clock before the enclosure request.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_CrawlDelay_WaitsBeforeTheEnclosureRequestAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Robots = "User-agent: *\nCrawl-delay: 120\nAllow: /\n";
        TimeSpan crawlDelay = TimeSpan.FromSeconds(120);

        // Act
        Task<FetchExchange> download = rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));
        await Task.WhenAny(download, rig.Time.WaitForTimerAsync(crawlDelay, TestContext.Current.CancellationToken));
        rig.Time.Advance(crawlDelay);
        FetchExchange exchange = await download.ConfigureAwait(true);

        // Assert
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal(s_start, Assert.Single(rig.Server.RequestsTo(Robots)).Start);
        Assert.Equal(s_start + crawlDelay, Assert.Single(rig.Server.RequestsTo(Episode)).Start);
    }

    /// <summary>A <c>Retry-After</c> sets the backoff end; a download inside it sends no request.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RetryAfter_HoldsTheHostAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Episode, new ClipAnswer(503, RetryAfter: "3600"));
        await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));
        rig.Time.Advance(TimeSpan.FromMinutes(59));

        // Act
        FetchExchange held = await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));

        // Assert
        Assert.Equal(HostHeld, held.Failure);
        Assert.Equal(s_start + TimeSpan.FromHours(1), (await rig.StateAsync(EnclosureOnlyHost)).BackoffUntil);
        Assert.Equal([Robots, Episode], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(1, rig.Marks);
    }

    /// <summary>
    /// On an enclosure-only host a failure without <c>Retry-After</c> doubles the backoff from 30 min: 1 h, 2 h, 4 h, 8 h, 16 h, then
    /// 24 h; a 200 resets it, so the next failure holds 1 h.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_FailuresOnEnclosureOnlyHost_DoubleTheBackoffUntilA200Async()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        TimeSpan hour = TimeSpan.FromHours(1);
        List<TimeSpan?> holds = [];

        // Act
        for (int i = 0; i < 7; i++)
        {
            holds.Add(await FailAsync());
            rig.Time.Advance(holds[^1]!.Value);
        }

        FetchExchange reset = await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));
        FetchState afterReset = await rig.StateAsync(EnclosureOnlyHost);
        TimeSpan? afterResetHold = await FailAsync();

        // Assert
        Assert.Equal([1 * hour, 2 * hour, 4 * hour, 8 * hour, 16 * hour, 24 * hour, 24 * hour], holds);
        Assert.Equal(HttpStatusCode.OK, reset.Status);
        Assert.Null(afterReset.BackoffUntil);
        Assert.Equal(30 * 60, afterReset.CurrentInterval);
        Assert.Equal(1 * hour, afterResetHold);

        async Task<TimeSpan?> FailAsync()
        {
            rig.Server.Script(Episode, ClipAnswer.Status(500));
            DateTimeOffset sent = rig.Time.GetUtcNow();
            await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName)).ConfigureAwait(true);
            return (await rig.StateAsync(EnclosureOnlyHost).ConfigureAwait(true)).BackoffUntil - sent;
        }
    }

    /// <summary>A 403 or a 451 on the enclosure stops the host; a later download sends no request.</summary>
    /// <param name="status">The status of the enclosure answer.</param>
    /// <param name="reason">The stored stop reason.</param>
    [Theory]
    [InlineData(403, "http_403")]
    [InlineData(451, "http_451")]
    public async Task DownloadEnclosureAsync_RefusedEnclosure_StopsTheHostAsync(int status, string reason)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Episode, ClipAnswer.Status(status));
        await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));
        rig.Time.Advance(TimeSpan.FromDays(2));

        // Act
        FetchExchange stopped = await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));

        // Assert
        Assert.Equal(HostStopped, stopped.Failure);
        Assert.Equal(reason, (await rig.StateAsync(EnclosureOnlyHost)).StopReason);
        Assert.Equal([Robots, Episode], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>
    /// A download 10 min after a feed fetch on the same host, with no <c>Crawl-delay</c>, is not delayed; it sends no
    /// <c>Accept-Encoding</c>, <c>If-None-Match</c> or <c>If-Modified-Since</c> and leaves the next fetch time and the validators of
    /// the host file as they were.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_SoonAfterFeedFetch_IsNotDelayedAndLeavesTheFeedScheduleAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Feed, EnclosureRig.FeedAnswer() with { ETag = "\"v1\"", LastModified = "Tue, 15 Dec 2026 05:00:00 GMT" });
        await rig.FetchNewsFeedAsync();
        FetchState before = await rig.StateAsync(rig.FeedHost);
        rig.Time.Advance(TimeSpan.FromMinutes(10));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));

        // Assert
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        ClipRequest enclosure = Assert.Single(rig.Server.RequestsTo(Episode));
        Assert.Equal(s_start + TimeSpan.FromMinutes(10), enclosure.Start);
        Assert.Null(enclosure.Header("accept-encoding"));
        Assert.Null(enclosure.Header("if-none-match"));
        Assert.Null(enclosure.Header("if-modified-since"));
        FetchState after = await rig.StateAsync(rig.FeedHost);
        Assert.Equal(before.NextFetchAt, after.NextFetchAt);
        KeyValuePair<string, FeedValidators> validators = Assert.Single(after.Validators);
        Assert.Equal(new FeedValidators("\"v1\"", "Tue, 15 Dec 2026 05:00:00 GMT"), validators.Value);
        Assert.Equal(before.Validators[validators.Key], validators.Value);
    }

    /// <summary>
    /// A redirect to another configured host goes through that host's provider: its robots.txt is read, the hop counts in its daily
    /// count, not in the first host's, and the answer's <c>Retry-After</c> holds that host only. The download releases that host's
    /// request gate: it is free afterwards, and a download on it after the hold sends its request.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RedirectToOtherHost_CountsAndHoldsOnThatHostAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));
        rig.Server.Script(Hop, new ClipAnswer(503, RetryAfter: "3600"));

        // Act
        await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));
        (string, string)[] requests = [.. rig.Server.Requests.Select(r => (EnclosureRig.HostOf(r), r.Path))];
        FetchState first = await rig.StateAsync(rig.FeedHost);
        FetchState hop = await rig.StateAsync(EnclosureOnlyHost);
        int hopGateSlots = GateSlots(rig.Registry.For(EnclosureOnlyHost));
        rig.Time.Advance(TimeSpan.FromHours(1));
        FetchExchange next = hopGateSlots == 1 ? await rig.DownloadAsync(rig.Server.EnclosureUrl(ThirdName)) : FetchExchange.Refusal;

        // Assert
        Assert.Equal([(rig.FeedHost, Robots), (rig.FeedHost, Episode), (EnclosureOnlyHost, Robots), (EnclosureOnlyHost, Hop)], requests);
        Assert.Equal(2, first.RequestCount);
        Assert.Equal(2, hop.RequestCount);
        Assert.Null(first.BackoffUntil);
        Assert.Equal(s_start + TimeSpan.FromHours(1), hop.BackoffUntil);
        Assert.Equal(1, hopGateSlots);
        Assert.Equal(HttpStatusCode.OK, next.Status);
        Assert.Equal((EnclosureOnlyHost, Third), (EnclosureRig.HostOf(rig.Server.Requests[^1]), rig.Server.Requests[^1].Path));
        Assert.Equal(2, rig.Marks);
    }

    /// <summary>
    /// A redirect to another configured host that is stopped sends no request to it. The refusal releases that host's request gate: it
    /// is free afterwards, and once its stop is cleared a download on it sends its request.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RedirectToStoppedHost_SendsNoHopAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));
        FetchState hopHost = await rig.StateAsync(EnclosureOnlyHost);
        await rig.Store.WriteAsync(hopHost with { StopReason = StopReasons.Http403 }, TestContext.Current.CancellationToken);
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));
        (string, string)[] requests = [.. rig.Server.Requests.Select(r => (EnclosureRig.HostOf(r), r.Path))];
        FetchState stopped = await rig.StateAsync(EnclosureOnlyHost);
        await rig.Store.WriteAsync(stopped with { StopReason = null }, TestContext.Current.CancellationToken);
        int hopGateSlots = GateSlots(rig.Registry.For(EnclosureOnlyHost));
        FetchExchange next = hopGateSlots == 1 ? await rig.DownloadAsync(rig.Server.EnclosureUrl(ThirdName)) : FetchExchange.Refusal;

        // Assert
        Assert.Equal(HostStopped, exchange.Failure);
        Assert.Equal([(EnclosureOnlyHost, Robots), (EnclosureOnlyHost, Hop), (rig.FeedHost, Robots), (rig.FeedHost, Episode)], requests);
        Assert.Equal(2, stopped.RequestCount);
        Assert.Equal(1, hopGateSlots);
        Assert.Equal(HttpStatusCode.OK, next.Status);
        Assert.Equal((EnclosureOnlyHost, Third), (EnclosureRig.HostOf(rig.Server.Requests[^1]), rig.Server.Requests[^1].Path));
    }

    /// <summary>
    /// A 403 on the robots.txt of a host that serves only enclosures restricts nothing: the enclosure is requested, also the next one with
    /// no second read, and the good read keeps the mark of the 403.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RobotsForbiddenOnAnAudioOnlyHost_IsRequestedAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(403));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));
        FetchExchange next = await rig.DownloadAsync(rig.Server.EnclosureUrl(HopName));

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (exchange.Status, next.Status));
        Assert.Equal([Robots, Episode, Hop], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync(EnclosureOnlyHost);
        Assert.Null(state.StopReason);
        Assert.Equal((RobotsStatus.Unavailable, true), (state.RobotsGoodRead!.Status, state.RobotsForbidden));
    }

    /// <summary>
    /// A 451 on robots.txt, or a 403 on that of a host that also serves a feed, stops the host and stores the reason; no enclosure request
    /// is sent and no URL is marked.
    /// </summary>
    /// <param name="status">The status of the robots.txt answer.</param>
    /// <param name="feedHost">Whether the host also serves a feed.</param>
    /// <param name="reason">The stored stop reason.</param>
    [Theory]
    [InlineData(403, true, "http_403")]
    [InlineData(451, false, "http_451")]
    public async Task DownloadEnclosureAsync_RobotsRefused_StopsTheHostAsync(int status, bool feedHost, string reason)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(status));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(feedHost ? new Uri(rig.Server.Origin, Episode) : rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(HostStopped, exchange.Failure);
        Assert.Equal(reason, (await rig.StateAsync(feedHost ? rig.FeedHost : EnclosureOnlyHost)).StopReason);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(0, rig.Marks);
    }

    /// <summary>A read of robots.txt that fails with a 503 is followed by the <c>Crawl-delay</c> of the stored rules: the next request to the host waits 10 s.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RobotsServerErrorWithStoredCrawlDelay_KeepsTheSpacingAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        RobotsCache stored = new(s_start.AddDays(-2), RobotsStatus.Rules, "User-agent: *\nCrawl-delay: 10\nAllow: /\n");
        await rig.Store.WriteAsync(FetchState.New(EnclosureOnlyHost, s_start, TimeSpan.FromMinutes(30)) with { RobotsGoodRead = stored }, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, ClipAnswer.Status(503));

        // Act
        await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start.AddSeconds(10), (await rig.StateAsync(EnclosureOnlyHost)).NextRequestAt);
    }

    /// <summary>
    /// A robots.txt answer of 503 or 429 with <c>Retry-After</c> holds the host to the end of the wait; no enclosure request is sent.
    /// </summary>
    /// <param name="status">The status of the robots.txt answer.</param>
    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    public async Task DownloadEnclosureAsync_RobotsRetryAfter_HoldsTheHostAsync(int status)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Robots, new ClipAnswer(status, RetryAfter: "3600"));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(HostHeld, exchange.Failure);
        Assert.Equal(s_start + TimeSpan.FromHours(1), (await rig.StateAsync(EnclosureOnlyHost)).BackoffUntil);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(0, rig.Marks);
    }

    /// <summary>
    /// A robots.txt read that puts no rules in use, one that gets no answer or a 503 with no stored read (the server-error pause), allows
    /// no enclosure request: the download is refused as disallowed and the host is not held.
    /// </summary>
    /// <param name="abort">True when the connection is closed with no answer, false for a 503.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DownloadEnclosureAsync_RobotsNotInUse_RefusesAsDisallowedAsync(bool abort)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Robots, abort ? new ClipAnswer(Abort: true) : ClipAnswer.Status(503));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(RobotsDisallowed, exchange.Failure);
        Assert.Null((await rig.StateAsync(EnclosureOnlyHost)).BackoffUntil);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(0, rig.Marks);
    }

    /// <summary>A robots.txt read that is due when the host's daily cap is reached is refused: no request is sent and no URL is marked.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_RobotsReadAtTheCap_IsRefusedAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        FetchState capped = new(EnclosureOnlyHost, null, s_start, 30 * 60, 0, new DateOnly(2026, 12, 15), 20, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await rig.Store.WriteAsync(capped, TestContext.Current.CancellationToken);

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.True(exchange.Refused);
        Assert.Empty(rig.Server.Requests);
        Assert.Equal(0, rig.Marks);
    }

    /// <summary>A redirect hop on the same host to a path that its robots.txt disallows is not sent.</summary>
    [Fact]
    public async Task DownloadEnclosureAsync_SameHostHopToDisallowedPath_SendsNoHopAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Robots = "User-agent: *\nDisallow: " + Hop + "\n";
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));

        // Act
        FetchExchange exchange = await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        Assert.Equal(RobotsDisallowed, exchange.Failure);
        Assert.Equal([Robots, Episode], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(1, rig.Marks);
    }

    /// <summary>
    /// On a host that serves a feed and enclosures the doubled backoff starts from the feed's interval, 12 h: a failed download holds
    /// the host 24 h, not the 1 h of an enclosure-only host.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_FailureOnHostWithFeed_DoublesTheFeedIntervalAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync(localhostFeed: true);
        rig.Server.Script(Episode, ClipAnswer.Status(500));

        // Act
        await rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName));

        // Assert
        FetchState state = await rig.StateAsync(rig.Server.LocalhostOrigin.Host);
        Assert.Equal(24 * 3600, state.CurrentInterval);
        Assert.Equal(s_start + TimeSpan.FromHours(24), state.BackoffUntil);
    }

    /// <summary>
    /// A redirect over the limit, or one that is refused (to <c>http</c>), ends the download as a failure that doubles the backoff of
    /// the host that sent the last request, the hop host, and leaves the first host's backoff as it was.
    /// </summary>
    /// <param name="overLimit">True for a fourth redirect over the limit of 3, false for a redirect to <c>http</c>.</param>
    /// <param name="failure">The failure of the download.</param>
    [Theory]
    [InlineData(true, "redirect_limit")]
    [InlineData(false, "redirect_refused")]
    public async Task DownloadEnclosureAsync_RedirectFailure_DoublesTheBackoffOfTheLastHostAsync(bool overLimit, string failure)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));
        if (overLimit)
        {
            rig.Server.Script(Hop, ClipAnswer.Redirect(rig.Server.EnclosureUrl(ThirdName).ToString()), ClipAnswer.Redirect(rig.Server.EnclosureUrl(ThirdName).ToString()));
            rig.Server.Script(Third, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));
        }
        else
        {
            rig.Server.Script(Hop, ClipAnswer.Redirect(new Uri(rig.Server.HttpOrigin, Third).ToString()));
        }

        // Act
        FetchExchange exchange = await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));

        // Assert
        Assert.Equal(failure, exchange.Failure);
        FetchState first = await rig.StateAsync(rig.FeedHost);
        FetchState last = await rig.StateAsync(EnclosureOnlyHost);
        Assert.Null(first.BackoffUntil);
        Assert.Equal(3 * 3600, first.CurrentInterval);
        Assert.Equal(s_start + TimeSpan.FromHours(1), last.BackoffUntil);
        Assert.Equal(1 * 3600, last.CurrentInterval);
    }


    /// <summary>
    /// The host state after a download holds the time of its last request and its outcome: <c>200</c> for an enclosure answered
    /// whole, <c>redirect_refused</c> for a redirect to <c>http</c>; never an exception type name.
    /// </summary>
    /// <param name="refusedRedirect">True for an enclosure that redirects to <c>http</c>.</param>
    /// <param name="expected">The stored outcome.</param>
    [Theory]
    [InlineData(false, "200")]
    [InlineData(true, "redirect_refused")]
    public async Task DownloadEnclosureAsync_Outcome_StoresLastRequestAndOutcomeAsync(bool refusedRedirect, string expected)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        if (refusedRedirect)
        {
            rig.Server.Script(Episode, ClipAnswer.Redirect(new Uri(rig.Server.HttpOrigin, Third).ToString()));
        }

        // Act
        await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));

        // Assert
        FetchState state = await rig.StateAsync(rig.FeedHost);
        Assert.Equal(rig.Time.GetUtcNow(), state.LastRequestAt);
        Assert.Equal(expected, state.LastOutcome);
    }

    /// <summary>
    /// A <c>Retry-After</c> hold that an enclosure answer sets on a host shared with a feed holds the feed too: an attempt after the
    /// feed's next fetch time and inside the hold sends no request and is not due until the end of the hold.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_EnclosureHoldOnSharedHost_IsNotDueUntilTheHoldEndsAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Feed, EnclosureRig.FeedAnswer());
        rig.Server.Script(Episode, new ClipAnswer(503, RetryAfter: "14400"));
        FeedFetch fetched = await rig.FetchNewsFeedAsync();
        await rig.DownloadAsync(new Uri(rig.Server.Origin, Episode));
        rig.Time.SetUtcNow(fetched.NextFetchAt + TimeSpan.FromMinutes(1));

        // Act
        FeedFetch held = await rig.FetchNewsFeedAsync();

        // Assert
        Assert.Equal(s_start + TimeSpan.FromMinutes(162), fetched.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotDue, held.Kind);
        Assert.Single(rig.Server.RequestsTo(Feed));
        Assert.Equal(s_start + TimeSpan.FromHours(4), held.NextFetchAt);
    }

    /// <summary>
    /// A cancellation that the transport of the enclosure request reports while no token of the caller is cancelled, the form of an
    /// HTTP client timeout, is no answer of the host: the download raises it as a cancellation, the request is counted and the backoff
    /// stays as it was.
    /// </summary>
    /// <param name="failure">The name of the exception that the enclosure client throws.</param>
    [Theory]
    [InlineData("OperationCanceledException")]
    [InlineData("TaskCanceledException")]
    [InlineData(nameof(DerivedCancellation))]
    public async Task DownloadEnclosureAsync_TransportCancelledByNoToken_LeavesTheBackoffAsync(string failure)
    {
        // Arrange
        Exception fault = failure switch
        {
            nameof(TaskCanceledException) => new TaskCanceledException(),
            nameof(OperationCanceledException) => new OperationCanceledException(),
            nameof(DerivedCancellation) => new DerivedCancellation(),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
        };
        using EnclosureRig rig = await EnclosureRig.StartAsync(fault);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName)));
        FetchState state = await rig.StateAsync(EnclosureOnlyHost);
        Assert.Equal(2, state.RequestCount);
        Assert.Null(state.BackoffUntil);
        Assert.Equal(30 * 60, state.CurrentInterval);
        Assert.Equal(1, rig.Marks);
    }

    /// <summary>
    /// A download that reaches its time limit, before the headers or in the body, is a failed request of its host: the host is held
    /// for the doubled backoff, 1 h, the stored outcome is that of a timeout, and its request gate is free.
    /// </summary>
    /// <param name="inBody">True when the headers arrive and the body stalls, false when no answer arrives.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadEnclosureAsync_TimeLimitReached_HoldsTheHostAsync(bool inBody)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        Task never = new TaskCompletionSource().Task;
        rig.Server.Script(Episode, ClipAnswer.Bytes(GeneratedMp3.Build(1)) with { Hold = inBody ? null : never, HoldBody = inBody ? never : null });
        TimeSpan timeLimit = TimeSpan.FromSeconds(20);
        Task<FetchExchange> download = rig.DownloadAsync(rig.Server.EnclosureUrl(EpisodeName), timeLimit);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        rig.Time.Advance(timeLimit);
        FetchExchange exchange = await download.ConfigureAwait(true);

        // Assert
        Assert.Equal(TimeLimitReached, exchange.Failure);
        FetchState state = await rig.StateAsync(EnclosureOnlyHost);
        Assert.Equal(s_start + timeLimit + TimeSpan.FromHours(1), state.BackoffUntil);
        Assert.Equal("transport_error", state.LastOutcome);
        Assert.Equal(2, state.RequestCount);
        Assert.Equal(1, rig.Marks);
        Assert.Equal(1, GateSlots(rig.Registry.For(EnclosureOnlyHost)));
    }

    /// <summary>
    /// The time limit covers the whole download, not each request: a first host that takes 15 s to redirect leaves 5 s of 20 s to the
    /// second. The hold goes to the second host, whose request was open; the gates of both are free.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_TimeLimitReachedOnHop_HoldsTheHopHostOnlyAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        TaskCompletionSource redirect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()) with { Hold = redirect.Task });
        rig.Server.Script(Hop, ClipAnswer.Bytes(GeneratedMp3.Build(1)) with { Hold = new TaskCompletionSource().Task });
        Task<FetchExchange> download = rig.DownloadAsync(new Uri(rig.Server.Origin, Episode), TimeSpan.FromSeconds(20));
        await rig.Server.WaitForRequestsAsync(2);
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        redirect.SetResult();
        await rig.Server.WaitForRequestsAsync(4);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        FetchExchange exchange = await download.ConfigureAwait(true);

        // Assert
        Assert.Equal(TimeLimitReached, exchange.Failure);
        Assert.Null((await rig.StateAsync(rig.FeedHost)).BackoffUntil);
        Assert.Equal(s_start + TimeSpan.FromSeconds(20) + TimeSpan.FromHours(1), (await rig.StateAsync(EnclosureOnlyHost)).BackoffUntil);
        Assert.Equal(1, GateSlots(rig.Registry.For(rig.FeedHost)));
        Assert.Equal(1, GateSlots(rig.Registry.For(EnclosureOnlyHost)));
    }

    /// <summary>
    /// A time limit that ends in the <c>Crawl-delay</c> wait before a request, the first one or that of a redirect hop, cuts no
    /// request: the waiting request is not sent and no host is held.
    /// </summary>
    /// <param name="onHop">True when the wait is on the host of a redirect, false when it is before the first request.</param>
    /// <param name="marks">The marks of the URL as requested.</param>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task DownloadEnclosureAsync_TimeLimitReachedInCrawlDelay_SendsNothingAndHoldsNoHostAsync(bool onHop, int marks)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        TimeSpan crawlDelay = TimeSpan.FromSeconds(120);
        rig.Server.Script(rig.Server.LocalhostOrigin.Authority + Robots, ClipAnswer.Text("User-agent: *\nCrawl-delay: 120\nAllow: /\n"));
        rig.Server.Script(Episode, ClipAnswer.Redirect(rig.Server.EnclosureUrl(HopName).ToString()));
        TimeSpan timeLimit = TimeSpan.FromSeconds(20);
        Task<FetchExchange> download = rig.DownloadAsync(onHop ? new Uri(rig.Server.Origin, Episode) : rig.Server.EnclosureUrl(HopName), timeLimit);
        await rig.Time.WaitForTimerAsync(crawlDelay, TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(timeLimit);
        FetchExchange exchange = await download.ConfigureAwait(true);

        // Assert
        Assert.Equal(TimeLimitReached, exchange.Failure);
        Assert.Empty(rig.Server.RequestsTo(Hop));
        Assert.Equal(marks, rig.Marks);
        Assert.Null((await rig.StateAsync(EnclosureOnlyHost)).BackoffUntil);
        Assert.Null(onHop ? (await rig.StateAsync(rig.FeedHost)).BackoffUntil : null);
        Assert.Equal(1, GateSlots(rig.Registry.For(EnclosureOnlyHost)));
    }

    /// <summary>
    /// A cancellation of the caller's token while the body stalls, as at a stop of the director, is raised as a cancellation and is no
    /// failed request of the host: the request is counted, the host is not held and its request gate is free.
    /// </summary>
    [Fact]
    public async Task DownloadEnclosureAsync_CallerCancelled_HoldsNoHostAsync()
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        rig.Server.Script(Episode, ClipAnswer.Bytes(GeneratedMp3.Build(1)) with { HoldBody = new TaskCompletionSource().Task });
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<FetchExchange> download = rig.DownloadCancellableAsync(rig.Server.EnclosureUrl(EpisodeName), TimeSpan.FromMinutes(10), caller.Token);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        FetchState state = await rig.StateAsync(EnclosureOnlyHost);
        Assert.Null(state.BackoffUntil);
        Assert.Equal(30 * 60, state.CurrentInterval);
        Assert.Equal(2, state.RequestCount);
        Assert.Equal(1, GateSlots(rig.Registry.For(EnclosureOnlyHost)));
    }

    /// <summary>Every line about an enclosure host that is stopped, held or refused names the host, never the path or the query of the URL.</summary>
    /// <param name="scenario">What the download meets.</param>
    [Theory]
    [InlineData("stopped_earlier")]
    [InlineData("held")]
    [InlineData("robots_refused")]
    [InlineData("robots_error")]
    [InlineData("robots_disallows")]
    [InlineData("forbidden")]
    [InlineData("retry_after")]
    [InlineData("error")]
    public async Task DownloadEnclosureAsync_EachLogLineOfARefusal_NamesTheHostAsync(string scenario)
    {
        // Arrange
        using EnclosureRig rig = await EnclosureRig.StartAsync();
        FetchState seeded = FetchState.New(EnclosureOnlyHost, s_start, TimeSpan.FromMinutes(30));
        switch (scenario)
        {
            case "stopped_earlier":
                await rig.Store.WriteAsync(seeded with { StopReason = StopReasons.Http403 }, TestContext.Current.CancellationToken);
                break;
            case "held":
                await rig.Store.WriteAsync(seeded with { BackoffUntil = s_start.AddHours(1) }, TestContext.Current.CancellationToken);
                break;
            case "robots_refused":
                rig.Server.Script(Robots, ClipAnswer.Status(451));
                break;
            case "robots_error":
                rig.Server.Script(Robots, ClipAnswer.Status(503));
                break;
            case "robots_disallows":
                rig.Server.Robots = "User-agent: *\nDisallow: /episodes/\n";
                break;
            case "forbidden":
                rig.Server.Script(Episode, ClipAnswer.Status(403));
                break;
            case "retry_after":
                rig.Server.Script(Episode, new ClipAnswer(503, RetryAfter: "3600"));
                break;
            case "error":
                rig.Server.Script(Episode, ClipAnswer.Status(500));
                break;
        }

        // Act
        await rig.DownloadAsync(new Uri(rig.Server.EnclosureUrl(EpisodeName) + "?key=placeholder"));

        // Assert
        string line = Assert.Single(rig.Logs.Messages, m => !m.Contains("HTTP", StringComparison.Ordinal));
        Assert.Contains(EnclosureOnlyHost, line, StringComparison.Ordinal);
        Assert.DoesNotContain("0001", line, StringComparison.Ordinal);
        Assert.DoesNotContain("placeholder", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two hosts of one family are each requested under a fetch state of their own: each reads its robots.txt and counts only its own
    /// requests. The second has the longest name that is accepted, and its state is kept too.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_HostsOfAFamily_EachHaveTheirOwnStateAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartFamilyAsync();

        // Act
        EnclosureOutcome first = await DownloadOfFamilyAsync(rig, "https://one.cdn.example/episodes/0001.mp3");
        EnclosureOutcome second = await DownloadOfFamilyAsync(rig, "https://" + s_longestHost + Hop);

        // Assert
        Assert.Equal((true, true), (first.IsComplete, second.IsComplete));
        Assert.Equal([("one.cdn.example", Robots), ("one.cdn.example", Episode), (s_longestHost, Robots), (s_longestHost, Hop)], RequestsOf(rig));
        Assert.Equal((2, 2), ((await StateAsync(rig, "one.cdn.example"))!.RequestCount, (await StateAsync(rig, s_longestHost))!.RequestCount));
    }

    /// <summary>
    /// An enclosure on the domain of the family itself, on a name that only ends with the same letters or on an IP address gets no request,
    /// and its host gets no fetch state, which is written before a request.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    [Theory]
    [InlineData("https://cdn.example/episodes/0001.mp3")]
    [InlineData("https://notcdn.example/episodes/0001.mp3")]
    [InlineData("https://192.0.2.1/episodes/0001.mp3")]
    public async Task DownloadAsync_HostOutsideTheFamily_SendsNoRequestAsync(string url)
    {
        // Arrange
        using ProgrammeRig rig = await StartFamilyAsync();

        // Act
        EnclosureOutcome outcome = await DownloadOfFamilyAsync(rig, url);

        // Assert
        Assert.Equal(SegmentReason.DownloadFailed, outcome.Failure);
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(await StateAsync(rig, new Uri(url).Host));
    }

    /// <summary>A redirect to another host of the family is followed: that host reads its robots.txt and counts the hop.</summary>
    [Fact]
    public async Task DownloadAsync_RedirectInsideTheFamily_IsFollowedUnderTheStateOfTheHopAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartFamilyAsync();
        rig.Enclosures.Script(Episode, ClipAnswer.Redirect("https://two.cdn.example/episodes/0002.mp3"));

        // Act
        EnclosureOutcome outcome = await DownloadOfFamilyAsync(rig, "https://one.cdn.example/episodes/0001.mp3");

        // Assert
        Assert.True(outcome.IsComplete);
        Assert.Equal([("one.cdn.example", Robots), ("one.cdn.example", Episode), ("two.cdn.example", Robots), ("two.cdn.example", Hop)], RequestsOf(rig));
        Assert.Equal((2, 2), ((await StateAsync(rig, "one.cdn.example"))!.RequestCount, (await StateAsync(rig, "two.cdn.example"))!.RequestCount));
    }

    /// <summary>A redirect that leaves the family is not followed, and the host it names gets no fetch state.</summary>
    /// <param name="host">The host of the redirect.</param>
    [Theory]
    [InlineData("other.example")]
    [InlineData("cdn.example")]
    [InlineData("two.cdn.example.other.example")]
    [InlineData("192.0.2.1")]
    public async Task DownloadAsync_RedirectOutOfTheFamily_IsNotFollowedAsync(string host)
    {
        // Arrange
        using ProgrammeRig rig = await StartFamilyAsync();
        rig.Enclosures.Script(Episode, ClipAnswer.Redirect("https://" + host + "/episodes/0002.mp3"));

        // Act
        EnclosureOutcome outcome = await DownloadOfFamilyAsync(rig, "https://one.cdn.example/episodes/0001.mp3");

        // Assert
        Assert.Equal(SegmentReason.DownloadFailed, outcome.Failure);
        Assert.Equal([("one.cdn.example", Robots), ("one.cdn.example", Episode)], RequestsOf(rig));
        Assert.Null(await StateAsync(rig, host));
    }

    /// <summary>A 403 for an enclosure stops the host that answered it: its next enclosure gets no request, another host of the family still does.</summary>
    [Fact]
    public async Task DownloadAsync_ForbiddenOnOneHostOfTheFamily_StopsThatHostOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartFamilyAsync();
        rig.Enclosures.Script(Episode, ClipAnswer.Status(403));
        await DownloadOfFamilyAsync(rig, "https://one.cdn.example/episodes/0001.mp3");

        // Act
        EnclosureOutcome sameHost = await DownloadOfFamilyAsync(rig, "https://one.cdn.example/episodes/0002.mp3");
        EnclosureOutcome otherHost = await DownloadOfFamilyAsync(rig, "https://two.cdn.example/episodes/0003.mp3");

        // Assert
        Assert.Equal((SegmentReason.SourceStopped, true), (sameHost.Failure, sameHost.IsHostRefused));
        Assert.True(otherHost.IsComplete);
        Assert.Equal([("one.cdn.example", Robots), ("one.cdn.example", Episode), ("two.cdn.example", Robots), ("two.cdn.example", Third)], RequestsOf(rig));
        Assert.Equal(("http_403", null), ((await StateAsync(rig, "one.cdn.example"))!.StopReason, (await StateAsync(rig, "two.cdn.example"))!.StopReason));
    }

    /// <summary>
    /// Starts a rig whose enclosure server also answers the robots.txt requests of the hosts of the family that the tests use: the rig
    /// routes those by the configured names.
    /// </summary>
    private static Task<ProgrammeRig> StartFamilyAsync() => ProgrammeRig.StartAsync(values =>
    {
        values[FeedListSettings.EnclosureHostKey(2, 0)] = "one.cdn.example";
        values[FeedListSettings.EnclosureHostKey(2, 1)] = "two.cdn.example";
        values[FeedListSettings.EnclosureHostKey(2, 2)] = s_longestHost;
    });

    /// <summary>Downloads an enclosure of a show whose only enclosure host is the family <c>*.cdn.example</c>.</summary>
    private static async Task<EnclosureOutcome> DownloadOfFamilyAsync(ProgrammeRig rig, string url)
    {
        EpisodeRecord episode = rig.Episode(1) with { EnclosureUrl = url };
        await rig.SeedEpisodesAsync(episode).ConfigureAwait(false);
        FeedDefinition family = DirectorTestHost.PodcastShow with { EnclosureHosts = ["*.cdn.example"] };
        return await rig.Services.GetRequiredService<EnclosureDownload>().DownloadAsync(family, episode, TestSettings.NoBlock, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static List<(string Host, string Path)> RequestsOf(ProgrammeRig rig) => [.. rig.Enclosures.Requests.Select(r => (r.Header("host")!, r.Path))];

    private static Task<FetchState?> StateAsync(ProgrammeRig rig, string host) =>
        rig.Services.GetRequiredService<FetchStateStore>().ReadAsync(host, TestContext.Current.CancellationToken);

    /// <summary>
    /// The free slots of a provider's request gate, read by reflection: 1 when no download or fetch holds the gate, 0 when one does or
    /// when a download left it taken; a download on a taken gate would wait for ever, so the tests read it before they start one.
    /// </summary>
    internal static int GateSlots(FetchEtiquette provider) =>
        ((SemaphoreSlim)typeof(FetchEtiquette).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(provider)!).CurrentCount;

    /// <summary>
    /// The registry of the test feed list with the first news feed on the fake server's IP literal and the fake server's
    /// <c>localhost</c> as the podcast feed's enclosure host, the production feed and enclosure clients pinned to the server, and a
    /// state root that is deleted on dispose.
    /// </summary>
    private sealed class EnclosureRig : IDisposable
    {
        private const string EnclosurePathPrefix = "/episodes/";
        private const int RedirectLimit = 3;
        private const int MaxBodyBytes = 1 << 20;
        private static readonly TimeSpan s_timeLimit = TimeSpan.FromMinutes(10);

        private readonly ServiceProvider _services;
        private int _marks;

        private EnclosureRig(FakeClipServer server, TrackingTimeProvider time, string stateRoot, FetchEtiquetteRegistry registry, FeedDefinition feed, ServiceProvider services, ListLoggerProvider logs)
        {
            this.Server = server;
            this.Time = time;
            this.StateRoot = stateRoot;
            this.Registry = registry;
            this.Feed = feed;
            this._services = services;
            this.Store = new FetchStateStore(new StateRootPaths(stateRoot));
            this.Logs = logs;
        }

        public FakeClipServer Server { get; }

        public TrackingTimeProvider Time { get; }

        public string StateRoot { get; }

        public FetchEtiquetteRegistry Registry { get; }

        public FeedDefinition Feed { get; }

        public FetchStateStore Store { get; }

        public ListLoggerProvider Logs { get; }

        public string FeedHost => this.Feed.Url.Host;

        public int Marks => Volatile.Read(ref this._marks);

        /// <summary>Starts the rig.</summary>
        /// <param name="enclosureFault">An exception that the enclosure client throws on every request; null for none.</param>
        /// <param name="localhostFeed">True to move the second news feed (every 12 h) onto <c>localhost</c>, so it serves a feed too.</param>
        /// <returns>The rig.</returns>
        public static async Task<EnclosureRig> StartAsync(Exception? enclosureFault = null, bool localhostFeed = false)
        {
            TrackingTimeProvider time = new(s_start);
            FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken).ConfigureAwait(false);
            server.EnclosurePathPrefix = EnclosurePathPrefix;
            server.Robots = FakeClipServer.RobotsWithoutDelay;
            string stateRoot = Directory.CreateTempSubdirectory("labradio-enclosure-").FullName;
            IConfiguration configuration = TestSettings.Configuration(stateRoot, change: values =>
            {
                values[FeedListSettings.Key(0, FeedListSettings.UrlField)] = new Uri(server.Origin, HostFetchEnclosureTests.Feed).ToString();
                values[FeedListSettings.EnclosureHostKey(2, 0)] = server.LocalhostOrigin.Host;
                if (localhostFeed)
                {
                    values[FeedListSettings.Key(1, FeedListSettings.UrlField)] = new Uri(server.LocalhostOrigin, HostFetchEnclosureTests.Feed).ToString();
                }

                values[FeedSettings.InfoUrlKey] = "https://info.example/radio";
            });
            ServiceCollection services = new();
            ListLoggerProvider logs = new();
            services.AddLogging(logging => logging.AddProvider(logs));
            DirectorApp.AddFeedClient(services);
            IHttpClientBuilder enclosureClient = DirectorApp.AddEnclosureClient(services);
            if (enclosureFault is not null)
            {
                enclosureClient.AddHttpMessageHandler(() => new ProgrammeRig.ThrowingHandler(enclosureFault));
            }

            server.PinClipClient(services, FetchEtiquette.HttpClientName);
            server.PinClipClient(services, FetchEtiquette.EnclosureHttpClientName);
            ServiceProvider provider = services.BuildServiceProvider();
            IOptions<FeedListSettings> feeds = TestSettings.FeedList(configuration, time);
            FetchEtiquetteRegistry registry = new(
                feeds,
                provider.GetRequiredService<IHttpClientFactory>(),
                new FetchStateStore(new StateRootPaths(stateRoot)),
                TestSettings.Feed(configuration),
                time,
                new FixedRandom(0),
                TestSettings.CreateNewsroomStatus(time),
                provider.GetRequiredService<ILogger<FetchEtiquette>>());
            return new EnclosureRig(server, time, stateRoot, registry, feeds.Value.Feeds[0], provider, logs);
        }

        /// <summary>A small RSS 1.0 feed body.</summary>
        public static ClipAnswer FeedAnswer() => new(Body: Encoding.UTF8.GetBytes(FeedBodies.Rdf()), ContentType: "application/xml");

        /// <summary>The host a request was sent to, from its <c>Host</c> header.</summary>
        public static string HostOf(ClipRequest request) => new Uri("https://" + request.Header("host")).Host;

        /// <summary>Downloads an enclosure into memory.</summary>
        /// <param name="url">The enclosure URL.</param>
        /// <param name="timeLimit">The time limit of the download; null for 10 min.</param>
        /// <returns>The exchange.</returns>
        public Task<FetchExchange> DownloadAsync(Uri url, TimeSpan? timeLimit = null) =>
            this.DownloadCancellableAsync(url, timeLimit ?? s_timeLimit, TestContext.Current.CancellationToken);

        /// <summary>Downloads an enclosure into memory under a token of the test.</summary>
        /// <param name="url">The enclosure URL.</param>
        /// <param name="timeLimit">The time limit of the download.</param>
        /// <param name="cancellationToken">The caller's token.</param>
        /// <returns>The exchange.</returns>
        public async Task<FetchExchange> DownloadCancellableAsync(Uri url, TimeSpan timeLimit, CancellationToken cancellationToken)
        {
            using MemoryStream sink = new();
            return await this.Registry.DownloadEnclosureAsync(
                url,
                sink,
                this.MarkAsync,
                _ => true,
                (_, _) => true,
                RedirectLimit,
                MaxBodyBytes,
                timeLimit,
                cancellationToken).ConfigureAwait(false);
        }

        public Task<FeedFetch> FetchNewsFeedAsync() =>
            this.Registry.For(this.FeedHost).FetchNewsFeedAsync(this.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        public async Task<FetchState> StateAsync(string host) =>
            await this.Store.ReadAsync(host, TestContext.Current.CancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No fetch state was written.");

        public void Dispose()
        {
            this.Registry.Dispose();
            this._services.Dispose();
            this.Time.Dispose();
            this.Server.Dispose();
            Directory.Delete(this.StateRoot, recursive: true);
        }

        private Task MarkAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._marks);
            return Task.CompletedTask;
        }
    }
}
