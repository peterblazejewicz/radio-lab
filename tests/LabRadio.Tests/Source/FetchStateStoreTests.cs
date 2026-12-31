// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>A fetch state file written by an earlier build reads back whole, so a stored stop survives a deploy.</summary>
public sealed class FetchStateStoreTests
{
    private const string ValidatedUrl = "https://feed.example/rss";
    private const string RobotsBody = "User-agent: *\nAllow: /\n";

    /// <summary>A literal host state file with a stop reads back with every field, and the etiquette sends no request for it.</summary>
    [Fact]
    public async Task ReadAsync_StoppedHostFile_ReadsEveryFieldAndSendsNoRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string folder = Path.Combine(rig.StateRoot, "source", "hosts");
        Directory.CreateDirectory(folder);
        string json = """
            {"host":"HOST","stop_reason":"http_403","next_fetch_at":"2026-12-15T09:00:00+00:00","current_interval":21600,"feed_floor":3600,"request_day":"2026-12-15","request_count":7,"robots":{"fetched_at":"2026-12-15T05:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{"https://feed.example/rss":{"etag":"\"v1\"","last_modified":"Mon, 14 Dec 2026 23:00:00 GMT"}}}
            """.Replace("HOST", rig.Host, StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(folder, rig.Host + ".json"), json, TestContext.Current.CancellationToken);

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Equal(rig.Host, state.Host);
        Assert.Equal("http_403", state.StopReason);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), state.NextFetchAt);
        Assert.Equal(21600, state.CurrentInterval);
        Assert.Equal(3600, state.FeedFloor);
        Assert.Equal(new DateOnly(2026, 12, 15), state.RequestDay);
        Assert.Equal(7, state.RequestCount);
        Assert.NotNull(state.Robots);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero), state.Robots.FetchedAt);
        Assert.Equal(RobotsStatus.Rules, state.Robots.Status);
        Assert.Equal(RobotsBody, state.Robots.Body);
        FeedValidators validators = Assert.Single(state.Validators, v => v.Key == ValidatedUrl).Value;
        Assert.Equal("\"v1\"", validators.Etag);
        Assert.Equal("Mon, 14 Dec 2026 23:00:00 GMT", validators.LastModified);
        Assert.Equal(FeedFetchKind.Stopped, fetch.Kind);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>A literal host state file without the good read, the failure time and the request spacing reads them as null.</summary>
    [Fact]
    public async Task ReadAsync_HostFileWithoutRobotsDecisionFields_ReadsThemAsNullAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string json = """
            {"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-15T09:00:00+00:00","current_interval":10800,"feed_floor":0,"request_day":"2026-12-15","request_count":2,"robots":{"fetched_at":"2026-12-15T05:00:00+00:00","status":"unreachable","body":null},"validators":{}}
            """.Replace("HOST", rig.Host, StringComparison.Ordinal);
        await WriteAsync(rig, json);

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Equal(new RobotsCache(new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero), RobotsStatus.Unreachable, null), state.Robots);
        Assert.Null(state.RobotsGoodRead);
        Assert.Null(state.RobotsFailedAt);
        Assert.Null(state.NextRequestAt);
    }

    /// <summary>A literal host state file with the good read, the failure time and the request spacing reads them back.</summary>
    [Fact]
    public async Task ReadAsync_HostFileWithRobotsDecisionFields_ReadsThemAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string json = """
            {"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-20T09:00:00+00:00","current_interval":10800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,"robots":{"fetched_at":"2026-12-20T06:00:00+00:00","status":"unreachable","body":null},"robots_good_read":{"fetched_at":"2026-12-19T06:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"robots_failed_at":"2026-12-20T05:00:00+00:00","next_request_at":"2026-12-20T06:00:01+00:00","validators":{}}
            """.Replace("HOST", rig.Host, StringComparison.Ordinal);
        await WriteAsync(rig, json);

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Equal(new RobotsCache(new DateTimeOffset(2026, 12, 19, 6, 0, 0, TimeSpan.Zero), RobotsStatus.Rules, RobotsBody), state.RobotsGoodRead);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 5, 0, 0, TimeSpan.Zero), state.RobotsFailedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 6, 0, 1, TimeSpan.Zero), state.NextRequestAt);
    }

    /// <summary>A literal host state file with the backoff hold round-trips with it, and the same file without the field reads it as null.</summary>
    [Fact]
    public async Task ReadAsync_HostFileWithBackoffUntil_RoundTripsItAndReadsAbsenceAsNullAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        const string WithBackoff = """{"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-21T06:12:00+00:00","current_interval":1800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,"robots":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"robots_good_read":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"robots_failed_at":null,"next_request_at":"2026-12-20T06:41:30+00:00","backoff_until":"2026-12-20T07:11:00+00:00","validators":{"https://feed.example/rss":{"etag":"\"abc\"","last_modified":null}}}""";
        const string WithoutBackoff = """{"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-21T06:12:00+00:00","current_interval":1800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,"robots":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{}}""";
        await WriteAsync(rig, WithBackoff.Replace("HOST", rig.Host, StringComparison.Ordinal));

        // Act
        FetchState? held = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        await rig.Store.WriteAsync(held!, TestContext.Current.CancellationToken);
        string written = await File.ReadAllTextAsync(Path.Combine(rig.StateRoot, "source", "hosts", rig.Host + ".json"), TestContext.Current.CancellationToken);
        FetchState? back = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        await WriteAsync(rig, WithoutBackoff.Replace("HOST", rig.Host, StringComparison.Ordinal));
        FetchState? free = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(held);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 7, 11, 0, TimeSpan.Zero), held.BackoffUntil);
        Assert.Contains("\"backoff_until\":\"2026-12-20T07:11:00+00:00\"", written, StringComparison.Ordinal);
        Assert.Equal(held.BackoffUntil, back?.BackoffUntil);
        Assert.NotNull(free);
        Assert.Null(free.BackoffUntil);
    }

    /// <summary>A literal host state file with the last request time and outcome round-trips byte for byte.</summary>
    [Fact]
    public async Task WriteAsync_HostFileWithLastRequest_RoundTripsItAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        const string WithLastRequest = """{"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-21T06:12:00+00:00","current_interval":1800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,"robots":null,"validators":{},"robots_good_read":null,"robots_failed_at":null,"next_request_at":null,"backoff_until":null,"last_request_at":"2026-12-20T06:41:30+00:00","last_outcome":"503"}""";
        string json = WithLastRequest.Replace("HOST", rig.Host, StringComparison.Ordinal);
        await WriteAsync(rig, json);

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        await rig.Store.WriteAsync(state!, TestContext.Current.CancellationToken);
        string written = await File.ReadAllTextAsync(Path.Combine(rig.StateRoot, "source", "hosts", rig.Host + ".json"), TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 6, 41, 30, TimeSpan.Zero), state.LastRequestAt);
        Assert.Equal("503", state.LastOutcome);
        Assert.Equal(json, written);
    }

    /// <summary>A literal host state file of an earlier build without the last request time and outcome reads both as null.</summary>
    [Fact]
    public async Task ReadAsync_M3HostFile_ReadsLastRequestFieldsAsNullAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        const string M3File = """{"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-21T06:12:00+00:00","current_interval":1800,"feed_floor":0,"request_day":"2026-12-20","request_count":3,"robots":{"fetched_at":"2026-12-20T06:10:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{}}""";
        await WriteAsync(rig, M3File.Replace("HOST", rig.Host, StringComparison.Ordinal));

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Null(state.LastRequestAt);
        Assert.Null(state.LastOutcome);
    }

    /// <summary>
    /// The state of a podcast feed of the tenth build, which names the programme day of its last request, reads with the times and the outcome
    /// and without a block; the next write names no day, and a block once there was a fetch for one.
    /// </summary>
    [Fact]
    public async Task ReadAsync_PodcastFeedOfTheTenthBuild_ReadsWithoutABlockAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        const string Url = "https://podcast.example/rss";
        const string TenthBuildFile = """{"host":"HOST","stop_reason":null,"next_fetch_at":"2026-12-31T06:30:00+00:00","current_interval":86400,"feed_floor":3600,"request_day":"2026-12-30","request_count":3,"robots":null,"validators":{},"feeds":{"https://podcast.example/rss":{"next_fetch_at":"2026-12-31T06:30:00+00:00","feed_floor":3600,"last_programme_day":"2026-12-30","last_request_at":"2026-12-30T06:30:00+00:00","last_outcome":"200"}}}""";
        await WriteAsync(rig, TenthBuildFile.Replace("HOST", rig.Host, StringComparison.Ordinal));

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        FeedFetchState? feed = state?.Feed(Url);
        await rig.Store.WriteAsync(state!.WithFeed(Url, feed! with { LastFetchFor = "2026-12-31T0700" }), TestContext.Current.CancellationToken);
        string written = await File.ReadAllTextAsync(Path.Combine(rig.StateRoot, "source", "hosts", rig.Host + ".json"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new FeedFetchState(new DateTimeOffset(2026, 12, 31, 6, 30, 0, TimeSpan.Zero), 3600, LastRequestAt: new DateTimeOffset(2026, 12, 30, 6, 30, 0, TimeSpan.Zero), LastOutcome: "200"),
            feed);
        Assert.Contains("\"feed_floor\":3600,\"last_fetch_for\":\"2026-12-31T0700\",\"last_request_at\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("last_programme_day", written, StringComparison.Ordinal);
    }

    private static async Task WriteAsync(FeedRig rig, string json)
    {
        string folder = Path.Combine(rig.StateRoot, "source", "hosts");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, rig.Host + ".json"), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
