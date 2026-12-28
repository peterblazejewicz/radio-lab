// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Gate;

/// <summary>The data files for the Japanese headlines: their selection and the checks of a translation. A list that breaks a rule is reported in <see cref="Failures"/>.</summary>
internal sealed class TranslationData
{
    private TranslationData(
        JapaneseNumbers numbers,
        JapaneseNames names,
        IReadOnlySet<string> unreadNumberWords,
        IReadOnlyDictionary<string, int> institutionKinds,
        IReadOnlySet<string> commonWords,
        IReadOnlySet<string> sections,
        IReadOnlyList<string> failures)
    {
        this.Numbers = numbers;
        this.Names = names;
        this.UnreadNumberWords = unreadNumberWords;
        this.InstitutionKinds = institutionKinds;
        this.CommonWords = commonWords;
        this.Sections = sections;
        this.Failures = failures;
    }

    /// <summary>Gets the reader of the numbers of a headline.</summary>
    public JapaneseNumbers Numbers { get; }

    /// <summary>Gets the table of places and organisations.</summary>
    public JapaneseNames Names { get; }

    /// <summary>Gets the number words that <see cref="NumberRule"/> gives no value.</summary>
    public IReadOnlySet<string> UnreadNumberWords { get; }

    /// <summary>Gets the words for institutions, each with the number of its kind.</summary>
    public IReadOnlyDictionary<string, int> InstitutionKinds { get; }

    /// <summary>Gets the common English words, which are no names even with a capital.</summary>
    public IReadOnlySet<string> CommonWords { get; }

    /// <summary>Gets the codes of the sections whose items may be used.</summary>
    public IReadOnlySet<string> Sections { get; }

    /// <summary>Gets the rule breaches of the lists; empty when all are valid.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>Builds the data from the lines of the files; <c>#</c> lines and blank lines are skipped.</summary>
    /// <param name="counterLines">The counters after a kanji numeral; each line holds one or more.</param>
    /// <param name="exceptionLines">The words with a numeral that is no number; each line holds one or more.</param>
    /// <param name="nameLines">The name table; each line holds one row, a Japanese form and its English name.</param>
    /// <param name="unreadLines">The number words without a value; each line holds one or more.</param>
    /// <param name="institutionLines">The words for institutions; each line holds the words of one kind.</param>
    /// <param name="commonLines">The common English words; each line holds one or more.</param>
    /// <param name="sectionLines">The codes of the allowed sections; each line holds one or more.</param>
    /// <returns>The data with its failures.</returns>
    public static TranslationData FromLines(
        IEnumerable<string> counterLines,
        IEnumerable<string> exceptionLines,
        IEnumerable<string> nameLines,
        IEnumerable<string> unreadLines,
        IEnumerable<string> institutionLines,
        IEnumerable<string> commonLines,
        IEnumerable<string> sectionLines)
    {
        List<string> failures = [];
        string[] counters = Words(counterLines);
        string[] exceptions = Words(exceptionLines);
        List<NameRow> names = ReadNames(nameLines, failures);
        HashSet<string> unread = [.. Words(unreadLines)];
        Dictionary<string, int> institutions = new(StringComparer.Ordinal);
        foreach ((string word, int kind) in GateData.Content(institutionLines).SelectMany((line, kind) => Words([line]).Select(word => (word, kind))))
        {
            if (!institutions.TryAdd(word, kind))
            {
                failures.Add($"The list of institution words has a repeated word ({word}).");
            }
        }

        HashSet<string> common = [.. Words(commonLines)];
        string[] sectionCodes = Words(sectionLines);
        HashSet<string> sections = [.. sectionCodes];
        AddWhenEmpty(failures, counters.Length, "number counters");
        AddWhenEmpty(failures, exceptions.Length, "number exceptions");
        AddWhenEmpty(failures, names.Count, "Japanese names");
        AddWhenEmpty(failures, unread.Count, "unread number words");
        AddWhenEmpty(failures, institutions.Count, "institution words");
        AddWhenEmpty(failures, common.Count, "common words");
        AddWhenEmpty(failures, sections.Count, "allowed sections");
        if (sections.Count < sectionCodes.Length)
        {
            failures.Add("The list of allowed sections has a repeated code.");
        }

        return new TranslationData(new JapaneseNumbers(counters, exceptions), new JapaneseNames(names), unread, institutions, common, sections, failures);
    }

    private static List<NameRow> ReadNames(IEnumerable<string> lines, List<string> failures)
    {
        List<NameRow> rows = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        int number = 0;
        foreach (string line in GateData.Content(lines))
        {
            number++;
            if (line.Split(GateData.FormSeparator, StringSplitOptions.TrimEntries) is [{ Length: > 0 } japanese, { Length: > 0 } english] && seen.Add(japanese))
            {
                rows.Add(new NameRow(japanese, english));
            }
            else
            {
                failures.Add($"The table of Japanese names has a bad or repeated row (row {number}).");
            }
        }

        return rows;
    }

    private static string[] Words(IEnumerable<string> lines) =>
        [.. GateData.Content(lines).SelectMany(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))];

    private static void AddWhenEmpty(List<string> failures, int count, string name)
    {
        if (count == 0)
        {
            failures.Add($"The list of {name} is empty.");
        }
    }
}
