// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LabRadio.Speech.Host.Tests.K3;

/// <summary>Tests for the K3 expansion comparison (research.md R18) with stubbed phonemes, and for the fixture file.</summary>
public sealed class ExpansionComparisonTests
{
    /// <summary>Punctuation, stress and length marks do not count; equal phonemes and sentence count give expanded.</summary>
    [Fact]
    public void Marks_are_ignored_when_the_phonemes_are_equal()
    {
        ExpansionResult result = ExpansionComparison.Compare(
            ["wˈʌn tˈuː."],
            [["wʌn tu"]]);

        Assert.True(result.Expanded);
        Assert.Equal(0, result.Distance);
    }

    /// <summary>A word boundary is not a phoneme: "wʌnhʌndɹɪd" equals "wʌn hʌndɹɪd".</summary>
    [Fact]
    public void Word_boundaries_are_ignored()
    {
        ExpansionResult result = ExpansionComparison.Compare(["wʌnhʌndɹɪd"], [["wʌn hʌndɹɪd"]]);

        Assert.True(result.Expanded);
    }

    /// <summary>A different phoneme gives misread, with the item phonemes and the closest expected form.</summary>
    [Fact]
    public void Different_phonemes_are_misread_with_the_closest_expected_form()
    {
        ExpansionResult result = ExpansionComparison.Compare(
            ["abc d."],
            [["xyz q"], ["abc e"]]);

        Assert.False(result.Expanded);
        Assert.Equal("abcd", result.ItemPhonemes);
        Assert.Equal("abce", result.Closest);
        Assert.Equal(1, result.Distance);
    }

    /// <summary>The distance is Levenshtein over phoneme codepoints, so a surrogate pair counts once.</summary>
    [Fact]
    public void Distance_counts_codepoints()
    {
        ExpansionResult result = ExpansionComparison.Compare(["a\U0001D11E"], [["ab"]]);

        Assert.Equal(1, result.Distance);
    }

    /// <summary>The same phonemes in a different number of sentences are misread.</summary>
    [Fact]
    public void Different_sentence_count_is_misread()
    {
        ExpansionResult result = ExpansionComparison.Compare(
            ["abc.", "def."],
            [["abc def."]]);

        Assert.False(result.Expanded);
    }

    /// <summary>Empty sentences are not counted.</summary>
    [Fact]
    public void Empty_sentences_are_not_counted()
    {
        ExpansionResult result = ExpansionComparison.Compare(["abc.", " ˈ ", ""], [["abc"]]);

        Assert.True(result.Expanded);
    }

    /// <summary>The fixture parses with 21 items in 7 classes, each with at least one expected form.</summary>
    [Fact]
    public void Fixture_has_21_items_in_7_classes()
    {
        ExpansionFixture fixture = ExpansionFixture.Load(ExpansionFixture.DefaultPath());

        Assert.Equal(7, fixture.Classes.Count);
        Assert.All(fixture.Classes, c => Assert.Equal(3, c.Items.Count));
        Assert.Equal(21, fixture.Classes.Sum(c => c.Items.Count));
        Assert.All(fixture.Classes.SelectMany(c => c.Items), i => Assert.NotEmpty(i.Expected));
    }
}
