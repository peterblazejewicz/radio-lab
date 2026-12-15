// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace LabRadio.Director.Host.Gate;

/// <summary>One word part of a text: its folded spelling, its normal form and whether it starts with a capital.</summary>
/// <param name="Original">The folded spelling, used as the reported token.</param>
/// <param name="Form">The normal form that the rules compare.</param>
/// <param name="Capitalised">Whether the first letter or digit is an upper-case letter.</param>
internal sealed record WordPart(string Original, string Form, bool Capitalised);

/// <summary>The shared normaliser of the restatement gate (research.md R10). It needs ICU for the folds (constitution IV).</summary>
internal static class TextNormaliser
{
    private const char Apostrophe = '\'';
    private const char Dot = '.';
    private const char Hyphen = '-';
    private const char CombiningMacron = '̄';
    private const string Possessive = "'s";

    private static readonly FrozenDictionary<string, string> s_months = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["jan"] = "january",
        ["feb"] = "february",
        ["mar"] = "march",
        ["apr"] = "april",
        ["jun"] = "june",
        ["jul"] = "july",
        ["aug"] = "august",
        ["sep"] = "september",
        ["sept"] = "september",
        ["oct"] = "october",
        ["nov"] = "november",
        ["dec"] = "december",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Folds a text: NFKC, typographic apostrophes to <c>'</c>, and macrons dropped.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The folded text.</returns>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string decomposed = text.Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD);
        StringBuilder folded = new(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (c == CombiningMacron)
            {
                continue;
            }

            folded.Append(c is '’' or '‘' or 'ʼ' ? Apostrophe : c);
        }

        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Splits a text into word parts in text order.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The word parts; parts without a letter or digit are left out.</returns>
    public static IReadOnlyList<WordPart> Parts(string text)
    {
        string folded = Fold(text);
        List<WordPart> parts = [];
        int start = -1;
        for (int i = 0; i <= folded.Length; i++)
        {
            bool inWord = i < folded.Length && IsWordChar(folded[i]);
            if (inWord && start < 0)
            {
                start = i;
            }
            else if (!inWord && start >= 0)
            {
                AddWord(folded[start..i], parts);
                start = -1;
            }
        }

        return parts;
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c)
        || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
        || c is Apostrophe or Dot or Hyphen;

    private static void AddWord(string word, List<WordPart> parts)
    {
        foreach (string sentencePiece in SplitAtSentenceDots(word))
        {
            foreach (string piece in sentencePiece.Split(Hyphen))
            {
                if (ToPart(piece) is { } part)
                {
                    parts.Add(part);
                }
            }
        }
    }

    /// <summary>Splits after a dot that follows two or more letters and precedes a letter (a missing space after a sentence).</summary>
    private static IEnumerable<string> SplitAtSentenceDots(string word)
    {
        int start = 0;
        for (int i = 2; i < word.Length - 1; i++)
        {
            if (word[i] == Dot && char.IsLetter(word[i - 1]) && char.IsLetter(word[i - 2]) && char.IsLetter(word[i + 1]))
            {
                yield return word[start..(i + 1)];
                start = i + 1;
            }
        }

        yield return word[start..];
    }

    private static WordPart? ToPart(string piece)
    {
        int first = 0;
        while (first < piece.Length && !char.IsLetterOrDigit(piece[first]))
        {
            first++;
        }

        int end = piece.Length;
        while (end > first && !char.IsLetterOrDigit(piece[end - 1]))
        {
            end--;
        }

        if (first >= end)
        {
            return null;
        }

        // An abbreviation keeps its last dot in the reported token ("U.S.").
        string original = piece[first..end];
        if (end < piece.Length && piece[end] == Dot && original.Contains(Dot, StringComparison.Ordinal))
        {
            original += Dot;
        }

        string form = original.ToLowerInvariant();
        if (form.EndsWith(Possessive, StringComparison.Ordinal))
        {
            form = form[..^Possessive.Length];
        }

        form = form.Replace(Dot.ToString(), string.Empty, StringComparison.Ordinal).Trim(Apostrophe);
        if (form.Length == 0)
        {
            return null;
        }

        if (s_months.TryGetValue(form, out string? month))
        {
            form = month;
        }

        return new WordPart(original, form, char.IsUpper(original[0]));
    }
}
