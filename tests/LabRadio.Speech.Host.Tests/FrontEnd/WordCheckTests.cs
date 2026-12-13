// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.FrontEnd;

/// <summary>Tests for the front-end word check (data-model.md "Front-end word check").</summary>
public sealed class WordCheckTests
{
    private readonly WordCheck _check = TestAssets.CreateWordCheck();

    /// <summary>Plain English gives one phoneme sentence whose codepoints are all in the token map.</summary>
    [Fact]
    public void Plain_English_gives_phonemes_in_the_token_map()
    {
        TokenMap tokens = TokenMap.Load(TestAssets.TokensSubset);

        bool ok = this._check.TryPhonemize("Hello world.", out int[][]? phonemes, out string? failedWord);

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
    public void Allowed_characters_pass(string text)
    {
        Assert.True(this._check.TryPhonemize(text, out _, out string? failedWord), failedWord);
    }

    /// <summary>Kanji, emoji and a sign outside the allow-list give the first failing word.</summary>
    [Theory]
    [InlineData("Hello 東京 world.", "東京")]
    [InlineData("Good 😀 morning.", "😀")]
    [InlineData("Hello #world now.", "#world")]
    [InlineData("Hello and Привет.", "Привет.")]
    public void Characters_outside_the_allow_list_name_the_word(string text, string word)
    {
        bool ok = this._check.TryPhonemize(text, out int[][]? phonemes, out string? failedWord);

        Assert.False(ok);
        Assert.Null(phonemes);
        Assert.Equal(word, failedWord);
    }

    /// <summary>A phoneme missing from the token map names the word that produces it.</summary>
    [Fact]
    public void Phoneme_missing_from_the_token_map_names_the_word()
    {
        bool ok = this._check.TryPhonemize("Good ships think.", out _, out string? failedWord);

        Assert.False(ok);
        Assert.Equal("think.", failedWord);
    }

    /// <summary>Rule 1 is checked before rule 3, even when the rule 3 word comes first.</summary>
    [Fact]
    public void Allow_list_is_checked_before_the_token_map()
    {
        bool ok = this._check.TryPhonemize("Think of 東京.", out _, out string? failedWord);

        Assert.False(ok);
        Assert.Equal("東京.", failedWord);
    }

    /// <summary>Rule 2: a word that phonemises to punctuation, space or stress marks only names the word, before rule 3.</summary>
    [Fact]
    public void Word_without_phonemes_is_reported_before_the_token_map()
    {
        Dictionary<string, string> stub = new(StringComparer.Ordinal)
        {
            ["think"] = "θˈɪŋk",
            ["blank"] = "ˈ ˌ.",
            ["think blank"] = "θˈɪŋk ˈ ˌ.",
        };
        WordCheck check = new(text => [stub[text]], TokenMap.Load(TestAssets.TokensSubset));

        bool ok = check.TryPhonemize("think blank", out _, out string? failedWord);

        Assert.False(ok);
        Assert.Equal("blank", failedWord);
    }

    /// <summary>A word made only of punctuation needs no phonemes.</summary>
    [Fact]
    public void Punctuation_only_word_needs_no_phonemes()
    {
        Dictionary<string, string> stub = new(StringComparer.Ordinal)
        {
            ["hello"] = "həlˈoʊ",
            ["hello …"] = "həlˈoʊ …",
        };
        WordCheck check = new(text => [stub[text]], TokenMap.Load(TestAssets.TokensSubset));

        Assert.True(check.TryPhonemize("hello …", out _, out string? failedWord), failedWord);
    }

    /// <summary><c>c</c> followed by U+0327 is merged into <c>ç</c> before the token map is checked.</summary>
    [Fact]
    public void C_with_combining_cedilla_is_merged_before_the_token_map()
    {
        WordCheck check = new(_ => ["çə"], TokenMap.Load(TestAssets.TokensSubset));

        bool ok = check.TryPhonemize("word", out int[][]? phonemes, out string? failedWord);

        Assert.True(ok, failedWord);
        Assert.Equal(['ç', 'ə'], Assert.Single(phonemes!));
    }

    /// <summary>The merge itself, on the codepoint level.</summary>
    [Fact]
    public void Codepoints_merge_c_and_combining_cedilla()
    {
        Assert.Equal([0x00E7, 0x0259, 0x0063], TokenMap.ToCodepoints("çəc"));
    }

    /// <summary>Empty sentences from the phonemiser are removed.</summary>
    [Fact]
    public void Empty_sentences_are_removed()
    {
        WordCheck check = new(text => text == "hello world" ? ["həlˈoʊ.", string.Empty, "wˈɜːld."] : ["wˈʌn"], TokenMap.Load(TestAssets.TokensSubset));

        bool ok = check.TryPhonemize("hello world", out int[][]? phonemes, out string? failedWord);

        Assert.True(ok, failedWord);
        Assert.Equal(2, phonemes!.Length);
    }

    /// <summary>Text that leaves no sentence with phonemes names its first word.</summary>
    [Fact]
    public void Text_without_any_phonemes_names_the_first_word()
    {
        bool ok = this._check.TryPhonemize("... …", out _, out string? failedWord);

        Assert.False(ok);
        Assert.Equal("...", failedWord);
    }

    /// <summary>The token map file format: the first line is the space symbol.</summary>
    [Fact]
    public void Token_map_reads_the_space_symbol_and_skips_nothing_else()
    {
        TokenMap tokens = TokenMap.Load(TestAssets.TokensSubset);

        Assert.True(tokens.Contains(' '));
        Assert.True(tokens.Contains('ç'));
        Assert.False(tokens.Contains('θ'));
        Assert.Equal(57, tokens.Count);
    }
}
