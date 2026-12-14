// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace LabRadio.Speech.Host.FrontEnd;

/// <summary>
/// The front-end word check (data-model.md "Front-end word check", FR-003). espeak reads unknown scripts as names, so
/// "a word without phonemes" is three rules, in order: (1) every character is in the allow-list; (2) each word alone
/// phonemises to more than punctuation, space or stress marks; (3) every phoneme codepoint of the text is in the token map.
/// </summary>
/// <param name="phonemize">The phonemiser: text to one IPA string per sentence.</param>
/// <param name="tokens">The model's token map.</param>
internal sealed class WordCheck(Func<string, IReadOnlyList<string>> phonemize, TokenMap tokens)
{
    private const string Punctuation = ".,;:!?'‘’\"“”-–—…()%&/";
    private const string Currency = "$¥€£";
    private const string StressMarks = "ˈˌ";

    /// <summary>Phonemises the text, or names the first word that fails a rule.</summary>
    /// <param name="text">The spoken text (the request text after written-form expansion).</param>
    /// <param name="phonemes">One codepoint array per non-empty sentence, when every rule passes.</param>
    /// <param name="failedWord">The first failing word, when a rule fails.</param>
    /// <returns>True when every rule passes.</returns>
    public bool TryPhonemize(string text, [NotNullWhen(true)] out int[][]? phonemes, [NotNullWhen(false)] out string? failedWord)
    {
        phonemes = null;
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        failedWord = words.FirstOrDefault(w => !w.EnumerateRunes().All(IsAllowed));
        if (failedWord is not null)
        {
            return false;
        }

        string?[] wordPhonemes = new string?[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i].Trim(Punctuation.ToCharArray()).Length == 0)
            {
                continue;
            }

            wordPhonemes[i] = string.Concat(phonemize(words[i]));
            if (!wordPhonemes[i]!.EnumerateRunes().Any(IsPhoneme))
            {
                failedWord = words[i];
                return false;
            }
        }

        int[][] sentences = [.. phonemize(text).Select(TokenMap.ToCodepoints).Where(s => s.Length > 0)];
        if (sentences.Length == 0)
        {
            failedWord = words.Length > 0 ? words[0] : text;
            return false;
        }

        int? missing = sentences.SelectMany(s => s).Where(cp => !tokens.Contains(cp)).Cast<int?>().FirstOrDefault();
        if (missing is int codepoint)
        {
            int index = Array.FindIndex(wordPhonemes, p => p is not null && TokenMap.ToCodepoints(p).Any(cp => !tokens.Contains(cp)));
            failedWord = index >= 0 ? words[index] : string.Create(CultureInfo.InvariantCulture, $"U+{codepoint:X4}");
            return false;
        }

        phonemes = sentences;
        return true;
    }

    private static bool IsAllowed(Rune rune)
    {
        int c = rune.Value;
        return c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
            || (c is (>= 0x00C0 and <= 0x024F) or (>= 0x1E00 and <= 0x1EFF) && c is not (0x00D7 or 0x00F7) && Rune.IsLetter(rune))
            || c is >= 0x0300 and <= 0x036F
            || (rune.IsBmp && (Punctuation.Contains((char)c, StringComparison.Ordinal) || Currency.Contains((char)c, StringComparison.Ordinal)));
    }

    private static bool IsPhoneme(Rune rune) =>
        !Rune.IsPunctuation(rune) && !Rune.IsWhiteSpace(rune) && !(rune.IsBmp && StressMarks.Contains((char)rune.Value, StringComparison.Ordinal));
}
