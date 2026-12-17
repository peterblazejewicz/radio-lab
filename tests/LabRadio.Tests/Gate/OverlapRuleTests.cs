// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the overlap rule of the restatement gate.</summary>
public sealed class OverlapRuleTests
{
    private const string Title = "The town will cut bus fares for older riders from spring";

    /// <summary>A run of 7 words shared with the title passes with score 7.</summary>
    [Fact]
    public void Check_SevenSharedWords_PassesWithScoreSeven()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check("In time a town will cut bus fares for older people.", Title);

        // Assert
        Assert.Equal(GateVerdict.Pass, check.Verdict);
        Assert.Equal(7, check.OverlapScore);
    }

    /// <summary>A run of 8 words shared with the title drops; the token is the run.</summary>
    [Fact]
    public void Check_EightSharedWords_DropsWithTheRunAsToken()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check("In time a town will cut bus fares for older riders.", Title);

        // Assert
        Assert.Equal(GateVerdict.Drop, check.Verdict);
        Assert.Equal(GateRule.Overlap, check.Rule);
        Assert.Equal("town will cut bus fares for older riders", check.Token);
        Assert.Equal(8, check.OverlapScore);
    }

    /// <summary>A shared run of 8 words that holds one name scores 7, because the name does not count, and passes.</summary>
    [Fact]
    public void Check_EightWordRunHoldingAName_PassesWithScoreSeven()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check("Officials in Osaka said the new dock opened today.", "Officials say in Osaka said the new dock opened today");

        // Assert
        Assert.Equal(GateVerdict.Pass, check.Verdict);
        Assert.Equal(7, check.OverlapScore);
    }

    /// <summary>A name inside the source run neither counts nor breaks the run.</summary>
    [Fact]
    public void Check_NameInsideTheRun_IsSkipped()
    {
        // Arrange & Act
        GateCheck check = TestGate.Check(
            "In time a town will cut bus fares for older riders.",
            "The town will cut bus fares for older Sakura riders");

        // Assert
        Assert.Equal(GateVerdict.Drop, check.Verdict);
        Assert.Equal(GateRule.Overlap, check.Rule);
        Assert.Equal(8, check.OverlapScore);
    }

    /// <summary>The run limit is the policy constant 8.</summary>
    [Fact]
    public void RunLimit_Pinned_IsEightWords()
    {
        // Arrange & Act
        const int Limit = OverlapRule.RunLimit;

        // Assert
        Assert.Equal(8, Limit);
    }
}
