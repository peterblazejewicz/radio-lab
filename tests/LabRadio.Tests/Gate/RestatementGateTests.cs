// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the restatement gate: rule order, the first failure and the overlap score.</summary>
public sealed class RestatementGateTests
{
    private const string FeedId = "mainichi-en";
    /// <summary>Blank or white-space text drops with rule <c>empty</c> and score 0.</summary>
    /// <param name="text">The brief text.</param>
    [Theory]
    [InlineData("")]
    [InlineData("  \n\t ")]
    public void Check_BlankText_DropsAsEmptyWithScoreZero(string text)
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(text, "Dock opens");

        // Assert
        Assert.Equal(GateVerdict.Drop, check.Verdict);
        Assert.Equal(GateRule.Empty, check.Rule);
        Assert.Equal(0, check.OverlapScore);
    }

    /// <summary>The number rule runs before the name rule: the first failure gives the rule and the token.</summary>
    [Fact]
    public void Check_NumberAndNameFailures_ReportsTheNumber()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check("Kawa said 9 docks opened.", "Docks open");

        // Assert
        Assert.Equal(GateRule.Number, check.Rule);
        Assert.Equal("9", check.Token);
    }

    /// <summary>The name rule runs before the overlap rule.</summary>
    [Fact]
    public void Check_NameAndOverlapFailures_ReportsTheName()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(
            "Kawa said the town will cut bus fares for older riders.",
            "The town will cut bus fares for older riders from spring");

        // Assert
        Assert.Equal(GateRule.Name, check.Rule);
        Assert.Equal("Kawa", check.Token);
        Assert.Equal(9, check.OverlapScore);
    }

    /// <summary>A pass carries the item id, no rule, no token and the overlap score.</summary>
    [Fact]
    public void Check_CleanRestatement_PassesWithItemIdAndScore()
    {
        // Arrange
        RestatementGate gate = TestGate.Create();
        Brief brief = new("item-42", "A new dock opened by the bay.");

        // Act
        GateCheck check = gate.Check(brief, ["Dock opens by the bay"]);

        // Assert
        Assert.Equal(new GateCheck("item-42", GateVerdict.Pass, null, null, 3), check);
    }

    /// <summary>A failing brief is dropped, never rewritten: the brief is unchanged and the result holds no text.</summary>
    [Fact]
    public void Check_FailingBrief_IsDroppedNotRewritten()
    {
        // Arrange
        Brief brief = new("item-7", "Kawa opened 4 docks.");
        Brief copy = brief with { };

        // Act
        GateCheck check = TestGate.Create().Check(brief, ["Docks open"]);

        // Assert
        Assert.Equal(GateVerdict.Drop, check.Verdict);
        Assert.Equal(copy, brief);
    }

    /// <summary>The check becomes the contract record with the programme, the feed and the time.</summary>
    [Fact]
    public void ToResult_Check_StampsProgrammeFeedAndTime()
    {
        // Arrange
        GateCheck check = new("item-3", GateVerdict.Drop, GateRule.Overlap, "a b c d e f g h", 8);
        DateTimeOffset at = new(2026, 12, 15, 6, 40, 0, TimeSpan.Zero);

        // Act
        GateResult result = check.ToResult("2026-12-15", FeedId, at);

        // Assert
        Assert.Equal(new GateResult("item-3", GateVerdict.Drop, GateRule.Overlap, "a b c d e f g h", 8, "2026-12-15", FeedId, at), result);
    }

    /// <summary>
    /// A gate is built for one feed: it forbids that feed's source name and host in a brief, even when the title has the word, and
    /// lets the other feed's name pass when the title has it.
    /// </summary>
    /// <param name="sourceName">The source name of the gate's feed.</param>
    /// <param name="feedHost">The host of the gate's feed.</param>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <param name="token">The failing name part; null for a pass.</param>
    [Theory]
    [InlineData("nippon.com", "news.example", "A Nippon dock opens.", "Nippon dock opens", "Nippon")]
    [InlineData("nippon.com", "news.example", "A dock opens, news.example says.", "Dock opens", "news")]
    [InlineData("nippon.com", "news.example", "A Mainichi dock opens.", "Mainichi dock opens", null)]
    [InlineData("The Mainichi", "feed.example", "A Mainichi dock opens.", "Mainichi dock opens", "Mainichi")]
    [InlineData("The Mainichi", "feed.example", "A dock opens, feed.example says.", "Dock opens", "feed")]
    [InlineData("The Mainichi", "feed.example", "A Nippon dock opens.", "Nippon dock opens", null)]
    public void Check_GateOfOneFeed_ForbidsThatFeedsSourceNameAndHost(string sourceName, string feedHost, string text, string title, string? token)
    {
        // Arrange
        RestatementGate gate = new(TestGate.Data, sourceName, feedHost);

        // Act
        GateCheck check = gate.Check(new Brief("item-1", text), [title]);

        // Assert
        Assert.Equal(
            token is null ? (GateVerdict.Pass, null, null) : (GateVerdict.Drop, GateRule.Name, token),
            (check.Verdict, check.Rule, check.Token));
    }
}
