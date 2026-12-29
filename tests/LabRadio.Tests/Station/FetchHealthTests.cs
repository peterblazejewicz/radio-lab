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
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="FetchHealthTests"/> class.</summary>
    public FetchHealthTests() => this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));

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
        await this.WriteAsync(State("feed.example", s_today, 3) with { LastRequestAt = lastRequest, LastOutcome = "503", BackoffUntil = backoff, Validators = WithValidators("https://feed.example/rss") });
        await this.WriteAsync(State("news.example", s_today.AddDays(-1), 9) with { LastRequestAt = lastRequest, LastOutcome = "200", Validators = WithValidators("https://news.example/rss") });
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
        FetchHealth health = this.Create(v => v[FeedListSettings.EnclosureHostKey(2, 1)] = "cdn.example");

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

    /// <summary>
    /// Two feeds on one host give the last request and the outcome of the feed itself, and the stop, the hold and the count of the host; a
    /// feed that was never requested has no last request, also when its host was asked for another feed.
    /// </summary>
    [Fact]
    public async Task ReadAsync_FeedsOnOneHost_GiveTheLastRequestOfEachFeedAsync()
    {
        // Arrange
        DateTimeOffset backoff = s_now + TimeSpan.FromHours(1);
        Dictionary<string, FeedFetchState> entries = new()
        {
            ["https://feed.example/rss"] = new(s_now, 0, LastRequestAt: s_now.AddHours(-2), LastOutcome: "304"),
            ["https://feed.example/podcast.xml"] = new(s_now, 0, LastRequestAt: s_now.AddHours(-1), LastOutcome: "404"),
        };
        await this.WriteAsync(State("feed.example", s_today, 5) with { LastRequestAt = s_now, LastOutcome = "503", BackoffUntil = backoff, Feeds = entries });
        FetchHealth health = this.Create(v =>
        {
            v[FeedListSettings.Key(1, FeedListSettings.UrlField)] = "https://feed.example/other";
            v[FeedListSettings.Key(2, FeedListSettings.UrlField)] = "https://feed.example/podcast.xml";
        });

        // Act
        (IReadOnlyList<FeedHealth> feeds, _) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new FeedHealth("mainichi-en", FeedRole.News, true, false, null, s_now.AddHours(-2), "304", backoff, 5, 20),
                new FeedHealth("nippon-en", FeedRole.News, true, false, null, null, null, backoff, 5, 20),
                new FeedHealth("radio-podcast-en", FeedRole.Podcast, true, false, null, s_now.AddHours(-1), "404", backoff, 5, 20),
            ],
            feeds);
    }

    /// <summary>
    /// A family gives the state of its worst host: a stopped one before a held one, a held one before one whose hold has ended, the later
    /// end of a hold, the higher count of today, and at last the later request. No other host counts, not even the domain itself, and a
    /// family that has met no host is not stopped and has no request.
    /// </summary>
    /// <param name="worst">The case: what makes the second host the worse one.</param>
    [Theory]
    [InlineData("stopped")]
    [InlineData("held")]
    [InlineData("held_longer")]
    [InlineData("more_requests")]
    [InlineData("later_request")]
    [InlineData("none")]
    public async Task ReadAsync_Family_GivesTheStateOfItsWorstHostAsync(string worst)
    {
        // Arrange
        DateTimeOffset hour = s_now.AddHours(1);
        FetchState mild = State("one.cdn.example", s_today, 2) with { LastRequestAt = s_now.AddHours(-2), LastOutcome = "200" };
        FetchState bad = mild with { Host = "two.cdn.example", LastRequestAt = s_now.AddHours(-3), LastOutcome = "206" };
        (mild, bad) = worst switch
        {
            "stopped" => (mild with { BackoffUntil = hour }, bad with { StopReason = "http_403" }),
            "held" => (mild with { BackoffUntil = s_now, RequestCount = 9 }, bad with { BackoffUntil = hour }),
            "held_longer" => (mild with { BackoffUntil = hour, RequestCount = 9 }, bad with { BackoffUntil = hour.AddHours(1) }),
            "more_requests" => (mild with { RequestDay = s_today.AddDays(-1), RequestCount = 9 }, bad),
            _ => (mild, bad with { LastRequestAt = s_now }),
        };
        if (worst != "none")
        {
            await this.WriteAsync(mild);
            await this.WriteAsync(bad);
            await this.WriteAsync(mild with { Host = "three.cdn.example" });
        }

        FetchState other = mild with { Host = "cdn.example", StopReason = "http_451", BackoffUntil = hour.AddHours(9), RequestCount = 20, LastRequestAt = s_now };
        await this.WriteAsync(other);
        await this.WriteAsync(other with { Host = "notcdn.example" });
        FetchHealth health = this.Create(v => v[FeedListSettings.EnclosureHostKey(2, 1)] = "*.cdn.example");

        // Act
        (_, IReadOnlyList<EnclosureHostHealth> hosts) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        EnclosureHostHealth expected = worst == "none"
            ? new EnclosureHostHealth("radio-podcast-en", 1, false, null, null, null, null, 0, 20)
            : new EnclosureHostHealth("radio-podcast-en", 1, bad.StopReason is not null, bad.StopReason, bad.LastRequestAt, "206", bad.BackoffUntil, 2, 20);
        Assert.Equal([new EnclosureHostHealth("radio-podcast-en", 0, false, null, null, null, null, 0, 20), expected], hosts);
    }

    /// <summary>A show whose feed is on a host that so far served only audio has no last request: the one of the host was for an enclosure.</summary>
    [Fact]
    public async Task ReadAsync_NewShowOnAnAudioHost_HasNoLastRequestAsync()
    {
        // Arrange
        await this.WriteAsync(State("podcast.example", s_today, 4) with { LastRequestAt = s_now, LastOutcome = "200" });
        FetchHealth health = this.Create();

        // Act
        (IReadOnlyList<FeedHealth> feeds, _) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new FeedHealth("radio-podcast-en", FeedRole.Podcast, true, false, null, null, null, null, 4, 20), feeds[2]);
    }

    /// <summary>
    /// A family skips the unreadable state file of one of its hosts and gives the state of the other; the file is logged once in a call,
    /// also when two families cover its host.
    /// </summary>
    [Fact]
    public async Task ReadAsync_FamilyHostFileUnreadable_IsSkippedAndLoggedOnceAsync()
    {
        // Arrange
        await this.WriteAsync(State("two.cdn.example", s_today, 2) with { LastRequestAt = s_now, LastOutcome = "200" });
        await this.WriteUnreadableAsync("one.cdn.example");
        FetchHealth health = this.Create(v =>
        {
            v[FeedListSettings.EnclosureHostKey(2, 0)] = "*.cdn.example";
            v[FeedListSettings.EnclosureHostKey(2, 1)] = "*.cdn.example";
        });

        // Act
        (_, IReadOnlyList<EnclosureHostHealth> hosts) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new EnclosureHostHealth("radio-podcast-en", 0, false, null, s_now, "200", null, 2, 20),
                new EnclosureHostHealth("radio-podcast-en", 1, false, null, s_now, "200", null, 2, 20),
            ],
            hosts);
        Assert.Contains("one.cdn.example", Assert.Single(this._logs.Messages), StringComparison.Ordinal);
    }

    /// <summary>The unreadable state file of a host that the settings name, for a feed or for its enclosures, fails the call.</summary>
    /// <param name="host">The host.</param>
    [Theory]
    [InlineData("feed.example")]
    [InlineData("media.example")]
    public async Task ReadAsync_NamedHostFileUnreadable_ThrowsAsync(string host)
    {
        // Arrange
        await this.WriteUnreadableAsync(host);
        FetchHealth health = this.Create();

        // Act
        Task Act() => health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<JsonException>(Act);
    }

    /// <summary>The result names no host: neither a feed host nor an enclosure host appears in its JSON.</summary>
    [Fact]
    public async Task ReadAsync_AnyState_HoldsNoHostNameAsync()
    {
        // Arrange
        await this.WriteAsync(State("feed.example", s_today, 1));
        await this.WriteAsync(State("media.example", s_today, 1));
        await this.WriteAsync(State("one.cdn.example", s_today, 1));
        FetchHealth health = this.Create(v => v[FeedListSettings.EnclosureHostKey(2, 1)] = "*.cdn.example");

        // Act
        (IReadOnlyList<FeedHealth> feeds, IReadOnlyList<EnclosureHostHealth> hosts) = await health.ReadAsync(TestContext.Current.CancellationToken);

        // Assert
        string json = JsonSerializer.Serialize(feeds, RecordJson.Options) + JsonSerializer.Serialize(hosts, RecordJson.Options);
        foreach (string name in new[] { "feed.example", "news.example", "podcast.example", "media.example", "cdn.example" })
        {
            Assert.DoesNotContain(name, json, StringComparison.Ordinal);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    private static FetchState State(string host, DateOnly day, int count) =>
        new(host, null, s_now, 10800, 0, day, count, null, new Dictionary<string, FeedValidators>());

    /// <summary>The validators of a feed that was read once, in the file of its host.</summary>
    private static Dictionary<string, FeedValidators> WithValidators(string url) => new() { [url] = new FeedValidators(null, null) };

    private Task WriteUnreadableAsync(string host)
    {
        string path = new StateRootPaths(this._stateRoot).HostState(host);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return File.WriteAllTextAsync(path, "{", TestContext.Current.CancellationToken);
    }

    private Task WriteAsync(FetchState state) =>
        new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(state, TestContext.Current.CancellationToken);

    private FetchHealth Create(Action<Dictionary<string, string?>>? change = null)
    {
        FakeTimeProvider time = new(s_now);
        return new FetchHealth(TestSettings.FeedList(TestSettings.Configuration(this._stateRoot, change: change), time), new FetchStateStore(new StateRootPaths(this._stateRoot)), time, this._loggers.CreateLogger<FetchHealth>());
    }
}
