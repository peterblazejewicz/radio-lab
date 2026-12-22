// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the canonical <c>item_id</c>.</summary>
public sealed class ItemIdsTests
{
    /// <summary>Two links that differ only in host case or fragment give one <c>item_id</c>.</summary>
    [Theory]
    [InlineData("https://News.Example/articles/7")]
    [InlineData("https://news.example/articles/7#top")]
    [InlineData("HTTPS://NEWS.EXAMPLE/articles/7#Top")]
    [InlineData("https://news.example/articles/7")]
    public void Canonical_HostCaseOrFragment_GivesOneItemId(string link)
    {
        // Arrange
        const string Expected = "https://news.example/articles/7";

        // Act
        string? id = ItemIds.Canonical(null, link);

        // Assert
        Assert.Equal(Expected, id);
    }

    /// <summary>The path and the query keep their case.</summary>
    [Fact]
    public void Canonical_PathAndQuery_KeepTheirCase()
    {
        // Arrange
        const string Link = "https://News.Example/Articles/7?Page=2#x";

        // Act
        string? id = ItemIds.Canonical(Link, null);

        // Assert
        Assert.Equal("https://news.example/Articles/7?Page=2", id);
    }

    /// <summary><c>rdf:about</c> wins over <c>link</c>.</summary>
    [Fact]
    public void Canonical_AboutAndLink_TakesAbout()
    {
        // Arrange
        const string About = "https://news.example/articles/8";
        const string Link = "https://news.example/mirror/8";

        // Act
        string? id = ItemIds.Canonical(About, Link);

        // Assert
        Assert.Equal("https://news.example/articles/8", id);
    }

    /// <summary>An empty, relative or non-http(s) <c>rdf:about</c> falls back to <c>link</c>; neither usable gives null.</summary>
    [Theory]
    [InlineData("", "https://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData("articles/9", "https://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData(null, null, null)]
    [InlineData("articles/9", "", null)]
    [InlineData("/articles/9", "https://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData("file:///articles/9", "https://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData("urn:item:9", "https://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData("https://news.example/articles/9", "ftp://news.example/articles/9", "https://news.example/articles/9")]
    [InlineData(null, "ftp://news.example/articles/9", null)]
    public void Canonical_UnusableAbout_FallsBackToLink(string? about, string? link, string? expected)
    {
        // Arrange
        string? source = about;

        // Act
        string? id = ItemIds.Canonical(source, link);

        // Assert
        Assert.Equal(expected, id);
    }

    /// <summary>
    /// The RSS 2.0 id is the trimmed <c>guid</c>, else the link: an absolute http(s) value gets scheme and host in lower case and loses
    /// its fragment, a <c>guid</c> that is not an http(s) URL stays as it is, and a link that is not an absolute http(s) URL gives no id.
    /// </summary>
    [Theory]
    [InlineData("  HTTPS://News.Example/A/1?Page=2#x  ", "https://news.example/b", "https://news.example/A/1?Page=2")]
    [InlineData("tag-0001", "https://news.example/b", "tag-0001")]
    [InlineData("  tag-0001  ", null, "tag-0001")]
    [InlineData("ftp://news.example/a", "https://news.example/b", "ftp://news.example/a")]
    [InlineData(null, "https://News.Example/b#y", "https://news.example/b")]
    [InlineData("   ", " https://news.example/b ", "https://news.example/b")]
    [InlineData(null, "/b", null)]
    [InlineData(null, "ftp://news.example/b", null)]
    [InlineData("", "", null)]
    [InlineData(null, null, null)]
    public void Rss_GuidOrLink_GivesTheItemId(string? guidValue, string? link, string? expected)
    {
        // Arrange
        string? source = guidValue;

        // Act
        string? id = ItemIds.Rss(source, link);

        // Assert
        Assert.Equal(expected, id);
    }
}
