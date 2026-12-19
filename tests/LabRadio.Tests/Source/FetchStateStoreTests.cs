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
        FeedFetch fetch = await rig.Etiquette().FetchFeedAsync(TestContext.Current.CancellationToken);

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

    private static async Task WriteAsync(FeedRig rig, string json)
    {
        string folder = Path.Combine(rig.StateRoot, "source", "hosts");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, rig.Host + ".json"), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
