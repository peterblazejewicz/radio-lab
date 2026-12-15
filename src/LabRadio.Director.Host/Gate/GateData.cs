// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// The data files of the names rule: the stop list and the alias table, embedded resources (research.md R11).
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

    private const char CommentMark = '#';
    private const string FormSeparator = " = ";

    private GateData(IReadOnlySet<string> stopWords, IReadOnlyList<IReadOnlyList<IReadOnlyList<WordPart>>> aliasRows, IReadOnlyList<string> failures)
    {
        this.StopWords = stopWords;
        this.AliasRows = aliasRows;
        this.Failures = failures;
    }

    /// <summary>Gets the normal forms of the stop list.</summary>
    public IReadOnlySet<string> StopWords { get; }

    /// <summary>Gets the alias rows; each form of a row is a sequence of word parts.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<WordPart>>> AliasRows { get; }

    /// <summary>Gets the rule breaches of the tables; empty when both are valid.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>Loads both tables from the embedded resources.</summary>
    /// <returns>The gate data.</returns>
    public static GateData LoadEmbedded() => FromLines(ReadResource(StopListResource), ReadResource(AliasTableResource));

    /// <summary>Loads the wire list of <c>Select</c> from its embedded resource with the same loader; <c>#</c> and blank lines are skipped.</summary>
    /// <returns>The wire credits.</returns>
    public static WireCredits LoadWireCredits() => new([.. Content(ReadResource(WireCreditsResource))]);

    /// <summary>Builds the gate data from the lines of the two files; <c>#</c> lines (comments and SPDX headers) and blank lines are skipped.</summary>
    /// <param name="stopListLines">The stop-list lines; each holds one or more words.</param>
    /// <param name="aliasLines">The alias-table lines; each holds one row.</param>
    /// <returns>The gate data with its failures.</returns>
    public static GateData FromLines(IEnumerable<string> stopListLines, IEnumerable<string> aliasLines)
    {
        HashSet<string> stop = new(StringComparer.Ordinal);
        foreach (string line in Content(stopListLines))
        {
            stop.UnionWith(TextNormaliser.Parts(line).Select(p => p.Form));
        }

        List<string> failures = [];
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

        return new GateData(stop, rows, failures);
    }

    private static IEnumerable<string> Content(IEnumerable<string> lines) =>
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
