// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// The data files of the gate: the stop list and the alias table of the names rule, and the lists for the Japanese headlines.
/// A table that breaks a rule is reported in <see cref="Failures"/>; the start-up checks stop start-up on it.
/// </summary>
internal sealed class GateData
{
    /// <summary>The most rows the alias table may hold (policy value).</summary>
    public const int MaxAliasRows = 20;

    /// <summary>The fewest forms an alias row may hold (policy value).</summary>
    public const int MinAliasForms = 2;

    /// <summary>The manifest name of the embedded stop list.</summary>
    internal const string StopListResource = "LabRadio.Director.Host.Gate.Data.stop-list.txt";

    /// <summary>The manifest name of the embedded alias table.</summary>
    internal const string AliasTableResource = "LabRadio.Director.Host.Gate.Data.alias-table.txt";

    /// <summary>The manifest name of the embedded wire list of <c>Select</c>.</summary>
    internal const string WireCreditsResource = "LabRadio.Director.Host.Source.Data.wire-credits.txt";

    /// <summary>The manifest name of the embedded counters after a kanji numeral.</summary>
    internal const string NumberCountersResource = "LabRadio.Director.Host.Gate.Data.number-counters.txt";

    /// <summary>The manifest name of the embedded words with a numeral that is no number.</summary>
    internal const string NumberExceptionsResource = "LabRadio.Director.Host.Gate.Data.number-exceptions.txt";

    /// <summary>The manifest name of the embedded table of places and organisations.</summary>
    internal const string JapaneseNamesResource = "LabRadio.Director.Host.Gate.Data.japanese-names.txt";

    /// <summary>The manifest name of the embedded number words without a value.</summary>
    internal const string UnreadNumberWordsResource = "LabRadio.Director.Host.Gate.Data.unread-number-words.txt";

    /// <summary>The manifest name of the embedded words for institutions.</summary>
    internal const string InstitutionWordsResource = "LabRadio.Director.Host.Gate.Data.institution-words.txt";

    /// <summary>The manifest name of the embedded sections of the Japanese feed that may be used.</summary>
    internal const string JapaneseSectionsResource = "LabRadio.Director.Host.Source.Data.japanese-sections.txt";

    /// <summary>The separator of the forms of a table row.</summary>
    internal const string FormSeparator = " = ";

    private const char CommentMark = '#';
    private static readonly string s_commonWordsPath = Path.Combine(AppContext.BaseDirectory, "Gate", "Data", "common-words.txt");

    private GateData(IReadOnlySet<string> stopWords, IReadOnlyList<IReadOnlyList<IReadOnlyList<WordPart>>> aliasRows, TranslationData translation, IReadOnlyList<string> failures)
    {
        this.StopWords = stopWords;
        this.AliasRows = aliasRows;
        this.Translation = translation;
        this.Failures = failures;
    }

    /// <summary>Gets the normal forms of the stop list.</summary>
    public IReadOnlySet<string> StopWords { get; }

    /// <summary>Gets the alias rows; each form of a row is a sequence of word parts.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<WordPart>>> AliasRows { get; }

    /// <summary>Gets the data for the Japanese headlines.</summary>
    public TranslationData Translation { get; }

    /// <summary>Gets the rule breaches of the tables and lists; empty when all are valid.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>
    /// Loads the tables and lists from the embedded resources, and the common words from their file beside the program: they are
    /// third-party data and are not compiled in.
    /// </summary>
    /// <returns>The gate data.</returns>
    public static GateData Load() => Load(s_commonWordsPath);

    /// <summary>Loads the tables and lists from the embedded resources, and the common words from a file.</summary>
    /// <param name="commonWordsPath">The path of the common words; a missing file counts as an empty list.</param>
    /// <returns>The gate data.</returns>
    internal static GateData Load(string commonWordsPath) => FromLines(
        ReadResource(StopListResource),
        ReadResource(AliasTableResource),
        TranslationData.FromLines(
            ReadResource(NumberCountersResource),
            ReadResource(NumberExceptionsResource),
            ReadResource(JapaneseNamesResource),
            ReadResource(UnreadNumberWordsResource),
            ReadResource(InstitutionWordsResource),
            File.Exists(commonWordsPath) ? File.ReadLines(commonWordsPath) : [],
            ReadResource(JapaneseSectionsResource)));

    /// <summary>Loads the wire list of <c>Select</c> from its embedded resource with the same loader; <c>#</c> and blank lines are skipped.</summary>
    /// <returns>The wire credits.</returns>
    public static WireCredits LoadWireCredits() => new([.. Content(ReadResource(WireCreditsResource))]);

    /// <summary>Builds the gate data from the lines of the two files; <c>#</c> lines (comments and SPDX headers) and blank lines are skipped.</summary>
    /// <param name="stopListLines">The stop-list lines; each holds one or more words.</param>
    /// <param name="aliasLines">The alias-table lines; each holds one row.</param>
    /// <param name="translation">The data for a translated headline; its failures count as failures of the gate data.</param>
    /// <returns>The gate data with its failures.</returns>
    public static GateData FromLines(IEnumerable<string> stopListLines, IEnumerable<string> aliasLines, TranslationData translation)
    {
        HashSet<string> stop = new(StringComparer.Ordinal);
        foreach (string line in Content(stopListLines))
        {
            stop.UnionWith(TextNormaliser.Parts(line).Select(p => p.Form));
        }

        List<string> failures = [.. translation.Failures];
        List<IReadOnlyList<IReadOnlyList<WordPart>>> rows = [];
        foreach (string line in Content(aliasLines))
        {
            List<IReadOnlyList<WordPart>> forms = [.. line.Split(FormSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(TextNormaliser.Parts)
                .Where(parts => parts.Count > 0)];
            if (forms.Count < MinAliasForms)
            {
                failures.Add($"An alias table row has fewer than {MinAliasForms} forms (row {rows.Count + 1}).");
                continue;
            }

            rows.Add(forms);
        }

        if (rows.Count > MaxAliasRows)
        {
            failures.Add($"The alias table has {rows.Count} rows; the limit is {MaxAliasRows}.");
        }

        return new GateData(stop, rows, translation, failures);
    }

    /// <summary>The trimmed lines of a data file without <c>#</c> lines and blank lines.</summary>
    /// <param name="lines">The lines of the file.</param>
    /// <returns>The content lines.</returns>
    internal static IEnumerable<string> Content(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != CommentMark);

    private static List<string> ReadResource(string name)
    {
        using Stream stream = typeof(GateData).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded resource {name} is missing.");
        using StreamReader reader = new(stream);
        List<string> lines = [];
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }
}
