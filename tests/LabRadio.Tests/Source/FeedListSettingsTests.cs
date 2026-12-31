// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the indexed feed list: per-entry rules, per-role rules and the cross checks at start-up.</summary>
public sealed class FeedListSettingsTests : IDisposable
{
    private const string FeedsKey = "LabRadio:Feeds";
    private const string Feed0Prefix = "LabRadio:Feeds:0:";
    private const string Feed1Prefix = "LabRadio:Feeds:1:";
    private const string Feed2Prefix = "LabRadio:Feeds:2:";
    private const string Feed0OwnCreditKey = "LabRadio:Feeds:0:OwnCredit";
    private const string Feed0EnabledKey = "LabRadio:Feeds:0:Enabled";
    private const string Feed0MaxItemAgeKey = "LabRadio:Feeds:0:MaxItemAge";
    private const string Feed0IntervalKey = "LabRadio:Feeds:0:Interval";
    private const string Feed1MaxItemAgeKey = "LabRadio:Feeds:1:MaxItemAge";
    private const string Feed1IntervalKey = "LabRadio:Feeds:1:Interval";
    private const string Feed2EnabledKey = "LabRadio:Feeds:2:Enabled";
    private const string Feed2KindKey = "LabRadio:Feeds:2:Kind";
    private const string Feed2GainKey = "LabRadio:Feeds:2:Gain";
    private const string Feed2MaxItemAgeKey = "LabRadio:Feeds:2:MaxItemAge";
    private const string Feed2FetchLeadKey = "LabRadio:Feeds:2:FetchLead";
    private const string Feed2EnclosureHost0Key = "LabRadio:Feeds:2:EnclosureHosts:0";
    private const string Feed2TermsCheckedOnKey = "LabRadio:Feeds:2:TermsCheckedOn";
    private const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";
    private const string PodcastBudgetKey = "LabRadio:Programme:PodcastBudget";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private static readonly DateTimeOffset s_lastSecondOfDay = new(2026, 12, 20, 23, 59, 59, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-feed-list-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each invalid value of a feed entry stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="key">The changed key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData("LabRadio:Feeds:0:Id", "Mainichi_EN")]
    [InlineData("LabRadio:Feeds:0:Id", "abcdefghijklmnopqrstuvwxyz0123456")]
    [InlineData("LabRadio:Feeds:1:Id", "mainichi-en")]
    [InlineData("LabRadio:Feeds:0:Url", "http://feed.example/rss")]
    [InlineData("LabRadio:Feeds:0:Url", "/relative/feed")]
    [InlineData("LabRadio:Feeds:0:Url", "https://feed.example./rss")]
    [InlineData("LabRadio:Feeds:0:Url", "https://b\u00FCcher.example/rss")]
    [InlineData("LabRadio:Feeds:0:Role", "radio")]
    [InlineData(Feed0MaxItemAgeKey, "00:59:59")]
    [InlineData(Feed0MaxItemAgeKey, "7.00:00:01")]
    [InlineData(Feed0MaxItemAgeKey, "2")]
    [InlineData(Feed0MaxItemAgeKey, "02:00")]
    [InlineData(Feed0IntervalKey, "00:29:59")]
    [InlineData(Feed0IntervalKey, "1.00:00:01")]
    [InlineData("LabRadio:Feeds:0:WireDrop", "yes")]
    [InlineData(Feed2KindKey, "weekly")]
    [InlineData(Feed2KindKey, "Dated")]
    [InlineData(Feed2GainKey, "0.5")]
    [InlineData(Feed2GainKey, "-40.5")]
    [InlineData(Feed2GainKey, "quiet")]
    [InlineData(Feed2MaxItemAgeKey, "00:59:59")]
    [InlineData(Feed2MaxItemAgeKey, "7.00:00:01")]
    [InlineData("LabRadio:Feeds:2:ShowTitle", "Example 日本 Show")]
    [InlineData("LabRadio:Feeds:2:Publisher", "ラジオ Publisher")]
    [InlineData("LabRadio:Feeds:0:Kind", "dated")]
    [InlineData("LabRadio:Feeds:0:Gain", "-6.5")]
    [InlineData(Feed2FetchLeadKey, "00:04:59")]
    [InlineData(Feed2FetchLeadKey, "02:00:01")]
    [InlineData(Feed2EnclosureHost0Key, "https://media.example")]
    [InlineData(Feed2EnclosureHost0Key, "media.example:443")]
    [InlineData(Feed2EnclosureHost0Key, "media.example/audio")]
    [InlineData(Feed2EnclosureHost0Key, "Media.Example")]
    [InlineData(Feed2EnclosureHost0Key, "127.0.0.1")]
    [InlineData("LabRadio:Feeds:2:EnclosureHosts:1", "Media.Example")]
    [InlineData(Feed2EnclosureHost0Key, "media.example.")]
    [InlineData(Feed2EnclosureHost0Key, "b\u00FCcher.example")]
    [InlineData(Feed2EnclosureHost0Key, "*.example")]
    [InlineData(Feed2EnclosureHost0Key, "*.example.")]
    [InlineData(Feed2EnclosureHost0Key, "*.cdn.example.")]
    [InlineData(Feed2EnclosureHost0Key, "*.CDN.example")]
    [InlineData(Feed2EnclosureHost0Key, "*.b\u00FCcher.example")]
    [InlineData(Feed2EnclosureHost0Key, "*.0.2.1")]
    [InlineData(Feed2EnclosureHost0Key, "*.*.cdn.example")]
    [InlineData(Feed2EnclosureHost0Key, "*cdn.example")]
    [InlineData(Feed2EnclosureHost0Key, "media.*.example")]
    [InlineData("LabRadio:Feeds:2:PublisherLink", "http://publisher.example/show")]
    [InlineData(Feed2TermsCheckedOnKey, "2026/12/13")]
    public async Task Start_EachInvalidFeedValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A feed URL that an earlier entry has stops start-up with one line that names the key and the repeated URL as the reason, never
    /// the value; a different case of the host makes no other URL.
    /// </summary>
    /// <param name="url">The URL of the second news feed.</param>
    [Theory]
    [InlineData("https://feed.example/rss")]
    [InlineData("https://FEED.example/rss")]
    public async Task Start_UrlOfAnEarlierFeed_Exits78AndNamesOnlyKeyAsync(string url)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Feeds:1:Url"] = url;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains("LabRadio:Feeds:1:Url repeats the URL", line, StringComparison.Ordinal);
        Assert.DoesNotContain(url, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// More than 20 scheduled requests of a day to one feed host stop start-up with one line that names the feed that passes the limit:
    /// robots.txt once, a podcast feed once with one news block, and a news feed as often as its shortest interval of 0.9 times the configured one fits a day.
    /// </summary>
    /// <param name="interval0">The interval of the first news feed, on the first host.</param>
    /// <param name="url1">The URL of the second news feed.</param>
    /// <param name="interval1">The interval of the second news feed.</param>
    /// <param name="url2">The URL of the podcast feed.</param>
    /// <param name="key">The key of the line.</param>
    [Theory]
    [InlineData("03:00:00", "https://feed.example/other", "02:39:59", "https://podcast.example/feed.xml", "LabRadio:Feeds:1:Url")]
    [InlineData("03:00:00", "https://FEED.example/other", "02:40:00", "https://feed.example/podcast.xml", "LabRadio:Feeds:2:Url")]
    [InlineData("01:24:12", "https://news.example/rss", "12:00:00", "https://podcast.example/feed.xml", "LabRadio:Feeds:0:Url")]
    public async Task Start_MoreThanTwentyRequestsToOneHost_Exits78AndNamesOnlyKeyAsync(string interval0, string url1, string interval1, string url2, string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[Feed0IntervalKey] = interval0;
        values["LabRadio:Feeds:1:Url"] = url1;
        values[Feed1IntervalKey] = interval1;
        values["LabRadio:Feeds:2:Url"] = url2;
        AddNewsBlocks(values, 1);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain("feed.example", line, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// On the host of two news feeds with 1 + 9 + 7 or 1 + 9 + 10 requests of a day, a dated show counts once for each news block, and a
    /// lasting show once whatever their number; the line of the 21st request names the show.
    /// </summary>
    /// <param name="interval1">The interval of the second news feed.</param>
    /// <param name="newsBlocks">The number of blocks with news.</param>
    /// <param name="lasting">Whether the lasting show, and not the dated one, is on the host.</param>
    /// <param name="accepted">Whether start-up goes on.</param>
    [Theory]
    [InlineData("04:00:00", 3, false, true)]
    [InlineData("04:00:00", 4, false, false)]
    [InlineData("02:40:00", 0, false, true)]
    [InlineData("02:40:00", 1, false, false)]
    [InlineData("03:00:00", 4, true, true)]
    [InlineData("02:40:00", 0, true, false)]
    public async Task Start_ShowOnTheHostOfTheNews_CountsADatedOneForEachNewsBlockAsync(string interval1, int newsBlocks, bool lasting, bool accepted)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        AddNewsBlocks(values, newsBlocks);
        values["LabRadio:Feeds:1:Url"] = "https://feed.example/other";
        values[Feed1IntervalKey] = interval1;
        string showUrlKey = lasting ? "LabRadio:Feeds:3:Url" : "LabRadio:Feeds:2:Url";
        values[showUrlKey] = "https://feed.example/podcast.xml";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(accepted ? 0 : ConfigExitCode, exitCode);
        Assert.Equal(accepted ? Array.Empty<string>() : [showUrlKey], errors.Select(e => e[e.IndexOf(FeedsKey, StringComparison.Ordinal)..].Split(": ")[0]));
    }

    /// <summary>Two news feeds on one host with exactly 20 scheduled requests of a day, 1 + 9 + 10, are accepted.</summary>
    [Fact]
    public async Task Start_TwentyRequestsToOneHost_IsAcceptedAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v["LabRadio:Feeds:1:Url"] = "https://feed.example/other";
                v[Feed1IntervalKey] = "02:40:00";
            }).ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal((new Uri("https://feed.example/rss"), new Uri("https://feed.example/other")), (feeds[0].Url, feeds[1].Url));
        Assert.Equal((TimeSpan.FromMinutes(180), TimeSpan.FromMinutes(160)), (feeds[0].Interval, feeds[1].Interval));
    }

    /// <summary>An age limit on a lasting show stops start-up and names the key, never the value, also when the limit is in the range of a dated show.</summary>
    [Fact]
    public async Task Start_MaxItemAgeOnLastingShow_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[Feed2KindKey] = "lasting";
        values[Feed2MaxItemAgeKey] = "06:00:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(Feed2MaxItemAgeKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("06:00:00", line, StringComparison.Ordinal);
    }

    /// <summary>A feed list with no entry stops start-up with exit 78 and names the first entry.</summary>
    [Fact]
    public async Task Start_NoFeedEntry_Exits78AndNamesFirstEntryAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        RemoveEntry(values, "LabRadio:Feeds:");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains("LabRadio:Feeds:0", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>An enclosure host under a key that is not a list index in canonical form stops start-up with exit 78 and names the key.</summary>
    /// <param name="hostKey">The key of the host, after the list of enclosure hosts.</param>
    [Theory]
    [InlineData("00")]
    [InlineData("x")]
    public async Task Start_EnclosureHostKeyNotAListIndex_Exits78AndNamesKeyAsync(string hostKey)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        string key = "LabRadio:Feeds:2:EnclosureHosts:" + hostKey;
        values[key] = "other.example";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain("other.example", line, StringComparison.Ordinal);
    }

    /// <summary>An entry key that is not a whole-number list index in canonical form stops start-up with exit 78 and names the key.</summary>
    /// <param name="entryKey">The key of the entry, after the list key.</param>
    [Theory]
    [InlineData("x")]
    [InlineData("01")]
    public async Task Start_EntryIndexNotAListIndex_Exits78AndNamesKeyAsync(string entryKey)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        string key = FeedsKey + ":" + entryKey + ":Url";
        values[key] = "https://extra.example/rss";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(FeedsKey + ":" + entryKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A news feed with the wire drop on and no own credit stops start-up and names the own-credit key.</summary>
    [Fact]
    public async Task Start_WireDropWithoutOwnCredit_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(Feed0OwnCreditKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(Feed0OwnCreditKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The enabled flag set on the first news feed or on the podcast feed stops start-up and names the key, never the value.</summary>
    /// <param name="key">The enabled key of a feed that must not carry it.</param>
    [Theory]
    [InlineData(Feed0EnabledKey)]
    [InlineData(Feed2EnabledKey)]
    public async Task Start_EnabledOnOtherFeed_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = "false";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain("false", line, StringComparison.Ordinal);
    }

    /// <summary>A podcast fetch lead equal to three request timeouts stops start-up and names the fetch-lead key.</summary>
    [Fact]
    public async Task Start_FetchLeadNotAboveThreeRequestTimeouts_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[RequestTimeoutKey] = "00:02:00";
        values[PodcastBudgetKey] = "00:02:01";
        values[PreparationLeadKey] = "00:20:00";
        values[Feed2FetchLeadKey] = "00:06:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(Feed2FetchLeadKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A terms date after today (UTC) stops start-up and names the key, never the value.</summary>
    [Fact]
    public async Task Start_TermsCheckedOnAfterToday_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[Feed2TermsCheckedOnKey] = "2026-12-21";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(
            values,
            b => b.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(s_lastSecondOfDay)));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(Feed2TermsCheckedOnKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-12-21", line, StringComparison.Ordinal);
    }

    /// <summary>A list with only a podcast feed stops start-up with a line about the list itself, not about one entry.</summary>
    [Fact]
    public async Task Start_NoNewsFeed_Exits78AndNamesListAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Dictionary<string, string?> podcast = Entry(values, Feed2Prefix);
        RemoveEntry(values, Feed0Prefix);
        RemoveEntry(values, Feed1Prefix);
        RemoveEntry(values, Feed2Prefix);
        AddEntry(values, Feed0Prefix, podcast);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(FeedsKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(FeedsKey + ":", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A dated and a lasting show on one feed host are read in list order, each with its own kind, gain and age limit; the lasting one has
    /// no age limit and a family of enclosure hosts.
    /// </summary>
    [Fact]
    public async Task Start_TwoPodcastFeeds_ReadsBothShowsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                Dictionary<string, string?> second = Entry(v, Feed2Prefix);
                second["Id"] = "second-podcast";
                second["Url"] = "https://podcast.example/second.xml";
                second["EnclosureHosts:0"] = "*.cdn.example";
                second["Kind"] = "lasting";
                second["Gain"] = "-6.5";
                second.Remove("MaxItemAge");
                AddEntry(v, "LabRadio:Feeds:3:", second);
            }).ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal(["mainichi-en", "nippon-en", "radio-podcast-en", "second-podcast"], feeds.Select(f => f.Id));
        FeedDefinition dated = feeds[2];
        Assert.Equal(ShowKind.Dated, dated.Kind);
        Assert.Equal(0.0, dated.Gain);
        Assert.Equal(TimeSpan.FromHours(6), dated.MaxItemAge);
        FeedDefinition lasting = feeds[3];
        Assert.Equal(FeedRole.Podcast, lasting.Role);
        Assert.Equal(ShowKind.Lasting, lasting.Kind);
        Assert.Equal(-6.5, lasting.Gain);
        Assert.Null(lasting.MaxItemAge);
        Assert.Equal((new Uri("https://podcast.example/feed.xml"), new Uri("https://podcast.example/second.xml")), (dated.Url, lasting.Url));
        Assert.Equal(["*.cdn.example"], lasting.EnclosureHosts);
    }

    /// <summary>Entries 0 and 2 with no entry 1 stop start-up and name the missing entry.</summary>
    [Fact]
    public async Task Start_GapInIndices_Exits78AndNamesMissingEntryAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        RemoveEntry(values, Feed1Prefix);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains("LabRadio:Feeds:1", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Feed0Prefix, line, StringComparison.Ordinal);
        Assert.DoesNotContain(Feed2Prefix, line, StringComparison.Ordinal);
    }

    /// <summary>The valid list is read in list order with every field of each role.</summary>
    [Fact]
    public async Task Start_ValidList_ReadsFeedsInListOrderAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer()).ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal(["mainichi-en", "nippon-en", "radio-podcast-en"], feeds.Select(f => f.Id));
        FeedDefinition news = feeds[0];
        Assert.Equal(new Uri("https://feed.example/rss"), news.Url);
        Assert.Equal("The Mainichi", news.SourceName);
        Assert.Equal(FeedRole.News, news.Role);
        Assert.Equal(TimeSpan.FromHours(36), news.MaxItemAge);
        Assert.Equal(TimeSpan.FromHours(3), news.Interval);
        Assert.True(news.WireDrop);
        Assert.Equal("Mainichi", news.OwnCredit);
        Assert.Null(news.Enabled);
        Assert.Null(news.Kind);
        Assert.Null(news.Gain);
        FeedDefinition fallback = feeds[1];
        Assert.False(fallback.WireDrop);
        Assert.Null(fallback.OwnCredit);
        Assert.True(fallback.Enabled);
        FeedDefinition podcast = feeds[2];
        Assert.Equal(FeedRole.Podcast, podcast.Role);
        Assert.Equal(new Uri("https://podcast.example/feed.xml"), podcast.Url);
        Assert.Equal(ShowKind.Dated, podcast.Kind);
        Assert.Equal(0.0, podcast.Gain);
        Assert.Equal(TimeSpan.FromHours(6), podcast.MaxItemAge);
        Assert.Null(podcast.Interval);
        Assert.Null(podcast.Enabled);
        Assert.Equal(TimeSpan.FromMinutes(30), podcast.FetchLead);
        Assert.Equal(["media.example"], podcast.EnclosureHosts);
        Assert.Equal("Example Show", podcast.ShowTitle);
        Assert.Equal("Example Publisher", podcast.Publisher);
        Assert.Equal("Example credit line", podcast.Credit);
        Assert.Equal(new Uri("https://publisher.example/show"), podcast.PublisherLink);
        Assert.Equal(new DateOnly(2000, 1, 1), podcast.TermsCheckedOn);
    }

    /// <summary>The feed of Japanese headlines is read with its age limit and interval, and has no field of another role.</summary>
    [Fact]
    public async Task Start_JapaneseFeed_IsReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer(), adjust: AddJapanese).ConfigureAwait(true);

        // Act
        FeedDefinition feed = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds[3];

        // Assert
        Assert.Equal(("mainichi-ja", new Uri("https://feed.example/japanese.rss"), "The Mainichi", FeedRole.NewsJapanese), (feed.Id, feed.Url, feed.SourceName, feed.Role));
        Assert.Equal((TimeSpan.FromDays(1), TimeSpan.FromHours(4)), (feed.MaxItemAge, feed.Interval));
        Assert.False(feed.WireDrop);
        Assert.Null(feed.Enabled);
        Assert.Empty(feed.EnclosureHosts);
    }

    /// <summary>
    /// A required key of the Japanese feed that is missing or out of range, and each key that only another role takes, stops start-up with
    /// one line that names the key.
    /// </summary>
    /// <param name="field">The changed field.</param>
    /// <param name="value">Its value, null for a missing key.</param>
    [Theory]
    [InlineData("Id", null)]
    [InlineData("Url", null)]
    [InlineData("SourceName", null)]
    [InlineData("MaxItemAge", null)]
    [InlineData("MaxItemAge", "7.00:00:01")]
    [InlineData("Interval", null)]
    [InlineData("Interval", "1.00:00:01")]
    [InlineData("WireDrop", "false")]
    [InlineData("OwnCredit", "Example")]
    [InlineData("Enabled", "true")]
    [InlineData("Kind", "dated")]
    [InlineData("Gain", "0")]
    [InlineData("FetchLead", "00:30:00")]
    [InlineData("EnclosureHosts:0", "media.example")]
    [InlineData("ShowTitle", "Example Show")]
    [InlineData("Publisher", "Example Publisher")]
    [InlineData("Credit", "Example credit line")]
    [InlineData("PublisherLink", "https://publisher.example/show")]
    [InlineData("TermsCheckedOn", "2000-01-01")]
    [InlineData("Comment", "text")]
    public async Task Start_InvalidJapaneseFeedKey_Exits78AndNamesKeyAsync(string field, string? value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        AddJapanese(values);
        values["LabRadio:Feeds:3:" + field] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains("LabRadio:Feeds:3:" + field.Split(':')[0], Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The Japanese feed must be on the host of the first news feed, wherever it stands in the list.</summary>
    /// <param name="url">The URL of the Japanese feed.</param>
    [Theory]
    [InlineData("https://news.example/japanese.rss")]
    [InlineData("https://other.example/japanese.rss")]
    public async Task Start_JapaneseFeedOnAnotherHost_Exits78AndNamesUrlAsync(string url)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        AddJapanese(values);
        values["LabRadio:Feeds:3:Url"] = url;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains("LabRadio:Feeds:3:Url", line, StringComparison.Ordinal);
        Assert.DoesNotContain(url, line, StringComparison.Ordinal);
    }

    /// <summary>A second Japanese feed stops start-up with one line that names its role.</summary>
    [Fact]
    public async Task Start_TwoJapaneseFeeds_Exits78AndNamesRoleAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        AddJapanese(values);
        DirectorTestHost.AddJapaneseFeed(values, 4);
        values["LabRadio:Feeds:4:Id"] = "second-ja";
        values["LabRadio:Feeds:4:Url"] = "https://feed.example/second.rss";
        values["LabRadio:Feeds:4:Interval"] = "1.00:00:00";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains("LabRadio:Feeds:4:Role", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>
    /// The interval of the Japanese feed counts in the requests of a day to the shared host: 1 + 9 + 10 are accepted, 1 + 9 + 11 stop
    /// start-up with one line that names its URL.
    /// </summary>
    /// <param name="interval">The interval of the Japanese feed.</param>
    /// <param name="accepted">Whether start-up goes on.</param>
    [Theory]
    [InlineData("02:40:00", true)]
    [InlineData("02:39:59", false)]
    public async Task Start_JapaneseFeedInterval_CountsForTheSharedHostAsync(string interval, bool accepted)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        AddJapanese(values);
        values["LabRadio:Feeds:3:Interval"] = interval;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(accepted ? 0 : ConfigExitCode, exitCode);
        Assert.Equal(accepted ? Array.Empty<string>() : ["LabRadio:Feeds:3:Url"], errors.Select(e => e[e.IndexOf(FeedsKey, StringComparison.Ordinal)..].Split(": ")[0]));
    }

    /// <summary>A Japanese feed alone does not make a feed list: a news feed must be there.</summary>
    [Fact]
    public async Task Start_JapaneseFeedWithoutNewsFeed_Exits78Async()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        foreach (string key in values.Keys.Where(k => k.StartsWith(FeedsKey, StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }

        DirectorTestHost.AddJapaneseFeed(values, 0);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains("LabRadio:Feeds has no feed with Role news", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The podcast feed's interval for the floors and the doubled backoff is one programme day.</summary>
    [Fact]
    public void PodcastInterval_PodcastFeed_IsOneProgrammeDay()
    {
        // Arrange
        TimeSpan oneDay = TimeSpan.FromHours(24);

        // Act
        TimeSpan interval = FeedDefinition.PodcastInterval;

        // Assert
        Assert.Equal(oneDay, interval);
    }

    /// <summary>
    /// The lower bounds of the feed ranges, a terms date of today (UTC) and an enclosure host equal to the podcast feed host are accepted;
    /// the shortest interval of a news feed is the one that gives its host 20 requests of a day.
    /// </summary>
    [Fact]
    public async Task Start_LowerBoundsAndSharedPodcastHost_AreAcceptedAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            new FakeTimeProvider(s_lastSecondOfDay),
            adjust: v =>
            {
                v[Feed0MaxItemAgeKey] = "01:00:00";
                v[Feed0IntervalKey] = "01:24:13";
                v[Feed2GainKey] = "-40";
                v[Feed2MaxItemAgeKey] = "01:00:00";
                v[Feed2FetchLeadKey] = "00:05:00";
                v[Feed2EnclosureHost0Key] = "podcast.example";
                v[Feed2TermsCheckedOnKey] = "2026-12-20";
            }).ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal(TimeSpan.FromHours(1), feeds[0].MaxItemAge);
        Assert.Equal(TimeSpan.FromSeconds(5053), feeds[0].Interval);
        Assert.Equal(-40.0, feeds[2].Gain);
        Assert.Equal(TimeSpan.FromHours(1), feeds[2].MaxItemAge);
        Assert.Equal(TimeSpan.FromMinutes(5), feeds[2].FetchLead);
        Assert.Equal(["podcast.example"], feeds[2].EnclosureHosts);
        Assert.Equal(new DateOnly(2026, 12, 20), feeds[2].TermsCheckedOn);
    }

    /// <summary>An item age limit with days and hours in the documented form is read as written.</summary>
    [Fact]
    public async Task Start_DayAndHourMaxItemAge_IsAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => v[Feed0MaxItemAgeKey] = "1.02:00:00").ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal(TimeSpan.FromHours(26), feeds[0].MaxItemAge);
    }

    /// <summary>The upper bounds of the feed ranges are accepted.</summary>
    [Fact]
    public async Task Start_UpperBounds_AreAcceptedAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[Feed1MaxItemAgeKey] = "7.00:00:00";
                v[Feed1IntervalKey] = "1.00:00:00";
                v[Feed2GainKey] = "0";
                v[Feed2MaxItemAgeKey] = "7.00:00:00";
                v[Feed2FetchLeadKey] = "02:00:00";
            }).ConfigureAwait(true);

        // Act
        IReadOnlyList<FeedDefinition> feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds;

        // Assert
        Assert.Equal(TimeSpan.FromDays(7), feeds[1].MaxItemAge);
        Assert.Equal(TimeSpan.FromDays(1), feeds[1].Interval);
        Assert.Equal(0.0, feeds[2].Gain);
        Assert.Equal(TimeSpan.FromDays(7), feeds[2].MaxItemAge);
        Assert.Equal(TimeSpan.FromHours(2), feeds[2].FetchLead);
    }

    /// <summary>Returns the fields of one entry, keyed by the part after the entry prefix.</summary>
    private static Dictionary<string, string?> Entry(IDictionary<string, string?> values, string prefix) =>
        values.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(p => p.Key[prefix.Length..], p => p.Value, StringComparer.Ordinal);

    private static void AddJapanese(IDictionary<string, string?> values)
    {
        DirectorTestHost.AddJapaneseFeed(values, 3);
        values["LabRadio:Feeds:3:Role"] = "news_japanese";
    }

    /// <summary>
    /// Adds a lasting show and a timetable of three blocks with that show and a repeat of each, of which the given number have news, from
    /// the first one on.
    /// </summary>
    private static void AddNewsBlocks(Dictionary<string, string?> values, int newsBlocks)
    {
        const string Show = "lasting-show";
        DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(Show) with { Kind = ShowKind.Lasting, MaxItemAge = null });
        for (int index = 0; index < 3; index++)
        {
            TimeOnly start = new(6 + index, 0);
            DirectorTestHost.AddBlock(values, index, new TimetableEntry(start, index < newsBlocks, Pairs: false, [Show], Repeats: null));
            DirectorTestHost.AddBlock(values, index + 3, new TimetableEntry(new TimeOnly(14 + index, 0), index + 3 < newsBlocks, Pairs: false, [], Repeats: start));
        }
    }

    private static void RemoveEntry(Dictionary<string, string?> values, string prefix)
    {
        foreach (string key in values.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }
    }

    private static void AddEntry(IDictionary<string, string?> values, string prefix, Dictionary<string, string?> entry)
    {
        foreach ((string field, string? value) in entry)
        {
            values[prefix + field] = value;
        }
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
