// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Gate;

/// <summary>Tests for the checks of two translations of one Japanese headline and for the choice between them.</summary>
public sealed class TranslationGateTests
{
    private const string ItemId = "item-1";
    private const string Headline = "図書館が本340冊を貸し出し";
    private const string Clean = "The library lent 340 books.";

    /// <summary>Without both texts there is nothing to compare.</summary>
    /// <param name="first">The first text.</param>
    /// <param name="second">The second text.</param>
    [Theory]
    [InlineData("", Clean)]
    [InlineData("  ", Clean)]
    [InlineData(Clean, "")]
    [InlineData(Clean, "\n")]
    [InlineData("", "")]
    public void Choose_OneTextBlank_DropsAsEmpty(string first, string second)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(Headline, first, second);

        // Assert
        AssertDropped(text, check, GateRule.Empty, string.Empty);
    }

    /// <summary>Kana, ideographs, Japanese punctuation and full-width forms fail a text.</summary>
    /// <param name="character">The character.</param>
    [Theory]
    [InlineData("、")]
    [InlineData("あ")]
    [InlineData("ー")]
    [InlineData("ㇰ")]
    [InlineData("㐂")]
    [InlineData("図")]
    [InlineData("\uF900")]
    [InlineData("！")]
    [InlineData("ｱ")]
    [InlineData("𠮷")]
    [InlineData("\u3000")]
    [InlineData("\u30FF")]
    [InlineData("\u31FF")]
    [InlineData("\uFF00")]
    [InlineData("\uFFEF")]
    public void Choose_JapaneseCharacter_DropsAsJapaneseText(string character)
    {
        // Arrange
        string translation = $"The library lent {character} 340 books.";

        // Act
        (string? text, GateCheck check) = Choose(Headline, translation, translation);

        // Assert
        AssertDropped(text, check, GateRule.JapaneseText, character);
    }

    /// <summary>Accents, typographic quotes and dashes are no Japanese characters.</summary>
    [Fact]
    public void Choose_AccentsAndQuotes_Passes()
    {
        // Arrange
        const string Translation = "The café “library” lent 340 books — today’s news.";

        // Act
        (string? text, GateCheck check) = Choose(Headline, Translation, Translation);

        // Assert
        AssertPassed(text, check, Translation);
    }

    /// <summary>A number of the text must have the value and the kind of a number of the headline.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="translation">Both translations.</param>
    /// <param name="token">The number that fails.</param>
    [Theory]
    [InlineData(Headline, "The library lent 350 books.", "350")]
    [InlineData("図書館が3時間休館", "The library closes at 3 a.m.", "3 a.m.")]
    [InlineData("図書館が27年ぶりに再開", "The library reopens in 2027.", "2027")]
    [InlineData("図書館が令和8年に再開", "The library reopens in 2026.", "2026")]
    [InlineData(Headline, "The library lent books for the first time.", "first")]
    [InlineData("図書館が初の休館", "The library closes for the second time.", "second")]
    public void Choose_NumberNotInHeadline_DropsAsNumber(string headline, string translation, string token)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(headline, translation, translation);

        // Assert
        AssertDropped(text, check, GateRule.Number, token);
    }

    /// <summary>A number of the headline passes in any form; one that the text leaves out, a bare "one", or a fraction that is not read, fails nothing.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="translation">Both translations.</param>
    [Theory]
    [InlineData("図書館が1億2000万円を寄付", "The library gave 120 million yen.")]
    [InlineData("図書館が午後3時半に開館", "The library opens at 3:30 p.m.")]
    [InlineData("図書館が27年に再開", "The library reopens in 2027.")]
    [InlineData("図書館の3割が休館", "Thirty percent of the libraries close.")]
    [InlineData("図書館が初の休館", "The library closes for the first time.")]
    [InlineData(Headline, "The library lent books.")]
    [InlineData(Headline, "One of the libraries lent 340 books.")]
    [InlineData(Headline, "The library lent one third of its books.")]
    [InlineData(Headline, "The library lent a quarter of its books.")]
    public void Choose_NumbersOfHeadline_Passes(string headline, string translation)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(headline, translation, translation);

        // Assert
        AssertPassed(text, check, translation);
    }

    /// <summary>A number too large to read fails the text, also when the headline has the same one.</summary>
    [Fact]
    public void Choose_NumberTooLarge_DropsAsNumber()
    {
        // Arrange
        const string TooLarge = "999999999999999999999999999999";
        string translation = $"The library lent {TooLarge} books.";

        // Act
        (string? text, GateCheck check) = Choose($"図書館が本{TooLarge}冊を貸し出し", translation, translation);

        // Assert
        AssertDropped(text, check, GateRule.Number, TooLarge);
    }

    /// <summary>A headline with a number too large to read still gives its text a pass when the text leaves the number out.</summary>
    [Fact]
    public void Choose_NumberTooLargeInHeadlineOnly_Passes()
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose("図書館が本999999999999999999999999999999冊を貸し出し", "The library lent books.", "The library lent books.");

        // Assert
        AssertPassed(text, check, "The library lent books.");
    }

    /// <summary>A number word without a readable value fails in any case, also when the headline has the same value.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="word">The word.</param>
    [Theory]
    [InlineData("図書館の本の5割", "half")]
    [InlineData("図書館が2回休館", "twice")]
    [InlineData("図書館に数十人", "dozens")]
    [InlineData("図書館に数百人", "hundreds")]
    [InlineData("図書館に数千人", "thousands")]
    [InlineData("図書館に数百万人", "millions")]
    [InlineData("図書館に数十億円", "billions")]
    [InlineData("図書館に数兆円", "trillions")]
    [InlineData("図書館が正午に開館", "noon")]
    [InlineData("図書館が午前0時に閉館", "midnight")]
    public void Choose_UnreadNumberWord_DropsAsNumberInAnyCase(string headline, string word)
    {
        // Arrange
        string lower = $"The library news: {word}.";
        string upper = $"The library news: {word.ToUpperInvariant()}.";

        // Act
        (string? lowerText, GateCheck lowerCheck) = Choose(headline, lower, lower);
        (string? upperText, GateCheck upperCheck) = Choose(headline, upper, upper);

        // Assert
        AssertDropped(lowerText, lowerCheck, GateRule.Number, word);
        AssertDropped(upperText, upperCheck, GateRule.Number, word.ToUpperInvariant());
    }

    /// <summary>A name passes from the other text, from a table row of the headline, as a common word, and split or joined.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="first">The first text, which has the name.</param>
    /// <param name="second">The second text.</param>
    [Theory]
    [InlineData(Headline, "Zorvath lent books.", "The books of Zorvath were lent.")]
    [InlineData("石川の図書館", "The library of Ishikawa.", "A library.")]
    [InlineData("石川県の図書館", "The library of Ishikawa Prefecture.", "A library.")]
    [InlineData("日銀の図書館", "The library of the Bank of Japan.", "A library.")]
    [InlineData("中国の図書館", "The library of China.", "A library.")]
    [InlineData("中国電力の図書館", "The library of a power company in China.", "A power company's library in China.")]
    [InlineData(Headline, "Quiet library lent books.", "The library lent books.")]
    [InlineData(Headline, "Zor Vath lent books.", "The books of Zorvath were lent.")]
    [InlineData(Headline, "Zorvath lent books.", "The books of Zor-Vath were lent.")]
    [InlineData(Headline, "Zor Va Th lent books.", "The books of Zorvath were lent.")]
    public void Choose_KnownName_PassesTheFirst(string headline, string first, string second)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(headline, first, second);

        // Assert
        AssertPassed(text, check, first);
    }

    /// <summary>A name that only one text has and that nothing explains fails; a table row counts only when its form is in the headline.</summary>
    /// <param name="headline">The headline.</param>
    /// <param name="first">The first text.</param>
    /// <param name="second">The second text.</param>
    /// <param name="token">The part of the first text that fails.</param>
    [Theory]
    [InlineData(Headline, "Zorvath lent books.", "Kelmbor lent books.", "Zorvath")]
    [InlineData(Headline, "Kyoto lent books.", "Osaka lent books.", "Kyoto")]
    [InlineData("石川の図書館", "The library of Ishikawa Zorvath.", "The library of Kelmbor.", "Zorvath")]
    [InlineData("石川の図書館", "The library of Ishikawa Prefecture.", "The library of Kelmbor.", "Prefecture")]
    [InlineData(Headline, "Zor Vath lent books.", "Zorvathel lent books.", "Zor")]
    [InlineData(Headline, "Zorvath lent books.", "Zor of Vath lent books.", "Zorvath")]
    [InlineData(Headline, "Zor Vath met Kelmbor.", "Zorvath met Quombix.", "Kelmbor")]
    [InlineData("中国電力の図書館", "The library of a power company in China.", "The library of Kelmbor.", "China")]
    public void Choose_UnknownName_DropsAsName(string headline, string first, string second, string token)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(headline, first, second);

        // Assert
        AssertDropped(text, check, GateRule.Name, token);
    }

    /// <summary>A kind of institution in one text only fails, whichever text has it.</summary>
    /// <param name="first">The first text.</param>
    /// <param name="second">The second text.</param>
    /// <param name="token">The word for the institution.</param>
    [Theory]
    [InlineData("The school lent books.", "The building lent books.", "school")]
    [InlineData("The building lent books.", "The school lent books.", "school")]
    [InlineData("The hospital lent books.", "The shrine lent books.", "hospital")]
    [InlineData("The Nursing home lent books.", "The home lent books.", "nursing")]
    public void Choose_InstitutionInOneText_DropsAsInstitution(string first, string second, string token)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(Headline, first, second);

        // Assert
        AssertDropped(text, check, GateRule.Institution, token);
    }

    /// <summary>Two words of one kind of institution agree.</summary>
    [Fact]
    public void Choose_SameKindOfInstitution_Passes()
    {
        // Arrange
        const string First = "The clinic lent books.";

        // Act
        (string? text, GateCheck check) = Choose(Headline, First, "Two hospitals lent books.");

        // Assert
        AssertPassed(text, check, First);
    }

    /// <summary>The checks run in the order empty, Japanese character, number, name, institution; the first that fails gives the rule.</summary>
    /// <param name="first">The first text.</param>
    /// <param name="second">The second text.</param>
    /// <param name="rule">The rule.</param>
    /// <param name="token">The token.</param>
    [Theory]
    [Skill("check_translation", typeof(TranslationGate))]
    [InlineData("図 350 Zorvath school", "", GateRule.Empty, "")]
    [InlineData("Zorvath school 350 図", "Kelmbor shrine 350 図", GateRule.JapaneseText, "図")]
    [InlineData("Zorvath school, half of 350", "Kelmbor shrine 350", GateRule.Number, "350")]
    [InlineData("Zorvath school, half", "Kelmbor shrine 350", GateRule.Number, "half")]
    [InlineData("The school of Zorvath", "The shrine of Kelmbor", GateRule.Name, "Zorvath")]
    [InlineData("The school", "The shrine", GateRule.Institution, "school")]
    public void Choose_SeveralFailures_GivesTheFirstRule(string first, string second, GateRule rule, string token)
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(Headline, first, second);

        // Assert
        AssertDropped(text, check, rule, token);
    }

    /// <summary>The first text airs when it passes, also when the second one fails.</summary>
    [Fact]
    public void Choose_FirstPasses_GivesTheFirst()
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(Headline, Clean, "The library lent 350 books.");

        // Assert
        AssertPassed(text, check, Clean);
    }

    /// <summary>The second text airs when only the first one fails; the result is then a pass.</summary>
    [Fact]
    public void Choose_OnlyFirstFails_GivesTheSecond()
    {
        // Arrange & Act
        (string? text, GateCheck check) = Choose(Headline, "The library lent 350 books.", Clean);

        // Assert
        AssertPassed(text, check, Clean);
    }

    /// <summary>When both fail, the stored result has the rule and token of the first text and no overlap score.</summary>
    [Fact]
    public void Choose_BothFail_StoresTheRuleOfTheFirst()
    {
        // Arrange
        DateTimeOffset at = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        // Act
        (string? text, GateCheck check) = Choose(Headline, "The library lent 350 books.", "Zorvath lent 340 books.");
        GateResult result = check.ToResult("2026-12-28", "feed-a", at);

        // Assert
        Assert.Null(text);
        Assert.Equal(new GateResult(ItemId, GateVerdict.Drop, GateRule.Number, "350", 0, "2026-12-28", "feed-a", at), result);
    }

    private static (string? Text, GateCheck Check) Choose(string headline, string first, string second) =>
        new TranslationGate(TestGate.Data).Choose(ItemId, headline, first, second);

    private static void AssertPassed(string? text, GateCheck check, string expected)
    {
        Assert.Equal(expected, text);
        Assert.Equal(new GateCheck(ItemId, GateVerdict.Pass, null, null, 0), check);
    }

    private static void AssertDropped(string? text, GateCheck check, GateRule rule, string token)
    {
        Assert.Null(text);
        Assert.Equal(new GateCheck(ItemId, GateVerdict.Drop, rule, token, 0), check);
    }
}
