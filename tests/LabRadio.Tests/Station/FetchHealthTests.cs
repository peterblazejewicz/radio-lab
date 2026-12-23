// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>Tests for the fetch health of the configured feeds and enclosure hosts, read from the host state files.</summary>
public sealed class FetchHealthTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly s_today = new(2026, 12, 15);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-fetch-health-").FullName;

    /// <summary>
    /// Each feed of the list, in list order, gives its id, role, enabled flag and host state; a count of another UTC day is 0; a host
    /// with no state file is not stopped and has no request.
    /// </summary>
    [Fact]
    public async Task ReadAsync_HostStates_GiveEachFeedItsStateAsync()
    {
        // Arrange
        DateTimeOffset lastRequest = s_now - TimeSpan.FromHours(2);
        DateTimeOffset backoff = s_now + TimeSpan.FromHours(1);
        await this.WriteAsync(State("feed.example", s_today, 3) with { LastRequestAt = lastRequest, LastOutcome = "503", BackoffUntil = backoff });
        await this.WriteAsync(State("news.example", s_today.AddDays(-1), 9) with { LastRequestAt = lastRequest, LastOutcome = "200" });
        FetchHealth health = this.Create(v => v[FeedListSettings.Key(1, FeedListSettings.EnabledField)] = "false");

        // Act
        (IReadOnlyList<FeedHealth> feeds, _) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new FeedHealth("mainichi-en", FeedRole.News, true, false, null, lastRequest, "503", backoff, 3, 20),
                new FeedHealth("nippon-en", FeedRole.News, false, false, null, lastRequest, "200", null, 0, 20),
                new FeedHealth("radio-podcast-en", FeedRole.Podcast, true, false, null, null, null, null, 0, 20),
            ],
            feeds);
    }

    /// <summary>Each enclosure host of the podcast feed is named by the feed and its index, with its own host state.</summary>
    [Fact]
    public async Task ReadAsync_EnclosureHosts_AreNamedByFeedAndIndexAsync()
    {
        // Arrange
        await this.WriteAsync(State("media.example", s_today, 4) with { StopReason = "http_451", LastOutcome = "451", LastRequestAt = s_now });
        FetchHealth health = this.Create(v => v[FeedListSettings.Key(2, FeedListSettings.EnclosureHostsField) + ":1"] = "cdn.example");

        // Act
        (_, IReadOnlyList<EnclosureHostHealth> hosts) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new EnclosureHostHealth("radio-podcast-en", 0, true, "http_451", s_now, "451", null, 4, 20),
                new EnclosureHostHealth("radio-podcast-en", 1, false, null, null, null, null, 0, 20),
            ],
            hosts);
    }

    /// <summary>The result names no host: neither a feed host nor an enclosure host appears in its JSON.</summary>
    [Fact]
    public async Task ReadAsync_AnyState_HoldsNoHostNameAsync()
    {
        // Arrange
        await this.WriteAsync(State("feed.example", s_today, 1));
        await this.WriteAsync(State("media.example", s_today, 1));
        FetchHealth health = this.Create();

        // Act
        (IReadOnlyList<FeedHealth> feeds, IReadOnlyList<EnclosureHostHealth> hosts) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        string json = JsonSerializer.Serialize(feeds, RecordJson.Options) + JsonSerializer.Serialize(hosts, RecordJson.Options);
        foreach (string name in new[] { "feed.example", "news.example", "podcast.example", "media.example" })
        {
            Assert.DoesNotContain(name, json, StringComparison.Ordinal);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    private static FetchState State(string host, DateOnly day, int count) =>
        new(host, null, s_now, 10800, 0, day, count, null, new Dictionary<string, FeedValidators>());

    private Task WriteAsync(FetchState state) =>
        new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);

    private FetchHealth Create(Action<Dictionary<string, string?>>? change = null)
    {
        FakeTimeProvider time = new(s_now);
        return new FetchHealth(TestSettings.FeedList(TestSettings.Configuration(this._stateRoot, change: change), time), new FetchStateStore(new StateRootPaths(this._stateRoot)), time);
    }
}
