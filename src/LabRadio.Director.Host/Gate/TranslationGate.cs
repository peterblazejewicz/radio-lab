// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using LabRadio.Contracts;
using LabRadio.Shared.Text;

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// The gate of a translated headline: a code check on two independent translations, each against the Japanese headline and the other
/// one. The rules run in the order empty, Japanese character, number, name, institution; the first failure is the result.
/// </summary>
/// <param name="data">The data files of the gate.</param>
internal sealed class TranslationGate(GateData data)
{
    private readonly TranslationData _data = data.Translation;

    /// <summary>Chooses the first translation when it passes, else the second when it passes, else none.</summary>
    /// <param name="itemId">The item id of the headline.</param>
    /// <param name="headline">The Japanese headline.</param>
    /// <param name="first">The preferred translation.</param>
    /// <param name="second">The other translation.</param>
    /// <returns>The chosen text, or null; and a pass, or the failure of the first translation.</returns>
    public (string? Text, GateCheck Check) Choose(string itemId, string headline, string first, string second)
    {
        GateCheck pass = new(itemId, GateVerdict.Pass, null, null, 0);
        if (this.FirstFailure(headline, first, second) is not { } failure)
        {
            return (first, pass);
        }

        return this.FirstFailure(headline, second, first) is null
            ? (second, pass)
            : (null, new GateCheck(itemId, GateVerdict.Drop, failure.Rule, failure.Token, 0));
    }

    /// <summary>The first rule that a translation fails, with the token that failed; null when it passes.</summary>
    private (GateRule Rule, string Token)? FirstFailure(string headline, string text, string other)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(other))
        {
            return (GateRule.Empty, string.Empty);
        }

        foreach (Rune character in text.EnumerateRunes())
        {
            if (IsJapanese(character))
            {
                return (GateRule.JapaneseText, character.ToString());
            }
        }

        if (NumberRule.FirstFailure(text, this._data.Numbers.Extract(headline)) is { } number)
        {
            return (GateRule.Number, number.Span);
        }

        IReadOnlyList<WordPart> parts = TextNormaliser.Parts(text);
        if (parts.FirstOrDefault(p => this._data.UnreadNumberWords.Contains(p.Form)) is { } unread)
        {
            return (GateRule.Number, unread.Original);
        }

        string[] words = [.. parts.Select(p => p.Form)];
        string[] otherWords = [.. TextNormaliser.Parts(other).Select(p => p.Form)];
        if (this.FirstUnknownName(headline, parts, words, otherWords) is { } name)
        {
            return (GateRule.Name, name.Original);
        }

        return (this.FirstInstitutionOnlyIn(words, otherWords) ?? this.FirstInstitutionOnlyIn(otherWords, words)) is { } institution
            ? (GateRule.Institution, institution)
            : null;
    }

    /// <summary>Kana, ideographs, Japanese punctuation and full-width forms; wider than the characters that Japanese words are written with.</summary>
    private static bool IsJapanese(Rune character) =>
        JapaneseCharacters.IsKanji(character) || character.Value is (>= 0x3000 and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF) or (>= 0xFF00 and <= 0xFFEF);

    /// <summary>
    /// The first name that nothing explains: it is not in the other text, not in the English name of a table row of the headline, not a
    /// common word, and not a split or joined form of words of the other text.
    /// </summary>
    private WordPart? FirstUnknownName(string headline, IReadOnlyList<WordPart> parts, string[] words, string[] otherWords)
    {
        HashSet<string> known = [.. otherWords, .. this._data.Names.Find(headline).SelectMany(r => TextNormaliser.Parts(r.English)).Select(p => p.Form)];
        return parts
            .Where((part, i) => NameRule.IsCandidate(data, part)
                && !known.Contains(part.Form)
                && !this._data.CommonWords.Contains(part.Form)
                && !Enumerable.Range(0, otherWords.Length).Any(start => JoinedEnd(part.Form, otherWords, start) >= 0)
                && !otherWords.Any(word => Enumerable.Range(0, i + 1).Any(start => JoinedEnd(word, words, start) > i)))
            .FirstOrDefault();
    }

    /// <summary>The index after two or more neighbouring words that start here and, written together, are the word; else -1.</summary>
    private static int JoinedEnd(string word, string[] words, int start)
    {
        int length = 0;
        for (int i = start; i < words.Length && string.CompareOrdinal(word, length, words[i], 0, words[i].Length) == 0; i++)
        {
            length += words[i].Length;
            if (length == word.Length)
            {
                return i > start ? i + 1 : -1;
            }
        }

        return -1;
    }

    /// <summary>The first word for a kind of institution that the other words do not name, or null.</summary>
    private string? FirstInstitutionOnlyIn(string[] words, string[] others)
    {
        HashSet<int> kinds = [.. others.Where(this._data.InstitutionKinds.ContainsKey).Select(w => this._data.InstitutionKinds[w])];
        return words.FirstOrDefault(w => this._data.InstitutionKinds.TryGetValue(w, out int kind) && !kinds.Contains(kind));
    }
}
