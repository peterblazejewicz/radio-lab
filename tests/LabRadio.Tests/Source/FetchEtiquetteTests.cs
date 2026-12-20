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

    /// <summary>The User-Agent is <c>LabRadio/&lt;major.minor.patch&gt; (+&lt;info-url&gt;)</c> on every request.</summary>
    [Fact]
    public async Task FetchFeedAsync_InfoUrlSet_SendsUserAgentWithCommentAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[InfoUrlKey] = "https://info.example/radio");

        // Act
        await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.All(rig.Server.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+ \(\+https://info\.example/radio\)$", r.Header("user-agent")));
    }

    /// <summary>With the info URL unset the User-Agent is the product alone, with no <c>+&lt;commit&gt;</c> suffix.</summary>
    [Fact]
    public async Task FetchFeedAsync_InfoUrlUnset_SendsUserAgentWithoutCommentAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values.Remove(InfoUrlKey));

        // Act
        await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.All(rig.Server.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+$", r.Header("user-agent")));
    }

    /// <summary><c>Accept-Encoding: gzip</c> is sent and a gzip body is read.</summary>
    [Fact]
    public async Task FetchFeedAsync_GzipBody_AsksForGzipAndReadsItAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Feed() with { Gzip = true });

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("gzip", Assert.Single(rig.Server.RequestsTo(Feed)).Header("accept-encoding"), StringComparison.Ordinal);
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(10, fetch.Document!.Items.Count);
    }

    /// <summary>The next fetch is 180 min × uniform(0.9, 1.1) after the attempt; the factor 0.9 gives 162 min with no floor.</summary>
    [Theory]
    [InlineData(0.0, 162)]
    [InlineData(0.5, 180)]
    public async Task FetchFeedAsync_NoTtlNorSyn_WaitsTheJitteredIntervalAsync(double sample, int expectedMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf()));

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(sample)).FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(expectedMinutes), fetch.NextFetchAt);
        Assert.Equal(s_start.AddMinutes(expectedMinutes), (await rig.StateAsync()).NextFetchAt);
    }

    /// <summary>Jitter first, then the clamp: a <c>syn</c> period of 180 min gives 180, not 162; a <c>ttl</c> of 240 gives 240.</summary>
    [Theory]
    [InlineData(null, "daily", 8, 180)]
    [InlineData(240, null, null, 240)]
    [InlineData(20, "hourly", 3, 162)]
    public async Task FetchFeedAsync_TtlOrSynFloor_ClampsTheJitteredIntervalAsync(int? ttl, string? period, int? frequency, int expectedMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttl, period, frequency)));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(expectedMinutes), fetch.NextFetchAt);
    }

    /// <summary>Stored validators are sent as <c>If-None-Match</c> and <c>If-Modified-Since</c>; a 304 changes nothing.</summary>
    [Fact]
    public async Task FetchFeedAsync_StoredValidators_SendsThemAndA304ChangesNothingAsync()
    {
        // Arrange
        const string ETag = "\"v1\"";
        const string LastModified = "Tue, 15 Dec 2026 05:00:00 GMT";
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Feed() with { ETag = ETag, LastModified = LastModified }, FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        FetchState before = await rig.StateAsync();
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(rig.Server.RequestsTo(Feed)[0].Header("if-none-match"));
        FeedRequest conditional = rig.Server.RequestsTo(Feed)[1];
        Assert.Equal(ETag, conditional.Header("if-none-match"));
        Assert.Equal(LastModified, conditional.Header("if-modified-since"));
        Assert.Equal(FeedFetchKind.NotModified, second.Kind);
        Assert.Null(second.Document);
        FetchState after = await rig.StateAsync();
        Assert.Equal(ETag, after.Validators[rig.Feed.Url.ToString()].Etag);
        Assert.Equal(LastModified, after.Validators[rig.Feed.Url.ToString()].LastModified);
        Assert.Equal(before.FeedFloor, after.FeedFloor);
        Assert.Equal(first.NextFetchAt.AddMinutes(162), second.NextFetchAt);
    }

    /// <summary><c>Retry-After</c> in seconds or as an HTTP date is waited, capped at 24 h, and never under 30 min.</summary>
    [Theory]
    [InlineData("7200", 120)]
    [InlineData("Tue, 15 Dec 2026 09:00:00 GMT", 180)]
    [InlineData("172800", 1440)]
    [InlineData("600", 30)]
    public async Task FetchFeedAsync_RetryAfter_WaitsItCappedAndFlooredAsync(string retryAfter, int expectedMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(503) with { RetryAfter = retryAfter });

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(expectedMinutes), fetch.NextFetchAt);
        Assert.Equal(10800, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>With a feed <c>ttl</c> of 60 min, a <c>Retry-After</c> of 600 s gives 60 min.</summary>
    [Fact]
    public async Task FetchFeedAsync_RetryAfterUnderTtl_WaitsTheTtlAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 60)), FeedAnswer.Status(503) with { RetryAfter = "600" });
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(first.NextFetchAt.AddMinutes(60), second.NextFetchAt);
    }

    /// <summary>An error without <c>Retry-After</c> doubles the interval up to 24 h; a 200 or a 304 resets it.</summary>
    [Fact]
    public async Task FetchFeedAsync_ErrorsThenSuccess_DoublesUpTo24HoursThenResetsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(500), FeedAnswer.Status(500), FeedAnswer.Status(500), FeedAnswer.Status(500), FeedAnswer.Feed(), FeedAnswer.Status(500), FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        List<TimeSpan> waits = [];
        List<double> intervals = [];

        // Act
        for (int attempt = 0; attempt < 7; attempt++)
        {
            DateTimeOffset at = rig.Time.GetUtcNow();
            FeedFetch fetch = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
            waits.Add(fetch.NextFetchAt - at);
            intervals.Add((await rig.StateAsync()).CurrentInterval);
            rig.Time.SetUtcNow(fetch.NextFetchAt);
        }

        // Assert
        Assert.Equal(
            [TimeSpan.FromMinutes(360), TimeSpan.FromMinutes(720), TimeSpan.FromMinutes(1440), TimeSpan.FromMinutes(1440), TimeSpan.FromMinutes(162), TimeSpan.FromMinutes(360), TimeSpan.FromMinutes(162)],
            waits);
        Assert.Equal([21600, 43200, 86400, 86400, 10800, 21600, 10800], intervals);
    }

    /// <summary>The feed floor (<c>ttl</c> 480 min) also floors the backoff wait: a 500 after it waits 480 min, not 360.</summary>
    [Fact]
    public async Task FetchFeedAsync_ErrorAfterTtlFeed_WaitsTheFeedFloorAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 480)), FeedAnswer.Status(500));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch fetched = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(fetched.NextFetchAt);

        // Act
        FeedFetch failed = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(480), fetched.NextFetchAt);
        Assert.Equal(FeedFetchKind.Failed, failed.Kind);
        Assert.Equal(s_start.AddMinutes(960), failed.NextFetchAt);
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>
    /// A <c>Retry-After</c> sets <c>backoff_until</c> to its end, capped at 24 h and not floored; the next fetch is never earlier: a
    /// <c>Retry-After</c> of 600 s holds 10 min and the next fetch waits the 30 min floor.
    /// </summary>
    [Theory]
    [InlineData("7200", 120, 120)]
    [InlineData("172800", 1440, 1440)]
    [InlineData("600", 10, 30)]
    public async Task FetchFeedAsync_RetryAfter_SetsBackoffUntilAsync(string retryAfter, int backoffMinutes, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(503) with { RetryAfter = retryAfter });

        // Act
        await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddMinutes(backoffMinutes), state.BackoffUntil);
        Assert.Equal(s_start.AddMinutes(nextMinutes), state.NextFetchAt);
    }

    /// <summary>A robots.txt <c>Retry-After</c> of 18 h sets <c>backoff_until</c> to its end, and the next fetch is at that end.</summary>
    [Fact]
    public async Task FetchFeedAsync_RobotsRetryAfter_SetsBackoffUntilAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false);
        rig.Server.Script(Robots, FeedAnswer.Status(429) with { RetryAfter = "64800" });

        // Act
        await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(s_start.AddHours(18), state.BackoffUntil);
        Assert.Equal(s_start.AddHours(18), state.NextFetchAt);
    }

    /// <summary>
    /// An error without <c>Retry-After</c> sets <c>backoff_until</c> to the end of the doubled interval, not floored: 360 min; after
    /// a feed with a <c>ttl</c> of 480 min the next fetch waits the feed floor, later than <c>backoff_until</c>.
    /// </summary>
    [Theory]
    [InlineData(null, 360, 360)]
    [InlineData(480, 360, 480)]
    public async Task FetchFeedAsync_ErrorWithoutRetryAfter_SetsBackoffUntilToTheDoubledIntervalAsync(int? ttl, int backoffMinutes, int nextMinutes)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttl)), FeedAnswer.Status(500));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch fetched = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(fetched.NextFetchAt);

        // Act
        await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(fetched.NextFetchAt.AddMinutes(backoffMinutes), state.BackoffUntil);
        Assert.Equal(fetched.NextFetchAt.AddMinutes(nextMinutes), state.NextFetchAt);
    }

    /// <summary>A robots.txt answer that allows no request and gives no hold keeps the <c>backoff_until</c> that the state already had.</summary>
    [Fact]
    public async Task FetchFeedAsync_RobotsErrorWithoutHold_KeepsTheStoredBackoffUntilAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false);
        DateTimeOffset held = s_start.AddHours(1);
        FetchState seeded = (await rig.StateAsync()) with { BackoffUntil = held };
        await rig.Store.WriteAsync(seeded, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, FeedAnswer.Status(500));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal(held, (await rig.StateAsync()).BackoffUntil);
    }

    /// <summary>A 200, or a 304, after a backoff clears <c>backoff_until</c>.</summary>
    [Theory]
    [InlineData(200)]
    [InlineData(304)]
    public async Task FetchFeedAsync_SuccessAfterBackoff_ClearsBackoffUntilAsync(int status)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(500), status == 200 ? FeedAnswer.Feed() : FeedAnswer.Status(304));
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch failed = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        DateTimeOffset? held = (await rig.StateAsync()).BackoffUntil;
        rig.Time.SetUtcNow(failed.NextFetchAt);

        // Act
        await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(360), held);
        Assert.Null((await rig.StateAsync()).BackoffUntil);
    }

    /// <summary>A stored feed floor of 240 min also floors the wait after robots.txt disallows the feed: 240 min, not 162.</summary>
    [Fact]
    public async Task FetchFeedAsync_RobotsDisallowsWithFeedFloor_WaitsTheFeedFloorAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 0, robotsFresh: false, feedFloor: 14400);
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nDisallow: /\n"));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(240), fetch.NextFetchAt);
    }

    /// <summary>A 200 body that is not a readable feed (no XML, or a DTD) is an error: the interval doubles.</summary>
    [Theory]
    [InlineData("not a feed")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e \"v\">]><x>&e;</x>")]
    public async Task FetchFeedAsync_UnreadableBody_DoublesTheIntervalAsync(string body)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(body));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal(s_start.AddMinutes(360), fetch.NextFetchAt);
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>A 403 or 451 stops the source, logs the reason once, and no request is sent after a restart.</summary>
    [Theory]
    [InlineData(403, "http_403")]
    [InlineData(451, "http_451")]
    public async Task FetchFeedAsync_StopStatus_StopsAndStaysStoppedAfterRestartAsync(int status, string reason)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(status));
        FeedFetch first = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        int requests = rig.Server.Requests.Count;
        int reasonLines = rig.Logs.Messages.Count(m => m.Contains(reason, StringComparison.Ordinal));
        rig.Time.Advance(TimeSpan.FromDays(2));

        // Act
        FeedFetch afterRestart = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Stopped, first.Kind);
        Assert.Equal(1, reasonLines);
        Assert.Equal(reason, (await rig.StateAsync()).StopReason);
        Assert.Equal(FeedFetchKind.Stopped, afterRestart.Kind);
        Assert.Equal(requests, rig.Server.Requests.Count);
    }

    /// <summary>
    /// After 20 requests to the host in the UTC day no request is sent until the next UTC day; at 10:00 UTC the next UTC
    /// midnight is later than the normal next fetch, so it is returned and stored.
    /// </summary>
    [Fact]
    public async Task FetchFeedAsync_TwentyRequestsToday_SendsNoRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 19, robotsFresh: true);
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch twentieth = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        DateTimeOffset midnight = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);

        // Act
        FeedFetch capped = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, twentieth.Kind);
        Assert.Equal(FeedFetchKind.Capped, capped.Kind);
        Assert.Single(rig.Server.Requests);
        FetchState state = await rig.StateAsync();
        Assert.Equal(20, state.RequestCount);
        Assert.Equal(midnight, capped.NextFetchAt);
        Assert.Equal(midnight, state.NextFetchAt);
    }

    /// <summary>
    /// The robots.txt request counts against the cap. At 23:50 UTC the attempt it stops waits the normal next fetch, because
    /// that ends after the next UTC midnight: 162 min after the robots.txt request, or the stored feed floor of 240 min when the cap
    /// already stops the robots.txt request.
    /// </summary>
    [Theory]
    [InlineData(19, 0, 1, 2, 32)]
    [InlineData(20, 14400, 0, 3, 50)]
    public async Task FetchFeedAsync_RobotsRequestReachesCap_SendsNoFeedRequestAsync(int seededCount, int feedFloor, int expectedRobotsRequests, int expectedHour, int expectedMinute)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: seededCount, robotsFresh: false, feedFloor: feedFloor);
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero));
        DateTimeOffset expectedNext = new(2026, 12, 16, expectedHour, expectedMinute, 0, TimeSpan.Zero);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0)).FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Capped, fetch.Kind);
        Assert.Equal(Enumerable.Repeat(Robots, expectedRobotsRequests), rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(expectedNext, fetch.NextFetchAt);
        Assert.Equal(expectedNext, (await rig.StateAsync()).NextFetchAt);
    }

    /// <summary>
    /// Each redirect hop counts against the cap. At 23:50 UTC a hop stopped by the cap waits the normal next fetch, as a
    /// fetch does, because it ends after the next UTC midnight: 162 min, or the stored feed floor of 240 min.
    /// </summary>
    [Theory]
    [InlineData(18, 0, 2, "Fetched", 2, 32)]
    [InlineData(19, 0, 1, "Capped", 2, 32)]
    [InlineData(19, 14400, 1, "Capped", 3, 50)]
    public async Task FetchFeedAsync_RedirectHops_CountAgainstCapAsync(int seededCount, int feedFloor, int expectedRequests, string expectedKind, int expectedHour, int expectedMinute)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: seededCount, robotsFresh: true, feedFloor: feedFloor);
        rig.Server.Script(Feed, FeedAnswer.Redirect(RedirectTarget));
        rig.Server.Script(RedirectTarget, FeedAnswer.Feed());
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero));
        DateTimeOffset expectedNext = new(2026, 12, 16, expectedHour, expectedMinute, 0, TimeSpan.Zero);

        // Act
        FeedFetch fetch = await rig.Etiquette(new FixedRandom(0)).FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        FetchState state = await rig.StateAsync();
        Assert.Equal(expectedKind, fetch.Kind.ToString());
        Assert.Equal(expectedRequests, rig.Server.Requests.Count);
        Assert.Equal(20, state.RequestCount);
        Assert.Equal(expectedNext, fetch.NextFetchAt);
        Assert.Equal(expectedNext, state.NextFetchAt);
    }

    /// <summary>The count starts again on a new UTC day.</summary>
    [Fact]
    public async Task FetchFeedAsync_CapReachedYesterday_SendsRequestTodayAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await SeedAsync(rig, requestCount: 20, robotsFresh: true, requestDay: new DateOnly(2026, 12, 14));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        FetchState state = await rig.StateAsync();
        Assert.Equal(new DateOnly(2026, 12, 15), state.RequestDay);
        Assert.Equal(1, state.RequestCount);
    }

    /// <summary>Robots.txt that disallows the feed path for <c>*</c> or for <c>LabRadio</c> gives no feed request.</summary>
    [Theory]
    [InlineData("User-agent: *\nDisallow: /rss\n")]
    [InlineData("User-agent: *\nAllow: /\n\nUser-agent: LabRadio\nDisallow: /\n")]
    [InlineData("\uFEFFUser-agent: *\nDisallow: /\n")]
    public async Task FetchFeedAsync_RobotsDisallows_SendsNoFeedRequestAsync(string robots)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Text(robots));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(s_start.AddMinutes(162), fetch.NextFetchAt);
    }

    /// <summary>Robots.txt is read again 24 h after it was read, not before.</summary>
    [Fact]
    public async Task FetchFeedAsync_RobotsCache_IsReadAgainAfter24HoursAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        FetchEtiquette etiquette = rig.Etiquette();
        FeedFetch first = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);
        await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(s_start.AddHours(24));

        // Act
        await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, Feed, Feed, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>A 4xx robots.txt allows the feed.</summary>
    [Fact]
    public async Task FetchFeedAsync_Robots4xx_AllowsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, FeedAnswer.Status(404));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>A 5xx or a transport error on robots.txt disallows the feed until the next read, which is the next attempt.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchFeedAsync_RobotsUnreachable_DisallowsUntilNextReadAsync(bool abort)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Robots, abort ? new FeedAnswer(Abort: true) : FeedAnswer.Status(503));
        FetchEtiquette etiquette = rig.Etiquette();

        // Act
        FeedFetch first = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);
        FeedFetch second = await etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, first.Kind);
        Assert.Equal(s_start.AddMinutes(162), first.NextFetchAt);
        Assert.Equal(FeedFetchKind.Fetched, second.Kind);
        Assert.Equal([Robots, Robots, Feed], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>Each request is counted and the count written before the request is sent, so a crash cannot lose it.</summary>
    [Fact]
    public async Task FetchFeedAsync_OpenRequest_IsAlreadyCountedInTheStateAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Feed, FeedAnswer.Feed() with { Hold = release.Task });
        Task<FeedFetch> fetch = rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        FetchState whileOpen = await rig.StateAsync();
        release.SetResult();
        await fetch.ConfigureAwait(true);

        // Assert
        Assert.Equal(2, whileOpen.RequestCount);
        Assert.Equal(new DateOnly(2026, 12, 15), whileOpen.RequestDay);
    }

    /// <summary>
    /// One request at a time per host: a second attempt started while the first request is open sends no request and finds
    /// the feed not due. Limit: the test releases the first request just after it starts the second attempt, so without the lock this
    /// test fails only when the second attempt reads the fetch state before the first attempt writes its result.
    /// </summary>
    [Fact]
    public async Task FetchFeedAsync_TwoAttemptsAtOnce_SendsOneRequestAtATimeAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Feed, FeedAnswer.Feed() with { Hold = release.Task });
        FetchEtiquette etiquette = rig.Etiquette();
        Task<FeedFetch> first = etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        Task<FeedFetch> second = etiquette.FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        release.SetResult();
        FeedFetch firstFetch = await first.ConfigureAwait(true);
        FeedFetch secondFetch = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(1, rig.Server.MaxInFlight);
        Assert.Equal(FeedFetchKind.Fetched, firstFetch.Kind);
        Assert.Equal(FeedFetchKind.NotDue, secondFetch.Kind);
        Assert.Single(rig.Server.RequestsTo(Feed));
    }

    /// <summary>The feed floor, the validators, the robots cache and the daily count survive a restart.</summary>
    [Fact]
    public async Task FetchFeedAsync_Restart_KeepsFloorValidatorsRobotsAndCountAsync()
    {
        // Arrange
        const string ETag = "\"v7\"";
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Text(FeedBodies.Rdf(ttlMinutes: 240)) with { ETag = ETag }, FeedAnswer.Status(304));
        FeedFetch first = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(first.NextFetchAt);

        // Act
        FeedFetch second = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(240), first.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotModified, second.Kind);
        Assert.Equal(first.NextFetchAt.AddMinutes(240), second.NextFetchAt);
        Assert.Equal(ETag, rig.Server.RequestsTo(Feed)[1].Header("if-none-match"));
        Assert.Equal([Robots, Feed, Feed], rig.Server.Requests.Select(r => r.Path));
        FetchState state = await rig.StateAsync();
        Assert.Equal(3, state.RequestCount);
        Assert.Equal(14400, state.FeedFloor);
    }

    /// <summary>A backoff end survives a restart: no request before it.</summary>
    [Fact]
    public async Task FetchFeedAsync_RestartDuringBackoff_WaitsForTheBackoffEndAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Status(500));
        FeedFetch failed = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        int requests = rig.Server.Requests.Count;
        rig.Time.SetUtcNow(s_start.AddMinutes(359));

        // Act
        FeedFetch early = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_start.AddMinutes(360), failed.NextFetchAt);
        Assert.Equal(FeedFetchKind.NotDue, early.Kind);
        Assert.Equal(s_start.AddMinutes(360), early.NextFetchAt);
        Assert.Equal(requests, rig.Server.Requests.Count);
    }

    /// <summary>Only the feed URL and robots.txt are requested.</summary>
    [Fact]
    public async Task FetchFeedAsync_NormalFetch_RequestsOnlyRobotsAndFeedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();

        // Act
        await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.All(rig.Server.Requests, r => Assert.Equal("https", r.Scheme));
    }

    /// <summary>A redirect to another host or to a non-<c>https</c> URL is refused; nothing more is requested.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchFeedAsync_RedirectOffTheFeedHost_IsRefusedAsync(bool otherHost)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        Uri target = otherHost
            ? new UriBuilder(rig.Server.FeedUrl) { Host = "localhost" }.Uri
            : new Uri(rig.Server.HttpBaseUrl, "rss");
        rig.Server.Script(Feed, FeedAnswer.Redirect(target.ToString()));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Equal([Robots, Feed], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(21600, (await rig.StateAsync()).CurrentInterval);
    }

    /// <summary>A redirect to <c>https</c> on the feed host is followed.</summary>
    [Fact]
    public async Task FetchFeedAsync_RedirectOnTheFeedHost_IsFollowedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(Feed, FeedAnswer.Redirect(new Uri(rig.Server.BaseUrl, "rss2").ToString()));
        rig.Server.Script(RedirectTarget, FeedAnswer.Feed());

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal([Robots, Feed, RedirectTarget], rig.Server.Requests.Select(r => r.Path));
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
