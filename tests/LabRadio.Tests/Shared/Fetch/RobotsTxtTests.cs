// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Fetch;

namespace LabRadio.Tests.Shared.Fetch;

/// <summary>Tests for the robots.txt parser (RFC 9309).</summary>
public sealed class RobotsTxtTests
{
    private const string Token = "LabRadio";

    /// <summary>The group of the product token wins over <c>*</c>; the token matches case-insensitively.</summary>
    [Theory]
    [InlineData("User-agent: *\nDisallow: /\n\nUser-agent: LabRadio\nAllow: /\n", true)]
    [InlineData("User-agent: *\nDisallow: /\n\nUser-agent: labradio\nAllow: /\n", true)]
    [InlineData("User-agent: *\nAllow: /\n\nUSER-AGENT: LABRADIO/1.0\nDisallow: /rss\n", false)]
    [InlineData("User-agent: *\nDisallow: /rss\n\nUser-agent: OtherBot\nAllow: /\n", false)]
    [InlineData("User-agent: OtherBot\nDisallow: /\n", true)]
    [InlineData("", true)]
    [InlineData("User-agent: LabRadio\nDisallow:\n\nUser-agent: *\nDisallow: /\n", true)]
    [InlineData("User-agent: LabRadio\nAllow:\n\nUser-agent: *\nDisallow: /\n", true)]
    public void IsAllowed_Groups_ChoosesTheTokenGroupElseStar(string text, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        bool allowed = robots.IsAllowed(Token, "/rss");

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>A leading UTF-8 byte order mark does not hide the first line: the group opens and its rules apply.</summary>
    [Theory]
    [InlineData("\uFEFFUser-agent: *\nDisallow: /\n", false)]
    [InlineData("\uFEFFUser-agent: LabRadio\nDisallow: /rss\n", false)]
    [InlineData("\uFEFF# comment\nUser-agent: *\nDisallow: /\n", false)]
    public void IsAllowed_LeadingByteOrderMark_IsIgnored(string text, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        bool allowed = robots.IsAllowed(Token, "/rss");

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>Consecutive user-agent lines form one group; groups for the same agent are combined.</summary>
    [Theory]
    [InlineData("User-agent: OtherBot\nUser-agent: LabRadio\nDisallow: /rss\n", false)]
    [InlineData("User-agent: LabRadio\nAllow: /a\n\nUser-agent: LabRadio\nDisallow: /rss\n", false)]
    [InlineData("User-agent: LabRadio\nDisallow: /x\nUser-agent: OtherBot\nDisallow: /rss\n", true)]
    public void IsAllowed_GroupLines_FormAndCombineGroups(string text, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        bool allowed = robots.IsAllowed(Token, "/rss");

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>The longest matching pattern wins; on a tie <c>allow</c> wins.</summary>
    [Theory]
    [InlineData("User-agent: *\nDisallow: /\nAllow: /rss\n", "/rss", true)]
    [InlineData("User-agent: *\nAllow: /\nDisallow: /rss\n", "/rss", false)]
    [InlineData("User-agent: *\nDisallow: /rss\nAllow: /rss\n", "/rss", true)]
    [InlineData("User-agent: *\nAllow: /rss\nDisallow: /rss\n", "/rss", true)]
    [InlineData("User-agent: *\nDisallow: /rs\n", "/rss/feed", false)]
    [InlineData("User-agent: *\nDisallow: /rss/feed\n", "/rss", true)]
    public void IsAllowed_Rules_LongestMatchWinsAllowOnTie(string text, string path, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        bool allowed = robots.IsAllowed(Token, path);

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary><c>*</c> matches any sequence and <c>$</c> anchors the end.</summary>
    [Theory]
    [InlineData("Disallow: /*.rss", "/etc/news.rss", false)]
    [InlineData("Disallow: /*.rss$", "/etc/news.rss", false)]
    [InlineData("Disallow: /*.rss$", "/etc/news.rss?x=1", true)]
    [InlineData("Disallow: /etc/*/latest", "/etc/en/latest.rss", false)]
    [InlineData("Disallow: /etc/*/latest", "/etc/latest.rss", true)]
    [InlineData("Disallow: /rss$", "/rss", false)]
    [InlineData("Disallow: /rss$", "/rss2", true)]
    [InlineData("Disallow: *", "/rss", false)]
    public void IsAllowed_Wildcards_MatchAndAnchor(string rule, string path, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse("User-agent: *\n" + rule + "\n");

        // Act
        bool allowed = robots.IsAllowed(Token, path);

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>Comments, unknown lines, rules before any group and empty patterns are ignored.</summary>
    [Theory]
    [InlineData("Disallow: /rss\nUser-agent: *\nAllow: /x\n", true)]
    [InlineData("User-agent: * # every robot\nDisallow: /rss # the feed\n", false)]
    [InlineData("# User-agent: *\n# Disallow: /rss\n", true)]
    [InlineData("User-agent: *\nCrawl-delay: 10\nSitemap: https://news.example/map.xml\nDisallow:\n", true)]
    [InlineData("User-agent: *\nnot a rule line\nDisallow: /rss\n", false)]
    [InlineData("User-agent: *\r\nDisallow: /rss\r\n", false)]
    public void IsAllowed_CommentsAndUnknownLines_AreIgnored(string text, bool expected)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        bool allowed = robots.IsAllowed(Token, "/rss");

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>
    /// The crawl delay is the <c>Crawl-delay</c> of the chosen group (the token's group over <c>*</c>) in decimal seconds; a
    /// non-numeric or negative value is ignored, a group without the line gives none, and the line ends a run of user-agent lines.
    /// </summary>
    /// <param name="text">The robots.txt body.</param>
    /// <param name="expectedSeconds">The crawl delay in seconds, or null for none.</param>
    [Theory]
    [InlineData("User-agent: *\nCrawl-delay: 8\n", 8.0)]
    [InlineData("User-agent: *\nCrawl-delay: 8\n\nUser-agent: LabRadio\nCrawl-delay: 12\n", 12.0)]
    [InlineData("User-agent: LabRadio\nDisallow: /x\n\nUser-agent: *\nCrawl-delay: 8\n", null)]
    [InlineData("User-agent: *\nCrawl-delay: 2.5\n", 2.5)]
    [InlineData("User-agent: *\nCrawl-delay: soon\n", null)]
    [InlineData("User-agent: *\nCrawl-delay: -3\n", null)]
    [InlineData("User-agent: *\nDisallow: /x\n", null)]
    [InlineData("User-agent: *\nCrawl-delay: 8\nUser-agent: LabRadio\nDisallow: /x\n", null)]
    public void CrawlDelay_Groups_GivesTheChosenGroupsValue(string text, double? expectedSeconds)
    {
        // Arrange
        RobotsTxt robots = RobotsTxt.Parse(text);

        // Act
        TimeSpan? delay = robots.CrawlDelay(Token);

        // Assert
        Assert.Equal(expectedSeconds, delay?.TotalSeconds);
    }
}
