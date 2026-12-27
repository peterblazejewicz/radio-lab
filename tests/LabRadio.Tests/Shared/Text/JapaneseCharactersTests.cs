// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Text;

namespace LabRadio.Tests.Shared.Text;

/// <summary>Tests for the check that finds Japanese characters in a text.</summary>
public sealed class JapaneseCharactersTests
{
    /// <summary>A text with one Han, Hiragana or Katakana character or the repetition mark is found.</summary>
    /// <param name="text">The text.</param>
    [Theory]
    [InlineData("News 日")]
    [InlineData("𠮷 Radio")]
    [InlineData("豈")]
    [InlineData("々")]
    [InlineData("The の show")]
    [InlineData("ラジオ")]
    [InlineData("ー")]
    [InlineData("ㇰ")]
    [InlineData("ﾗｼﾞｵ")]
    [InlineData("\u3402")]
    [InlineData("ぁ")]
    [InlineData("ゟ")]
    [InlineData("ァ")]
    [InlineData("ヺ")]
    [InlineData("ヿ")]
    [InlineData("ｦ")]
    [InlineData("ﾟ")]
    public void ContainsAny_JapaneseCharacter_IsTrue(string text)
    {
        // Arrange & Act
        bool found = JapaneseCharacters.ContainsAny(text);

        // Assert
        Assert.True(found);
    }

    /// <summary>Latin letters, digits, punctuation of either script, other symbols and the empty text are not found.</summary>
    /// <param name="text">The text.</param>
    [Theory]
    [InlineData("")]
    [InlineData("Tokyo Ōsaka kyū")]
    [InlineData("Episode 12: what's new? (part 3/4) - 100%!")]
    [InlineData("、。「」・゠･｡｢｣､")]
    [InlineData("ＡＢＣ１２３！")]
    [InlineData("\U0001F4FB")]
    public void ContainsAny_NoJapaneseCharacter_IsFalse(string text)
    {
        // Arrange & Act
        bool found = JapaneseCharacters.ContainsAny(text);

        // Assert
        Assert.False(found);
    }
}
