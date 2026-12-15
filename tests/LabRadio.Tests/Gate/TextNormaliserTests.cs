// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Gate;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the shared text normaliser of the restatement gate (research.md R10, SC-003).</summary>
public sealed class TextNormaliserTests
{
    /// <summary>Full-width letters fold to their ASCII forms (NFKC).</summary>
    [Fact]
    public void Parts_FullWidthLetters_FoldToAscii()
    {
        // Arrange
        const string Text = "ＲＡＩＬ line";

        // Act
        IReadOnlyList<WordPart> parts = TextNormaliser.Parts(Text);

        // Assert
        Assert.Equal(["rail", "line"], parts.Select(p => p.Form));
        Assert.True(parts[0].Capitalised);
    }

    /// <summary>U+2019, U+2018 and U+02BC fold to the ASCII apostrophe.</summary>
    [Theory]
    [InlineData("Kato’s")]
    [InlineData("Kato‘s")]
    [InlineData("Katoʼs")]
    public void Parts_TypographicApostrophe_FoldsBeforeThePossessiveStrip(string word)
    {
        // Arrange & Act
        WordPart part = Assert.Single(TextNormaliser.Parts(word));

        // Assert
        Assert.Equal("kato", part.Form);
        Assert.Equal("Kato's", part.Original);
    }

    /// <summary>The macron fold gives "tokyo" for "Tōkyō"; it needs ICU and fails under invariant globalisation (SC-003, constitution IV).</summary>
    [Fact]
    public void Parts_MacronVowels_FoldToPlainVowelsWithIcu()
    {
        // Arrange
        const string Text = "Tōkyō";

        // Act
        WordPart part = Assert.Single(TextNormaliser.Parts(Text));

        // Assert
        Assert.Equal("tokyo", part.Form);
    }

    /// <summary>A possessive <c>'s</c> and a trailing apostrophe are stripped.</summary>
    [Theory]
    [InlineData("Hayashi's", "hayashi")]
    [InlineData("Millers'", "millers")]
    public void Parts_Possessive_IsStripped(string word, string expected)
    {
        // Arrange & Act
        WordPart part = Assert.Single(TextNormaliser.Parts(word));

        // Assert
        Assert.Equal(expected, part.Form);
    }

    /// <summary>Abbreviation dots are removed from the normal form and kept in the original token.</summary>
    [Fact]
    public void Parts_AbbreviationDots_AreRemovedFromTheForm()
    {
        // Arrange & Act
        WordPart part = Assert.Single(TextNormaliser.Parts("the E.U.").Skip(1));

        // Assert
        Assert.Equal("eu", part.Form);
        Assert.Equal("E.U.", part.Original);
    }

    /// <summary>A missing space after a sentence dot splits the two words.</summary>
    [Fact]
    public void Parts_DotBetweenLetterRuns_SplitsTheWords()
    {
        // Arrange & Act
        IReadOnlyList<WordPart> parts = TextNormaliser.Parts("closed.Westfield");

        // Assert
        Assert.Equal(["closed", "westfield"], parts.Select(p => p.Form));
        Assert.Equal([false, true], parts.Select(p => p.Capitalised));
    }

    /// <summary>A hyphen splits a word; each part keeps its own capital flag.</summary>
    [Fact]
    public void Parts_Hyphen_SplitsWithACapitalFlagPerPart()
    {
        // Arrange & Act
        IReadOnlyList<WordPart> parts = TextNormaliser.Parts("Lyon-based");

        // Assert
        Assert.Equal(["lyon", "based"], parts.Select(p => p.Form));
        Assert.Equal([true, false], parts.Select(p => p.Capitalised));
    }

    /// <summary>Month abbreviations fold to the month names.</summary>
    [Theory]
    [InlineData("Jan.", "january")]
    [InlineData("Sept.", "september")]
    [InlineData("Sep.", "september")]
    [InlineData("Nov.", "november")]
    public void Parts_MonthAbbreviation_FoldsToTheMonthName(string word, string expected)
    {
        // Arrange & Act
        WordPart part = Assert.Single(TextNormaliser.Parts(word));

        // Assert
        Assert.Equal(expected, part.Form);
    }

    /// <summary>Punctuation outside words gives no part.</summary>
    [Fact]
    public void Parts_PunctuationOnly_GivesNoPart()
    {
        // Arrange & Act
        IReadOnlyList<WordPart> parts = TextNormaliser.Parts(" -- , ; ! ");

        // Assert
        Assert.Empty(parts);
    }
}
