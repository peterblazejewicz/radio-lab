// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;

namespace LabRadio.Director.Host.Station;

/// <summary>The drops of one feed per gate rule.</summary>
/// <param name="Number">Drops by the number rule.</param>
/// <param name="Name">Drops by the name rule.</param>
/// <param name="Overlap">Drops by the overlap rule.</param>
/// <param name="Empty">Drops by the empty rule.</param>
/// <param name="JapaneseText">Drops of a translation with a Japanese character.</param>
/// <param name="Institution">Drops of a translation by the institution rule.</param>
internal sealed record RuleDrops(int Number, int Name, int Overlap, int Empty, int JapaneseText, int Institution);

/// <summary>The gate rows of one feed in the window.</summary>
/// <param name="FeedId">The feed.</param>
/// <param name="ItemsChecked">The pass and drop rows of the feed.</param>
/// <param name="Drops">The drops per rule.</param>
internal sealed record FeedDrops(string FeedId, int ItemsChecked, RuleDrops Drops);

/// <summary>The gate drop rates of the window.</summary>
/// <param name="WindowDays">The window in days.</param>
/// <param name="UnparsableLines">The lines of the gate result log that do not parse, over the whole file.</param>
/// <param name="Feeds">The feeds with a row in the window, by feed id.</param>
internal sealed record GateDrops(int WindowDays, int UnparsableLines, IReadOnlyList<FeedDrops> Feeds);

/// <summary>
/// The gate drop rates: the last row of each programme and item in the window up to now, per feed and rule.
/// </summary>
/// <param name="index">The index of the gate result log.</param>
internal sealed class GateDropRates(GateResultIndex index)
{
    /// <summary>Counts the rows in the window.</summary>
    /// <returns>The drop rates.</returns>
    public GateDrops Read()
    {
        (IReadOnlyList<GateResult> rows, int skipped) = index.Recent();
        FeedDrops[] feeds =
        [
            .. rows
                .GroupBy(r => r.FeedId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new FeedDrops(
                    g.Key,
                    g.Count(),
                    new RuleDrops(
                        Drops(g, GateRule.Number),
                        Drops(g, GateRule.Name),
                        Drops(g, GateRule.Overlap),
                        Drops(g, GateRule.Empty),
                        Drops(g, GateRule.JapaneseText),
                        Drops(g, GateRule.Institution)))),
        ];
        return new GateDrops(GateResultIndex.WindowDays, skipped, feeds);
    }

    private static int Drops(IEnumerable<GateResult> rows, GateRule rule) => rows.Count(r => r.Verdict == GateVerdict.Drop && r.Rule == rule);
}
