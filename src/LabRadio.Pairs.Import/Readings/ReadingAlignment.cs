// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;
using LabRadio.Contracts;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>Splits a sentence into parts, so that the reading of a word stands over its kanji only.</summary>
internal static class ReadingAlignment
{
    /// <summary>The reason of a word whose kana match its reading in no way, or in more than one.</summary>
    public const string NotAligned = "not_aligned";

    /// <summary>Gives the parts of a sentence.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <param name="words">The words of the sentence that have a kanji, in order.</param>
    /// <returns>The parts, whose texts put together are the sentence, and the words, where one that does not align has lost its reading.</returns>
    public static (IReadOnlyList<ReadingPart> Parts, IReadOnlyList<SentenceWord> Words) Align(string sentence, IReadOnlyList<SentenceWord> words)
    {
        List<ReadingPart> parts = [];
        List<SentenceWord> aligned = [];
        int end = 0;
        foreach (SentenceWord word in words)
        {
            IReadOnlyList<ReadingPart>? split = word.Reading is null ? null : Split(word.Text, word.Reading);
            aligned.Add(word.Reading is not null && split is null ? word with { Reading = null, Reason = NotAligned } : word);
            Append(parts, new ReadingPart(sentence[end..word.Start]));
            foreach (ReadingPart part in split ?? [new ReadingPart(word.Text)])
            {
                Append(parts, part);
            }

            end = word.Start + word.Text.Length;
        }

        Append(parts, new ReadingPart(sentence[end..]));
        return (parts, aligned);
    }

    /// <summary>Whether a character is a kanji; the repetition mark counts as one.</summary>
    /// <param name="character">The character.</param>
    /// <returns>True for a kanji.</returns>
    public static bool IsKanji(Rune character) =>
        character.Value is 0x3005 or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x3FFFF);

    /// <summary>Writes the katakana of a text as hiragana; the long-vowel mark and every other character stay.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text in hiragana.</returns>
    public static string ToHiragana(string text) => string.Concat(text.Select(c => c is >= 'ァ' and <= 'ヶ' ? (char)(c - 'ァ' + 'ぁ') : c));

    /// <summary>The parts of one word, or null when its kana do not match the reading in exactly one way.</summary>
    private static List<ReadingPart>? Split(string word, string reading)
    {
        List<(string Text, bool Kanji)> runs = [];
        foreach (Rune character in word.EnumerateRunes())
        {
            bool kanji = IsKanji(character);
            if (runs.Count > 0 && runs[^1].Kanji == kanji)
            {
                runs[^1] = (runs[^1].Text + character, kanji);
            }
            else
            {
                runs.Add((character.ToString(), kanji));
            }
        }

        // The first match with the longest kanji readings and the first with the shortest are the two ends of all ways to match:
        // when they are equal, there is one way.
        string[]? longest = Match(".+");
        if (longest?.SequenceEqual(Match(".+?")!) != true)
        {
            return null;
        }

        return [.. runs.Select((run, i) => new ReadingPart(run.Text, run.Kanji ? longest[i] : null))];

        string[]? Match(string kanjiPattern)
        {
            IEnumerable<string> groups = runs.Select(run => $"({(run.Kanji ? kanjiPattern : Regex.Escape(ToHiragana(run.Text)))})");
            Match match = Regex.Match(reading, $@"\A{string.Concat(groups)}\z", RegexOptions.CultureInvariant);
            return match.Success ? [.. match.Groups.Values.Skip(1).Select(group => group.Value)] : null;
        }
    }

    /// <summary>Adds a part; an empty one is left out, and one without a reading joins a neighbour without a reading.</summary>
    private static void Append(List<ReadingPart> parts, ReadingPart part)
    {
        if (part.Text.Length == 0)
        {
            return;
        }

        if (part.Reading is null && parts.Count > 0 && parts[^1].Reading is null)
        {
            parts[^1] = new ReadingPart(parts[^1].Text + part.Text);
        }
        else
        {
            parts.Add(part);
        }
    }
}
