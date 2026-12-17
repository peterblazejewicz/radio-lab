// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the names rule of the restatement gate.</summary>
public sealed class NameRuleTests
{
    /// <summary>A capitalised output part passes only when it is a source word, a stop word or an alias of a source word.</summary>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <param name="verdict">The expected verdict.</param>
    /// <param name="token">The expected failing part, or null on a pass.</param>
    [Theory]
    [InlineData("Residents said the road is open.", "Road reopens, residents say", GateVerdict.Pass, null)]
    [InlineData("Residents said the road is open.", "Road reopens after the flood", GateVerdict.Drop, "Residents")]
    [InlineData("On Friday, Japan opened the dock.", "Dock opens", GateVerdict.Pass, null)]
    [InlineData("The dock in Kobe opened.", "Dock opens", GateVerdict.Drop, "Kobe")]
    [InlineData("The United Kingdom sent a team.", "U.K. sends team", GateVerdict.Pass, null)]
    [InlineData("The United States sent a team.", "Mayor says the team will join us", GateVerdict.Drop, "United")]
    [InlineData("Mori's shop reopened.", "Mori reopens shop", GateVerdict.Pass, null)]
    [InlineData("Mori's shop reopened.", "Baker reopens shop", GateVerdict.Drop, "Mori's")]
    [InlineData("The E.U. panel met.", "EU panel meets", GateVerdict.Pass, null)]
    [InlineData("The E.U. panel met.", "Panel meets", GateVerdict.Drop, "E.U.")]
    [InlineData("A Kyoto firm grew.", "Kyoto-based firm grows", GateVerdict.Pass, null)]
    [InlineData("Ono-Ward said the plan works.", "Ono-Hall backs plan", GateVerdict.Drop, "Ward")]
    [InlineData("Osaka hosted the fair.", "Ōsaka hosts fair", GateVerdict.Pass, null)]
    [InlineData("Ōita hosted the fair.", "Fair is hosted", GateVerdict.Drop, "Oita")]
    [InlineData("XYZ Ltd opened a plant.", "ＸＹＺ Ltd opens plant", GateVerdict.Pass, null)]
    [InlineData("XYZ Ltd opened a plant.", "Plant opens", GateVerdict.Drop, "XYZ")]
    [InlineData("Ito’s team won.", "Ito's team wins", GateVerdict.Pass, null)]
    [InlineData("Ito’s team won.", "Team wins", GateVerdict.Drop, "Ito's")]
    [InlineData("The dock opened.", "The Mainichi: dock opens", GateVerdict.Pass, null)]
    [InlineData("The dock opened.", "mainichiexample: dock opens", GateVerdict.Pass, null)]
    public void Check_CapitalisedPart_PassesOnlyWhenTheSourceAllowsIt(string text, string title, GateVerdict verdict, string? token)
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(text, title);

        // Assert
        Assert.Equal(verdict, check.Verdict);
        Assert.Equal(verdict == GateVerdict.Drop ? GateRule.Name : null, check.Rule);
        Assert.Equal(token, check.Token);
    }

    /// <summary>The feed's source name and its domain fail as names in any case, even when the source has them.</summary>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <param name="token">The expected failing part.</param>
    [Theory]
    [InlineData("Mainichi reports the dock opened.", "Mainichi: dock opens", "Mainichi")]
    [InlineData("The dock opened, says mainichi.", "Dock opens", "mainichi")]
    [InlineData("The dock opened, says mainichiexample.", "Dock opens", "mainichiexample")]
    [InlineData("Mainichiexample reports the dock opened.", "Mainichiexample: dock opens", "Mainichiexample")]
    public void Check_SourceNameOrDomain_DropsAsName(string text, string title, string token)
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(text, title);

        // Assert
        Assert.Equal(GateVerdict.Drop, check.Verdict);
        Assert.Equal(GateRule.Name, check.Rule);
        Assert.Equal(token, check.Token);
    }
}
