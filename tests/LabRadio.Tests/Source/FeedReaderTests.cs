// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Xml;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the RSS 1.0 reader (FR-001, research.md R13; data-model.md "FeedItem").</summary>
public sealed class FeedReaderTests
{
    private const string FeedId = "mainichi-en";
    private const string SourceName = "The Mainichi";
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    /// <summary>The RDF items of the fixture are read; items without a title or an id are skipped.</summary>
    [Fact]
    public void Read_Fixture_ReadsEveryItemWithTitleAndId()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());

        // Act
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched);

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
        FeedItem item = FeedReader.Read(body, FeedId, SourceName, s_fetched).Items[0];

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
        IReadOnlyList<FeedItem> items = FeedReader.Read(body, FeedId, SourceName, s_fetched).Items;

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
        FeedItem item = FeedReader.Read(body, FeedId, SourceName, s_fetched).Items[^1];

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
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched);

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
        FeedDocument document = FeedReader.Read(body, FeedId, SourceName, s_fetched);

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
        Assert.Throws<XmlException>(() => FeedReader.Read(body, FeedId, SourceName, s_fetched));
    }
}
