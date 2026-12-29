// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Tests.Support;
using LabRadio.Tests.Personas;

namespace LabRadio.Speech.Host.Tests.FrontEnd;

/// <summary>Tests for the front-end word check.</summary>
public sealed class WordCheckTests
{
    private readonly WordCheck _check = TestAssets.CreateWordCheck();

    /// <summary>Plain English gives one phoneme sentence whose codepoints are all in the token map.</summary>
    [Fact]
    public void TryPhonemize_PlainEnglish_GivesPhonemesInTokenMap()
    {
        // Arrange
        TokenMap tokens = TokenMap.Load(TestAssets.TokensSubset);

        // Act
        bool ok = this._check.TryPhonemize("Hello world.", out int[][]? phonemes, out string? failedWord);

        // Assert
        Assert.True(ok, failedWord);
        int[] sentence = Assert.Single(phonemes!);
        Assert.NotEmpty(sentence);
        Assert.All(sentence, cp => Assert.True(tokens.Contains(cp), $"U+{cp:X4}"));
    }

    /// <summary>Latin letters with diacritics and macrons, digits and currency signs pass the allow-list.</summary>
    [Theory]
    [InlineData("Tōkyō and Ōsaka.")]
    [InlineData("A café in Zürich.")]
    [InlineData("It was $5 and 20%.")]
    [InlineData("Wait — what?")]
    public void TryPhonemize_AllowedCharacters_Passes(string text)
    {
        // Arrange & Act
        bool ok = this._check.TryPhonemize(text, out _, out string? failedWord);

        // Assert
        Assert.True(ok, failedWord);
    }

    /// <summary>Kanji, emoji and a sign outside the allow-list give the first failing word.</summary>
    [Theory]
    [InlineData("Hello 東京 world.", "東京")]
    [InlineData("Good 😀 morning.", "😀")]
    [InlineData("Hello #world now.", "#world")]
    [InlineData("Hello and Привет.", "Привет.")]
    public void TryPhonemize_CharactersOutsideAllowList_NamesTheWord(string text, string word)
    {
        // Arrange & Act
        bool ok = this._check.TryPhonemize(text, out int[][]? phonemes, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Null(phonemes);
        Assert.Equal(word, failedWord);
    }

    /// <summary>A phoneme missing from the token map names the word that produces it.</summary>
    [Fact]
    public void TryPhonemize_PhonemeMissingFromTokenMap_NamesTheWord()
    {
        // Arrange & Act
        bool ok = this._check.TryPhonemize("Good ships think.", out _, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Equal("think.", failedWord);
    }

    /// <summary>Rule 1 is checked before rule 3, even when the rule 3 word comes first.</summary>
    [Fact]
    public void TryPhonemize_AllowListRule_RunsBeforeTokenMapRule()
    {
        // Arrange & Act
        bool ok = this._check.TryPhonemize("Think of 東京.", out _, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Equal("東京.", failedWord);
    }

    /// <summary>Rule 2: a word that phonemises to punctuation, space or stress marks only names the word, before rule 3.</summary>
    [Fact]
    [Skill("check_phonemes", typeof(WordCheck))]
    public void TryPhonemize_WordWithoutPhonemes_ReportedBeforeTokenMap()
    {
        // Arrange
        Dictionary<string, string> stub = new(StringComparer.Ordinal)
        {
            ["think"] = "θˈɪŋk",
            ["blank"] = "ˈ ˌ.",
            ["think blank"] = "θˈɪŋk ˈ ˌ.",
        };
        WordCheck check = new(text => [stub[text]], TokenMap.Load(TestAssets.TokensSubset));

        // Act
        bool ok = check.TryPhonemize("think blank", out _, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Equal("blank", failedWord);
    }

    /// <summary>A phoneme that only the full text produces, and no single word, is named by its codepoint.</summary>
    [Fact]
    public void TryPhonemize_MissingPhonemeOnlyInFullText_NamesTheCodepoint()
    {
        // Arrange
        Dictionary<string, string> stub = new(StringComparer.Ordinal)
        {
            ["one"] = "wˈʌn",
            ["two"] = "wˈʌn",
            ["one two"] = "wˈʌnθ",
        };
        WordCheck check = new(text => [stub[text]], TokenMap.Load(TestAssets.TokensSubset));

        // Act
        bool ok = check.TryPhonemize("one two", out int[][]? phonemes, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Null(phonemes);
        Assert.Equal("U+03B8", failedWord);
    }

    /// <summary>A word made only of punctuation needs no phonemes.</summary>
    [Fact]
    public void TryPhonemize_PunctuationOnlyWord_NeedsNoPhonemes()
    {
        // Arrange
        Dictionary<string, string> stub = new(StringComparer.Ordinal)
        {
            ["hello"] = "həlˈoʊ",
            ["hello …"] = "həlˈoʊ …",
        };
        WordCheck check = new(text => [stub[text]], TokenMap.Load(TestAssets.TokensSubset));

        // Act
        bool ok = check.TryPhonemize("hello …", out _, out string? failedWord);

        // Assert
        Assert.True(ok, failedWord);
    }

    /// <summary><c>c</c> followed by U+0327 is merged into <c>ç</c> before the token map is checked.</summary>
    [Fact]
    public void TryPhonemize_CWithCombiningCedilla_MergedBeforeTokenMap()
    {
        // Arrange
        WordCheck check = new(_ => ["çə"], TokenMap.Load(TestAssets.TokensSubset));

        // Act
        bool ok = check.TryPhonemize("word", out int[][]? phonemes, out string? failedWord);

        // Assert
        Assert.True(ok, failedWord);
        Assert.Equal(['ç', 'ə'], Assert.Single(phonemes!));
    }

    /// <summary>The merge itself, on the codepoint level.</summary>
    [Fact]
    public void ToCodepoints_CAndCombiningCedilla_AreMerged()
    {
        // Arrange & Act
        int[] codepoints = TokenMap.ToCodepoints("çəc");

        // Assert
        Assert.Equal([0x00E7, 0x0259, 0x0063], codepoints);
    }

    /// <summary>Empty sentences from the phonemiser are removed.</summary>
    [Fact]
    public void TryPhonemize_EmptySentences_AreRemoved()
    {
        // Arrange
        WordCheck check = new(text => text == "hello world" ? ["həlˈoʊ.", string.Empty, "wˈɜːld."] : ["wˈʌn"], TokenMap.Load(TestAssets.TokensSubset));

        // Act
        bool ok = check.TryPhonemize("hello world", out int[][]? phonemes, out string? failedWord);

        // Assert
        Assert.True(ok, failedWord);
        Assert.Equal(2, phonemes!.Length);
    }

    /// <summary>Text that leaves no sentence with phonemes names its first word.</summary>
    [Fact]
    public void TryPhonemize_TextWithoutPhonemes_NamesTheFirstWord()
    {
        // Arrange & Act
        bool ok = this._check.TryPhonemize("... …", out _, out string? failedWord);

        // Assert
        Assert.False(ok);
        Assert.Equal("...", failedWord);
    }

    /// <summary>The token map file format: the first line is the space symbol.</summary>
    [Fact]
    public void Load_TokenMapFile_ReadsSpaceSymbolAndSkipsNothingElse()
    {
        // Arrange & Act
        TokenMap tokens = TokenMap.Load(TestAssets.TokensSubset);

        // Assert
        Assert.True(tokens.Contains(' '));
        Assert.True(tokens.Contains('ç'));
        Assert.False(tokens.Contains('θ'));
        Assert.Equal(57, tokens.Count);
    }
}
