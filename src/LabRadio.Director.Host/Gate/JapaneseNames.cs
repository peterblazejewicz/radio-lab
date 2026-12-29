// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace LabRadio.Director.Host.Gate;

/// <summary>One row of the name table: a place or an organisation, never a person.</summary>
/// <param name="Japanese">The Japanese form, unique in the table.</param>
/// <param name="English">The English name.</param>
internal sealed record NameRow(string Japanese, string English);

/// <summary>The table of places and organisations, and its look-up in a headline.</summary>
/// <param name="rows">The rows.</param>
internal sealed class JapaneseNames(IEnumerable<NameRow> rows)
{
    private readonly NameRow[] _longestFirst = [.. rows.OrderByDescending(r => r.Japanese.Length)];

    private enum Script
    {
        Other,
        Katakana,
        Latin,
    }

    /// <summary>
    /// Finds the rows whose Japanese form is in a headline. A longer form is taken first and no character counts twice, so 京都 is not
    /// found in 東京都.
    /// </summary>
    /// <param name="headline">The headline.</param>
    /// <returns>The rows in headline order, each once.</returns>
    public IReadOnlyList<NameRow> Find(string headline)
    {
        string text = headline.Normalize(NormalizationForm.FormKC);
        bool[] taken = new bool[text.Length];
        List<(int Start, NameRow Row)> found = [];
        foreach (NameRow row in this._longestFirst)
        {
            int length = row.Japanese.Length;
            for (int i = text.IndexOf(row.Japanese, StringComparison.Ordinal); i >= 0; i = text.IndexOf(row.Japanese, i + 1, StringComparison.Ordinal))
            {
                if (!taken.AsSpan(i, length).Contains(true) && IsWhole(text, i, i + length))
                {
                    taken.AsSpan(i, length).Fill(true);
                    found.Add((i, row));
                }
            }
        }

        return [.. found.OrderBy(f => f.Start).Select(f => f.Row).Distinct()];
    }

    /// <summary>Whether katakana or Latin letters at an end of the form stop there too: インド is not in インドア, and JR is not in JRA.</summary>
    private static bool IsWhole(string text, int start, int end) =>
        (start == 0 || !GoesOn(text[start - 1], text[start])) && (end == text.Length || !GoesOn(text[end - 1], text[end]));

    private static bool GoesOn(char left, char right) => ScriptOf(left) != Script.Other && ScriptOf(left) == ScriptOf(right);

    private static Script ScriptOf(char c) => c switch
    {
        (>= 'ァ' and <= 'ヺ') or 'ー' => Script.Katakana,
        _ when char.IsAsciiLetter(c) => Script.Latin,
        _ => Script.Other,
    };
}
