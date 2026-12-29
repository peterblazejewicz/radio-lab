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
/// The gate drop rates: one row per programme and item (the last one) over the whole log, then the rows whose time is within the
/// window up to now, per feed and rule.
/// </summary>
/// <param name="log">The gate result log.</param>
/// <param name="time">The clock.</param>
internal sealed class GateDropRates(GateResultLog log, TimeProvider time)
{
    /// <summary>The window of the drop rates in days.</summary>
    public const int WindowDays = 7;

    private static readonly TimeSpan s_window = TimeSpan.FromDays(WindowDays);

    /// <summary>Counts the rows whose time is from now minus the window to now, both included.</summary>
    /// <returns>The drop rates.</returns>
    public GateDrops Read()
    {
        // The row time is an instant kept in the log, so the window starts on the wall clock.
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset start = now - s_window;
        (IReadOnlyList<GateResult> rows, int skipped) = log.ReadLatestCounted();
        FeedDrops[] feeds =
        [
            .. rows
                .Where(r => r.At >= start && r.At <= now)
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
        return new GateDrops(WindowDays, skipped, feeds);
    }

    private static int Drops(IEnumerable<GateResult> rows, GateRule rule) => rows.Count(r => r.Verdict == GateVerdict.Drop && r.Rule == rule);
}
