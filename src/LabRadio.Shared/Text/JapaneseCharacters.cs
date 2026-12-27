// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace LabRadio.Shared.Text;

/// <summary>Finds the characters that Japanese is written with; punctuation and full-width Latin forms are not counted.</summary>
public static class JapaneseCharacters
{
    /// <summary>
    /// Whether a text has a Han, Hiragana or Katakana character (half-width too) or the repetition mark. The ideographic zero 〇 (U+3007)
    /// is not counted.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True when at least one such character is in the text.</returns>
    public static bool ContainsAny(string text) => text.EnumerateRunes().Any(character => IsKanji(character) || IsKana(character));

    /// <summary>Whether a character is a kanji; the repetition mark counts as one.</summary>
    /// <param name="character">The character.</param>
    /// <returns>True for a kanji.</returns>
    public static bool IsKanji(Rune character) =>
        character.Value is 0x3005 or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x3FFFF);

    /// <summary>The ranges leave out the double hyphen and the middle dots of the Katakana blocks, which are punctuation.</summary>
    private static bool IsKana(Rune character) =>
        character.Value is (>= 0x3041 and <= 0x309F) or (>= 0x30A1 and <= 0x30FA) or (>= 0x30FC and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF) or (>= 0xFF66 and <= 0xFF9F);
}
