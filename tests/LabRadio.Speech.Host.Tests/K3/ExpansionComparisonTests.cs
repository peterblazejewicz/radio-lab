// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LabRadio.Speech.Host.Tests.K3;

/// <summary>Tests for the K3 expansion comparison (research.md R18) with stubbed phonemes, and for the fixture file.</summary>
public sealed class ExpansionComparisonTests
{
    /// <summary>Punctuation, stress and length marks do not count; equal phonemes and sentence count give expanded.</summary>
    [Fact]
    public void Compare_EqualPhonemesWithMarks_IgnoresMarks()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(
            ["wˈʌn tˈuː."],
            [["wʌn tu"]]);

        // Assert
        Assert.True(result.Expanded);
        Assert.Equal(0, result.Distance);
    }

    /// <summary>A word boundary is not a phoneme: "wʌnhʌndɹɪd" equals "wʌn hʌndɹɪd".</summary>
    [Fact]
    public void Compare_WordBoundaries_AreIgnored()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(["wʌnhʌndɹɪd"], [["wʌn hʌndɹɪd"]]);

        // Assert
        Assert.True(result.Expanded);
    }

    /// <summary>A different phoneme gives misread, with the item phonemes and the closest expected form.</summary>
    [Fact]
    public void Compare_DifferentPhonemes_IsMisreadWithClosestExpectedForm()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(
            ["abc d."],
            [["xyz q"], ["abc e"]]);

        // Assert
        Assert.False(result.Expanded);
        Assert.Equal("abcd", result.ItemPhonemes);
        Assert.Equal("abce", result.Closest);
        Assert.Equal(1, result.Distance);
    }

    /// <summary>The distance is Levenshtein over phoneme codepoints, so a surrogate pair counts once.</summary>
    [Fact]
    public void Compare_SurrogatePair_CountsOneCodepoint()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(["a\U0001D11E"], [["ab"]]);

        // Assert
        Assert.Equal(1, result.Distance);
    }

    /// <summary>The same phonemes in a different number of sentences are misread.</summary>
    [Fact]
    public void Compare_DifferentSentenceCount_IsMisread()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(
            ["abc.", "def."],
            [["abc def."]]);

        // Assert
        Assert.False(result.Expanded);
    }

    /// <summary>Empty sentences are not counted.</summary>
    [Fact]
    public void Compare_EmptySentences_AreNotCounted()
    {
        // Arrange & Act
        ExpansionResult result = ExpansionComparison.Compare(["abc.", " ˈ ", ""], [["abc"]]);

        // Assert
        Assert.True(result.Expanded);
    }

    /// <summary>The fixture parses with 21 items in 7 classes, each with at least one expected form.</summary>
    [Fact]
    public void Load_Fixture_Has21ItemsIn7Classes()
    {
        // Arrange & Act
        ExpansionFixture fixture = ExpansionFixture.Load(ExpansionFixture.DefaultPath("expansion.json"));

        // Assert
        Assert.Equal(7, fixture.Classes.Count);
        Assert.All(fixture.Classes, c => Assert.Equal(3, c.Items.Count));
        Assert.Equal(21, fixture.Classes.Sum(c => c.Items.Count));
        Assert.All(fixture.Classes.SelectMany(c => c.Items), i => Assert.NotEmpty(i.Expected));
    }
}
