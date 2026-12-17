// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>Reads the as-run log. A line that does not parse is skipped and counted.</summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="logger">The logger of skipped lines.</param>
internal sealed class AsRunReader(StateRootPaths paths, ILogger<AsRunReader> logger)
{
    /// <summary>Gets the records of one programme, in file order.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The records.</returns>
    public IReadOnlyList<AsRunEntry> RecordsOf(string programmeId) =>
        [.. this.ReadAll().Where(r => r.ProgrammeId == programmeId)];

    /// <summary>Gets the programmes made terminal by a programme-level record.</summary>
    /// <returns>The programme ids.</returns>
    public IReadOnlySet<string> TerminalProgrammes() =>
        this.ReadAll().Where(r => r.EntryIndex is null).Select(r => r.ProgrammeId).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the ids of every programme with a record.</summary>
    /// <returns>The programme ids.</returns>
    public IReadOnlySet<string> ProgrammeIds() =>
        this.ReadAll().Select(r => r.ProgrammeId).ToHashSet(StringComparer.Ordinal);

    /// <summary>Gets the item ids that any run played: the ref ids of <c>ended</c> records with outcome <c>played</c>.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> PlayedItemIds() => Played(this.ReadAll());

    /// <summary>Gets the aired item ids: the item ids that a scheduled programme played; a development run's plays do not count.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> AiredItemIds() =>
        Played(this.ReadAll().Where(r => !Programme.ProgrammeIds.IsDevelopment(r.ProgrammeId)));

    private static HashSet<string> Played(IEnumerable<AsRunEntry> records) =>
        records.Where(r => r.Event == AsRunEvent.Ended && r.Outcome == AsRunOutcome.Played).SelectMany(r => r.RefIds).ToHashSet(StringComparer.Ordinal);

    private IReadOnlyList<AsRunEntry> ReadAll() => JsonLines.Read<AsRunEntry>(paths.AsRun, logger);
}
