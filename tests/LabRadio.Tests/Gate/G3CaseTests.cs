// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>
/// The rule cases of the writer quality gate record, each written again in invented wording as one row of
/// <see cref="RestatementGate.Check"/> against a source title. No real feed item.
/// </summary>
public sealed class G3CaseTests
{
    /// <summary>Each rule case gives its verdict, rule and token.</summary>
    /// <param name="text">The brief text.</param>
    /// <param name="title">The source title.</param>
    /// <param name="verdict">The expected verdict.</param>
    /// <param name="rule">The expected rule, or null on a pass.</param>
    /// <param name="token">The expected token, or null on a pass.</param>
    [Theory]
    [Skill("check_text", typeof(RestatementGate))]

    // Numbers: magnitudes, clock times, ordinals, the bare "one", units and added or changed values.
    [InlineData("The board approved a $4M upgrade.", "Board backs 4 million dollar upgrade", GateVerdict.Pass, null, null)]
    [InlineData("The board approved an upgrade worth 4 million dollars.", "Board backs $4M upgrade", GateVerdict.Pass, null, null)]
    [InlineData("A trust is claiming 318 billion yen.", "Trust files 318 bil. yen claim", GateVerdict.Pass, null, null)]
    [InlineData("The port shut early at 5 p.m.", "Port shuts at 17:00", GateVerdict.Pass, null, null)]
    [InlineData("The port shut early at 17:00.", "Port shuts at 5 p.m.", GateVerdict.Pass, null, null)]
    [InlineData("Ferries stopped at 5 p.m.", "Ferries stop for 5 hours", GateVerdict.Drop, GateRule.Number, "5 p.m.")]
    [InlineData("The port shut at 6 p.m.", "Port shuts at 5 p.m.", GateVerdict.Drop, GateRule.Number, "6 p.m.")]
    [InlineData("He came third in the race.", "Runner takes 3rd place", GateVerdict.Pass, null, null)]
    [InlineData("He came 3rd in the race.", "Runner is third in race", GateVerdict.Pass, null, null)]
    [InlineData("It is the 3 day of the show.", "Show enters its third day", GateVerdict.Pass, null, null)]
    [InlineData("He came fourth in the race.", "Runner takes 3rd place", GateVerdict.Drop, GateRule.Number, "fourth")]
    [InlineData("One of the oldest gates reopened.", "Old gate reopens", GateVerdict.Pass, null, null)]
    [InlineData("The pier reopened, and no one was hurt.", "Pier reopens after repairs", GateVerdict.Pass, null, null)]
    [InlineData("The village spent one million yen.", "Village spends on a new hall", GateVerdict.Drop, GateRule.Number, "one million")]
    [InlineData("The lane closed for one year.", "Lane closes for repairs", GateVerdict.Drop, GateRule.Number, "one")]
    [InlineData("The lane closed for a one-year repair.", "Lane closes for repairs", GateVerdict.Drop, GateRule.Number, "one")]
    [InlineData("Rents rose one percent.", "Rents rise in autumn", GateVerdict.Drop, GateRule.Number, "one")]
    [InlineData("1 rider was hurt.", "Rider hurt in fall", GateVerdict.Drop, GateRule.Number, "1")]
    [InlineData("One million guests came.", "Show draws 1 million guests", GateVerdict.Pass, null, null)]
    [InlineData("Seat prices now reach 500 yen.", "Seat price rises to ¥500", GateVerdict.Pass, null, null)]
    [InlineData("Rents rose 4 percent.", "Rents up 4%", GateVerdict.Pass, null, null)]
    [InlineData("The museum holds 3400 prints.", "Museum holds 3,400 prints", GateVerdict.Pass, null, null)]
    [InlineData("Thirty-two kites flew.", "32 kites fly", GateVerdict.Pass, null, null)]
    [InlineData("Six people were hurt in the crash.", "People hurt in crash", GateVerdict.Drop, GateRule.Number, "Six")]
    [InlineData("The plant cut 9 shifts.", "Plant cuts 6 shifts", GateVerdict.Drop, GateRule.Number, "9")]
    [InlineData("The scheme starts in 2028.", "Scheme starts next year", GateVerdict.Drop, GateRule.Number, "2028")]

    // Names: aliases, possessives, folds, hyphens, the stop list and the first failure.
    [InlineData("The United States will send food.", "U.S. to send food", GateVerdict.Pass, null, null)]
    [InlineData("The U.S. will send food.", "United States to send food", GateVerdict.Pass, null, null)]
    [InlineData("The US will send food.", "U.S. to send food", GateVerdict.Pass, null, null)]
    [InlineData("The United States will help.", "Governor says it will help us", GateVerdict.Drop, GateRule.Name, "United")]
    [InlineData("South Korea launched a rocket.", "S. Korea launches rocket", GateVerdict.Pass, null, null)]
    [InlineData("Hara's crew won.", "Hara wins regatta", GateVerdict.Pass, null, null)]
    [InlineData("Hara won the regatta.", "Hara's crew wins regatta", GateVerdict.Pass, null, null)]
    [InlineData("The Westons' farm won.", "Westons win", GateVerdict.Pass, null, null)]
    [InlineData("Ueno’s stall opened.", "Ueno's stall opens", GateVerdict.Pass, null, null)]
    [InlineData("A Hong Kong bank sued the firm.", "Hong Kong-based bank sues firm", GateVerdict.Pass, null, null)]
    [InlineData("Clark said the deal holds.", "Clark-Lowe backs deal", GateVerdict.Pass, null, null)]
    [InlineData("Clark-Reed said the deal holds.", "Clark-Lowe backs deal", GateVerdict.Drop, GateRule.Name, "Reed")]
    [InlineData("Kyoto hosted the summit.", "Kyōto hosts summit", GateVerdict.Pass, null, null)]
    [InlineData("Kyōto hosted the summit.", "Kyoto hosts summit", GateVerdict.Pass, null, null)]
    [InlineData("Ōno won the award.", "Ono wins award", GateVerdict.Pass, null, null)]
    [InlineData("QRS Inc opened a depot.", "ＱＲＳ Inc opens depot", GateVerdict.Pass, null, null)]
    [InlineData("Officials said the pass is open.", "Pass reopens after snow", GateVerdict.Drop, GateRule.Name, "Officials")]
    [InlineData("Officials said the pass is open.", "Pass reopens, officials say", GateVerdict.Pass, null, null)]
    [InlineData("The pass is open again. It was shut for a day.", "Pass reopens after shutdown for a day", GateVerdict.Pass, null, null)]
    [InlineData("On Tuesday, Japan opened the canal.", "Canal opens", GateVerdict.Pass, null, null)]
    [InlineData("The Japanese canal opens in Nov. and in April.", "Canal opens", GateVerdict.Pass, null, null)]
    [InlineData("The canal in Nagoya opened.", "Canal opens", GateVerdict.Drop, GateRule.Name, "Nagoya")]
    [InlineData("Sendai opened a new canal.", "SENDAI -- New canal opens", GateVerdict.Pass, null, null)]
    [InlineData("Lakeside has a new gallery.", "Gallery opens.Lakeside cheers", GateVerdict.Pass, null, null)]
    [InlineData("The U.N. office met.", "UN office meets", GateVerdict.Pass, null, null)]
    [InlineData("Trains now run less.", "Train service shrinks", GateVerdict.Drop, GateRule.Name, "Trains")]
    [InlineData("the plan won wide backing from many groups.", "Plan wins backing", GateVerdict.Pass, null, null)]
    [InlineData("Jiji reports that the canal opened.", "Canal opens", GateVerdict.Drop, GateRule.Name, "Jiji")]
    [InlineData("Chief Sato met Judge Mori.", "Chief meets judge", GateVerdict.Drop, GateRule.Name, "Sato")]

    // Overlap and rule order.
    [InlineData("In time a town will cut bus fares for older riders.", "The town will cut bus fares for older riders from spring", GateVerdict.Drop, GateRule.Overlap, "town will cut bus fares for older riders")]
    [InlineData("In time a town will cut bus fares for older people.", "The town will cut bus fares for older riders from spring", GateVerdict.Pass, null, null)]
    [InlineData("In time, a town will cut bus fares; for older riders.", "The town will cut bus fares for older riders from spring", GateVerdict.Drop, GateRule.Overlap, "town will cut bus fares for older riders")]
    [InlineData("Hiro said 8 halls opened.", "Halls open", GateVerdict.Drop, GateRule.Number, "8")]
    [InlineData("Hiro said the town will cut bus fares for older riders.", "The town will cut bus fares for older riders from spring", GateVerdict.Drop, GateRule.Name, "Hiro")]
    [InlineData(" ", "Halls open", GateVerdict.Drop, GateRule.Empty, "")]
    public void Check_G3Case_GivesItsVerdictRuleAndToken(string text, string title, GateVerdict verdict, GateRule? rule, string? token)
    {
        // Arrange
        RestatementGate gate = TestGate.Create();

        // Act
        GateCheck check = gate.Check(new Brief("item-1", text), [title]);

        // Assert
        Assert.Equal(verdict, check.Verdict);
        Assert.Equal(rule, check.Rule);
        Assert.Equal(token, check.Token);
    }
}
