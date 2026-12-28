// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Xml;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the feed reader of RSS 1.0 and RSS 2.0.</summary>
public sealed class FeedReaderTests
{
    private const string FeedId = "mainichi-en";
    private const string SourceName = "The Mainichi";
    private const string NipponFeedId = "nippon-en";
    private const string NipponSourceName = "nippon.com";
    private const string Title = "<title>Harbour cranes get a new coat of paint</title>";
    private const string GuidElement = "<guid>https://news.example/en/a100</guid>";
    private const string Mp3Enclosure = "<enclosure url=\"https://media.example/a100.mp3\" type=\"audio/mpeg\" length=\"6034560\"/>";
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    /// <summary>The items of the nippon.com-shaped fixture, read at the rig's start time.</summary>
    private static readonly FeedItem[] s_nipponItems =
    [
        new(
            "https://news.example/en/news/a201",
            NipponFeedId,
            NipponSourceName,
            "Mountain trains return to a winter timetable",
            "Mountain railways moved to their winter timetable this week, with fewer trains on the upper lines.",
            new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero),
            FeedRig.Start,
            "https://news.example/en/news/a201"),
        new(
            "https://news.example/en/guide/a202",
            NipponFeedId,
            NipponSourceName,
            "A short guide to winter festivals",
            "<p>Lantern and snow festivals across the country, with the dates of each.</p>",
            new DateTimeOffset(2026, 12, 13, 6, 30, 0, TimeSpan.Zero),
            FeedRig.Start,
            "https://news.example/en/guide/a202"),
        new(
            "https://news.example/en/data/a203",
            NipponFeedId,
            NipponSourceName,
            "Rice harvest figures for the year",
            "The year's rice harvest was close to the ten-year average, figures show.",
            new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero),
            FeedRig.Start,
            "https://news.example/en/data/a203"),
    ];

    /// <summary>The RDF items of the fixture are read; items without a title or an id are skipped.</summary>
    [Fact]
    public void Read_Fixture_ReadsEveryItemWithTitleAndId()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance);

        // Assert
        Assert.Equal(
            [
                "https://news.example/articles/001",
                "https://news.example/articles/002",
                "https://news.example/articles/003",
                "https://news.example/articles/004",
                "https://news.example/articles/005",
                "https://news.example/articles/006",
                "https://news.example/articles/007",
                "https://news.example/articles/007",
                "https://news.example/articles/008",
                "https://news.example/articles/011",
            ],
            document.Items.Select(i => i.ItemId));
    }

    /// <summary>Title and lead have their white space collapsed; the item is stamped with feed id, source name and fetch time.</summary>
    [Fact]
    public void Read_Fixture_CollapsesWhiteSpaceAndStampsTheItem()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        FeedItem item = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance).Items[0];

        // Assert
        Assert.Equal("City library opens a new reading room for children", item.Title);
        Assert.Equal("RIVERTON -- The city library opened a reading room on Monday, with space for 40 children and", item.Lead);
        Assert.Equal(FeedId, item.FeedId);
        Assert.Equal(SourceName, item.SourceName);
        Assert.Equal(s_fetched, item.FetchedAt);
        Assert.Equal("https://news.example/articles/001", item.Url);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 0, 30, 0, TimeSpan.Zero), item.PublishedAt);
        Assert.Equal(TimeSpan.Zero, item.PublishedAt!.Value.Offset);
    }

    /// <summary>A missing <c>dc:date</c> and one that does not parse both give null; an empty lead stays empty.</summary>
    [Fact]
    public void Read_MissingOrUnparsableDate_GivesNull()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        IReadOnlyList<FeedItem> items = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance).Items;

        // Assert
        Assert.Null(items.Single(i => i.ItemId.EndsWith("/006", StringComparison.Ordinal)).PublishedAt);
        FeedItem noLead = items.Single(i => i.ItemId.EndsWith("/008", StringComparison.Ordinal));
        Assert.Null(noLead.PublishedAt);
        Assert.Equal(string.Empty, noLead.Lead);
    }

    /// <summary>The <c>url</c> is the <c>link</c> as served, while the id comes from <c>rdf:about</c>.</summary>
    [Fact]
    public void Read_AboutDiffersFromLink_KeepsTheLinkAsUrl()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        FeedItem item = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance).Items[^1];

        // Assert
        Assert.Equal("https://news.example/articles/011", item.ItemId);
        Assert.Equal("https://news.example/mirror/011", item.Url);
    }

    /// <summary>The fixture's <c>syn</c> period (hourly, frequency 1) gives a floor of 60 min.</summary>
    [Fact]
    public void Read_Fixture_GivesTheSynPeriodAsFloor()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(60), document.Floor);
    }

    /// <summary>The floor is the larger of <c>ttl</c> and the <c>syn</c> period; neither gives 0.</summary>
    [Theory]
    [InlineData(null, null, null, 0)]
    [InlineData(240, null, null, 240)]
    [InlineData(null, "daily", 8, 180)]
    [InlineData(null, "hourly", 2, 30)]
    [InlineData(null, null, 4, 360)]
    [InlineData(null, "weekly", 7, 1440)]
    [InlineData(90, "hourly", 1, 90)]
    [InlineData(30, "daily", 8, 180)]
    public void Read_TtlAndSynPeriod_GiveTheLargerAsFloor(int? ttl, string? period, int? frequency, int expectedMinutes)
    {
        // Arrange
        using MemoryStream body = new(Encoding.UTF8.GetBytes(FeedBodies.Rdf(ttl, period, frequency)));

        // Act
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), document.Floor);
    }

    /// <summary>A body with a DTD is refused: DTD processing is prohibited.</summary>
    [Fact]
    public void Read_BodyWithDtd_Throws()
    {
        // Arrange
        string text = "<?xml version=\"1.0\"?><!DOCTYPE rdf:RDF [<!ENTITY x \"y\">]>" + FeedBodies.Rdf()[(FeedBodies.Rdf().IndexOf("?>", StringComparison.Ordinal) + 2)..];
        using MemoryStream body = new(Encoding.UTF8.GetBytes(text));

        // Act & Assert
        Assert.Throws<XmlException>(() => FeedReader.Read(body, FeedId, SourceName, s_fetched, NullLogger.Instance));
    }

    /// <summary>An RSS 2.0 body gives its items whatever XML content type it is served with.</summary>
    [Theory]
    [InlineData("application/xml")]
    [InlineData("text/xml")]
    public async Task FetchNewsFeedAsync_Rss20ServedAsXml_GivesTheFixtureItemsAsync(string contentType)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Nippon);
        rig.Server.Script(FakeFeedServer.NipponPath, new FeedAnswer(Body: FakeFeedServer.Fixture(FakeFeedServer.NipponFixture), ContentType: contentType));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Fetched, fetch.Kind);
        Assert.Equal(s_nipponItems, fetch.Document!.Items);
    }

    /// <summary>The Mainichi-shaped RSS 1.0 body served as <c>text/html</c> gives the items of the RSS 1.0 reader.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_Rss10ServedAsHtml_GivesTheRss10ItemsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(FakeFeedServer.FeedPath, new FeedAnswer(Body: FakeFeedServer.Fixture(), ContentType: "text/html"));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                "https://news.example/articles/001",
                "https://news.example/articles/002",
                "https://news.example/articles/003",
                "https://news.example/articles/004",
                "https://news.example/articles/005",
                "https://news.example/articles/006",
                "https://news.example/articles/007",
                "https://news.example/articles/007",
                "https://news.example/articles/008",
                "https://news.example/articles/011",
            ],
            fetch.Document!.Items.Select(i => i.ItemId));
        Assert.Equal("City library opens a new reading room for children", fetch.Document.Items[0].Title);
    }

    /// <summary>The trimmed <c>guid</c> is the id: a URL gets scheme and host in lower case and loses its fragment; any other value stays as it is.</summary>
    [Theory]
    [InlineData("  HTTPS://News.Example/en/A100?Page=2#part  ", "https://news.example/en/A100?Page=2")]
    [InlineData("http://news.example/en/a100", "http://news.example/en/a100")]
    [InlineData("  tag-0001  ", "tag-0001")]
    [InlineData("urn:example:a100", "urn:example:a100")]
    public void Read_Rss20Guid_IsTheItemId(string guidValue, string expected)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}<link>https://news.example/en/other</link><guid>{guidValue}</guid></item>");

        // Act
        FeedItem item = Assert.Single(ReadRss(body).Items);

        // Assert
        Assert.Equal(expected, item.ItemId);
        Assert.Equal("https://news.example/en/other", item.Url);
    }

    /// <summary>An item with no <c>guid</c> takes its link as the id; a link that is not an absolute http(s) URL skips the item.</summary>
    [Theory]
    [InlineData("<link>https://News.Example/en/a100#top</link>", "https://news.example/en/a100")]
    [InlineData("<link>https://news.example/en/a100</link><guid>  </guid>", "https://news.example/en/a100")]
    [InlineData("<link>/en/a100</link>", null)]
    [InlineData("<link>ftp://news.example/en/a100</link>", null)]
    [InlineData("", null)]
    public void Read_Rss20NoGuid_TakesTheLink(string fields, string? expected)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{fields}</item>");
        string[] expectedIds = expected is null ? [] : [expected];

        // Act
        IReadOnlyList<FeedItem> items = ReadRss(body).Items;

        // Assert
        Assert.Equal(expectedIds, items.Select(i => i.ItemId));
    }

    /// <summary>A <c>pubDate</c> with a numeric offset or <c>GMT</c>, with or without the weekday or seconds, is read in UTC.</summary>
    [Theory]
    [InlineData("Sat, 12 Dec 2026 09:00:00 +0900", "2026-12-12T00:00:00+00:00")]
    [InlineData("Sat, 12 Dec 2026 09:00:00 GMT", "2026-12-12T09:00:00+00:00")]
    [InlineData("12 Dec 2026 09:00 +0900", "2026-12-12T00:00:00+00:00")]
    public void Read_Rss20ReadablePubDate_GivesTheTimeInUtc(string pubDate, string expected)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{GuidElement}<pubDate>{pubDate}</pubDate></item>");
        DateTimeOffset expectedTime = DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture);

        // Act
        FeedItem item = Assert.Single(ReadRss(body).Items);

        // Assert
        Assert.Equal(expectedTime, item.PublishedAt);
        Assert.Equal(TimeSpan.Zero, item.PublishedAt!.Value.Offset);
    }

    /// <summary>A named zone or a weekday that does not match the date leaves <c>pubDate</c> empty and keeps the item.</summary>
    [Theory]
    [InlineData("Sat, 12 Dec 2026 09:00:00 EST")]
    [InlineData("Sat, 12 Dec 2026 09:00:00 JST")]
    [InlineData("Fri, 12 Dec 2026 09:00:00 +0900")]
    [InlineData("yesterday evening")]
    public void Read_Rss20UnreadablePubDate_LeavesItEmptyAndKeepsTheItem(string pubDate)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{GuidElement}<pubDate>{pubDate}</pubDate></item>");

        // Act
        FeedItem item = Assert.Single(ReadRss(body).Items);

        // Assert
        Assert.Equal("https://news.example/en/a100", item.ItemId);
        Assert.Null(item.PublishedAt);
    }

    /// <summary>On an RSS 2.0 body the floor is the larger of the channel <c>ttl</c> and the <c>syn</c> period; neither gives 0.</summary>
    [Theory]
    [InlineData(null, null, null, 0)]
    [InlineData(240, null, null, 240)]
    [InlineData(null, "daily", 8, 180)]
    [InlineData(null, "hourly", 2, 30)]
    [InlineData(null, null, 4, 360)]
    [InlineData(null, "weekly", 7, 1440)]
    [InlineData(null, "fortnightly", 2, 0)]
    [InlineData(90, "hourly", 1, 90)]
    [InlineData(30, "daily", 8, 180)]
    public void Read_Rss20TtlAndSynPeriod_GiveTheLargerAsFloor(int? ttl, string? period, int? frequency, int expectedMinutes)
    {
        // Arrange
        StringBuilder channel = new();
        if (ttl is not null)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<ttl>{ttl}</ttl>");
        }

        if (period is not null)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<sy:updatePeriod>{period}</sy:updatePeriod>");
        }

        if (frequency is not null)
        {
            channel.Append(CultureInfo.InvariantCulture, $"<sy:updateFrequency>{frequency}</sy:updateFrequency>");
        }

        string body = Rss(channel.ToString(), $"<item>{Title}{GuidElement}</item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), document.Floor);
        Assert.Single(document.Items);
    }

    /// <summary>Items with no title and items with no id are skipped; one line per check gives their number and no item text.</summary>
    [Fact]
    public void Read_Rss20NoTitleOrNoId_SkipsAndLogsTheCheck()
    {
        // Arrange
        string body = Rss(
            string.Empty,
            "<item><title>  </title><guid>https://news.example/en/a1</guid><description>A lead that is never logged.</description></item>",
            "<item><title>Ferry timetable changes</title><link>/en/a2</link></item>",
            "<item><guid>https://news.example/en/a3</guid></item>",
            $"<item>{Title}{GuidElement}</item>");
        using ListLoggerProvider logs = new();

        // Act
        FeedDocument document = ReadRss(body, logs.CreateLogger(nameof(FeedReader)));

        // Assert
        Assert.Equal(["https://news.example/en/a100"], document.Items.Select(i => i.ItemId));
        Assert.Equal(["Items of feed nippon-en skipped: no_title, number 2.", "Items of feed nippon-en skipped: no_id, number 1."], logs.Messages);
    }

    /// <summary>A body with 1,000 skipped items gives one line for each failed check.</summary>
    [Fact]
    public void Read_Rss20ThousandSkippedItems_LogsOneLinePerCheck()
    {
        // Arrange
        string body = Rss(
            string.Empty,
            [.. Enumerable.Range(0, 1000).Select(i => i % 4 == 0 ? "<item><title>Ferry timetable changes</title></item>" : $"<item><guid>tag-{i}</guid></item>")]);
        using ListLoggerProvider logs = new();

        // Act
        FeedDocument document = ReadRss(body, logs.CreateLogger(nameof(FeedReader)));

        // Assert
        Assert.Empty(document.Items);
        Assert.Equal(["Items of feed nippon-en skipped: no_id, number 250.", "Items of feed nippon-en skipped: no_title, number 750."], logs.Messages);
    }

    /// <summary><c>itunes:duration</c> as <c>ss</c>, <c>mm:ss</c> or <c>hh:mm:ss</c> gives exact seconds, up to 24 h.</summary>
    [Theory]
    [InlineData("45", 45)]
    [InlineData("12:34", (12 * 60) + 34)]
    [InlineData("90:00", 90 * 60)]
    [InlineData("1:02:03", (1 * 3600) + (2 * 60) + 3)]
    [InlineData(" 01:02:03 ", (1 * 3600) + (2 * 60) + 3)]
    [InlineData("24:00:00", 24 * 3600)]
    public void Read_Rss20Duration_GivesExactSeconds(string duration, int expected)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{GuidElement}{Mp3Enclosure}<itunes:duration>{duration}</itunes:duration></item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Equal(expected, document.Enclosures["https://news.example/en/a100"].FeedSeconds);
    }

    /// <summary>
    /// A zero, a fraction, minutes or seconds over 59, more than three parts, more than 24 h or text that is not digits leaves the
    /// duration empty and keeps the item.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("00:00")]
    [InlineData("0:00:00")]
    [InlineData("12.5")]
    [InlineData("12:34.5")]
    [InlineData("12:60")]
    [InlineData("1:60:00")]
    [InlineData("1:02:60")]
    [InlineData("1:02:03:04")]
    [InlineData("24:00:01")]
    [InlineData("86401")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("12: 34")]
    [InlineData("1::03")]
    [InlineData("abc")]
    [InlineData("")]
    public void Read_Rss20UnreadableDuration_LeavesItEmptyAndKeepsTheItem(string duration)
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{GuidElement}{Mp3Enclosure}<itunes:duration>{duration}</itunes:duration></item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Equal("https://news.example/en/a100", Assert.Single(document.Items).ItemId);
        Assert.Null(document.Enclosures["https://news.example/en/a100"].FeedSeconds);
    }

    /// <summary>A <c>duration</c> element outside the iTunes namespace is not read.</summary>
    [Fact]
    public void Read_Rss20DurationInOtherNamespace_LeavesItEmpty()
    {
        // Arrange
        string body = Rss(string.Empty, $"<item>{Title}{GuidElement}{Mp3Enclosure}<duration>12:34</duration></item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Null(document.Enclosures["https://news.example/en/a100"].FeedSeconds);
    }

    /// <summary>The first <c>enclosure</c> gives its URL, type and length; a length of 0, or one that is not a whole number of bytes, gives null.</summary>
    [Theory]
    [InlineData(" length=\"6034560\"", 6034560L)]
    [InlineData(" length=\"3000000000\"", 3000000000L)]
    [InlineData(" length=\"0\"", null)]
    [InlineData(" length=\"-1\"", null)]
    [InlineData(" length=\"big\"", null)]
    [InlineData("", null)]
    public void Read_Rss20Enclosures_TakesTheFirst(string lengthAttribute, long? expectedLength)
    {
        // Arrange
        string body = Rss(
            string.Empty,
            $"<item>{Title}{GuidElement}<enclosure url=\"https://media.example/a.mp3\" type=\"audio/mpeg\"{lengthAttribute}/>"
            + "<enclosure url=\"https://media.example/b.m4a\" type=\"audio/mp4\" length=\"1\"/></item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Equal(new FeedEnclosure("https://media.example/a.mp3", "audio/mpeg", expectedLength, null), document.Enclosures["https://news.example/en/a100"]);
    }

    /// <summary>An item with no enclosure, or with one that has no URL, is kept and has no enclosure.</summary>
    [Fact]
    public void Read_Rss20NoEnclosureUrl_KeepsTheItemWithoutEnclosure()
    {
        // Arrange
        string body = Rss(
            string.Empty,
            $"<item>{Title}<guid>https://news.example/en/a1</guid><itunes:duration>12:34</itunes:duration></item>",
            $"<item>{Title}<guid>https://news.example/en/a2</guid><enclosure type=\"audio/mpeg\" length=\"10\"/></item>");

        // Act
        FeedDocument document = ReadRss(body);

        // Assert
        Assert.Equal(["https://news.example/en/a1", "https://news.example/en/a2"], document.Items.Select(i => i.ItemId));
        Assert.Empty(document.Enclosures);
    }

    /// <summary>The podcast-shaped fixture gives its one episode with its enclosure and duration; an RSS 1.0 body has no enclosures.</summary>
    [Fact]
    public void Read_PodcastFixture_GivesTheEpisodeAndItsEnclosure()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture(FakeFeedServer.PodcastFixture));
        using MemoryStream rdf = new(FakeFeedServer.Fixture());

        // Act
        FeedDocument document = FeedReader.Read(body, "radio-podcast-en", "Example Radio", s_fetched, NullLogger.Instance);
        FeedDocument rdfDocument = FeedReader.Read(rdf, FeedId, SourceName, s_fetched, NullLogger.Instance);

        // Assert
        Assert.Equal(
            new FeedItem(
                "https://podcast.example/episodes/20261214",
                "radio-podcast-en",
                "Example Radio",
                "Evening news in English, 14 December",
                "The main stories of the day, read slowly: a new bridge, a winter festival and the weather.",
                new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero),
                s_fetched,
                "https://podcast.example/episodes/20261214"),
            Assert.Single(document.Items));
        Assert.Equal(
            new FeedEnclosure("https://media.example/podcast/evening-20261214.mp3", "audio/mpeg", 6034560L, (12 * 60) + 34),
            Assert.Single(document.Enclosures).Value);
        Assert.Empty(rdfDocument.Enclosures);
    }

    /// <summary>An RSS 2.0 body with the given channel elements and items.</summary>
    private static string Rss(string channel, params string[] items) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
        + "<rss version=\"2.0\" xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\" xmlns:sy=\"http://purl.org/rss/1.0/modules/syndication/\">"
        + $"<channel><title>Example</title><link>https://news.example/en/</link>{channel}{string.Concat(items)}</channel></rss>";

    private static FeedDocument ReadRss(string text, ILogger? logger = null)
    {
        using MemoryStream body = new(Encoding.UTF8.GetBytes(text));
        return FeedReader.Read(body, NipponFeedId, NipponSourceName, s_fetched, logger ?? NullLogger.Instance);
    }
}
