// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;

namespace LabRadio.Speech.Host.Tests.K3;

/// <summary>The result of one comparison: expanded, or misread with the closest expected form.</summary>
/// <param name="Expanded">True when the normalised phonemes and the sentence count equal an expected form.</param>
/// <param name="ItemPhonemes">The normalised item phonemes, sentences joined by <c>|</c>, no spaces.</param>
/// <param name="Closest">The normalised expected phonemes at the smallest distance, sentences joined by <c>|</c>, no spaces.</param>
/// <param name="Distance">The Levenshtein distance over phoneme codepoints to <paramref name="Closest"/>.</param>
internal sealed record ExpansionResult(bool Expanded, string ItemPhonemes, string Closest, int Distance);

/// <summary>One fixture item.</summary>
/// <param name="Sentence">The carrier sentence with the unexpanded token.</param>
/// <param name="Expected">The read-aloud forms.</param>
internal sealed record ExpansionItem(string Sentence, IReadOnlyList<string> Expected);

/// <summary>One fixture class.</summary>
/// <param name="Class">The class name.</param>
/// <param name="Items">The items.</param>
internal sealed record ExpansionClass(string Class, IReadOnlyList<ExpansionItem> Items);

/// <summary>The K3 expansion fixture (data-model.md "K3 expansion fixture").</summary>
/// <param name="Classes">The classes.</param>
internal sealed record ExpansionFixture(IReadOnlyList<ExpansionClass> Classes)
{
    private static readonly JsonSerializerOptions s_options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Finds <c>tests/fixtures/k3/&lt;file name&gt;</c> above the test output folder.</summary>
    /// <param name="fileName">The fixture file name, for example <c>expansion.json</c>.</param>
    /// <returns>The path of the fixture file.</returns>
    public static string DefaultPath(string fileName)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "tests", "fixtures", "k3", fileName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException($"tests/fixtures/k3/{fileName} was not found above the test output folder.");
    }

    /// <summary>Reads the fixture file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The parsed fixture.</returns>
    public static ExpansionFixture Load(string path) =>
        JsonSerializer.Deserialize<ExpansionFixture>(File.ReadAllText(path), s_options)!;
}

/// <summary>The K3 comparison (research.md R18): normalised phoneme sequences (white space removed: a word boundary is not a phoneme), Levenshtein distance over codepoints.</summary>
internal static class ExpansionComparison
{
    /// <summary>Compares the item's phoneme sentences with each expected form.</summary>
    /// <param name="item">The phonemes of the item sentence, one string per sentence.</param>
    /// <param name="expected">The phonemes of each expected form, one string per sentence.</param>
    /// <returns><c>Expanded</c> when one form has the same normalised sentences; otherwise the closest form.</returns>
    public static ExpansionResult Compare(IReadOnlyList<string> item, IReadOnlyList<IReadOnlyList<string>> expected)
    {
        string[] itemSentences = Normalize(item);
        string itemText = string.Join('|', itemSentences);
        ExpansionResult? best = null;
        foreach (IReadOnlyList<string> form in expected)
        {
            string formText = string.Join('|', Normalize(form));
            int distance = Levenshtein(ToCodepoints(itemText), ToCodepoints(formText));
            if (best is null || distance < best.Distance)
            {
                best = new ExpansionResult(distance == 0, itemText, formText, distance);
            }
        }

        return best ?? throw new ArgumentException("At least one expected form is required.", nameof(expected));
    }

    private static string[] Normalize(IReadOnlyList<string> sentences) =>
        [.. sentences.Select(NormalizeSentence).Where(s => s.Length > 0)];

    private static string NormalizeSentence(string sentence)
    {
        StringBuilder text = new();
        foreach (Rune rune in sentence.EnumerateRunes().Where(r => !Rune.IsPunctuation(r) && "ˈˌːˑ".IndexOf((char)(r.IsBmp ? r.Value : 0)) < 0))
        {
            text.Append(rune.ToString());
        }

        return string.Concat(text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static int[] ToCodepoints(string text) => [.. text.EnumerateRunes().Select(r => r.Value)];

    private static int Levenshtein(int[] a, int[] b)
    {
        int[] row = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }

        return row[b.Length];
    }
}
