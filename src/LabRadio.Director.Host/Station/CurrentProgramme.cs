// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Station;

/// <summary>Whether the on-air day has a current programme, or which state it is in without one.</summary>
internal enum ProgrammeDayState
{
    /// <summary>A programme is current.</summary>
    Current,

    /// <summary>No running order and no as-run record exist.</summary>
    BeforeFirstProgramme,

    /// <summary>The day's scheduled programme has a programme-level record.</summary>
    SkippedDay,

    /// <summary>The preparation of the day's scheduled programme runs.</summary>
    InPreparation,

    /// <summary>The preparation of the day's scheduled programme has not started.</summary>
    NextProgramme,
}

/// <summary>The phase of a programme in the station status. On the wire each is its snake_case name.</summary>
internal enum StatusPhase
{
    /// <summary>No running order and no programme-level record; the preparation has not started.</summary>
    NotPrepared,

    /// <summary>The preparation runs.</summary>
    Preparing,

    /// <summary>
    /// The running order is written and has an entry without a record: playout holds it before or during its start, or no one holds it
    /// and it has no programme-level record, also past its hard out.
    /// </summary>
    WaitingToAir,

    /// <summary>Playout airs the programme.</summary>
    Airing,

    /// <summary>Every entry has a record.</summary>
    Ended,

    /// <summary>The programme has a programme-level record.</summary>
    Skipped,
}

/// <summary>
/// The current programme, or the day's scheduled programme in a state without one: its id, running order (null in a state), phase,
/// skip reason, start and hard out, and segment summary. Before the first programme only <see cref="State"/> is set.
/// </summary>
/// <param name="State">The day state.</param>
/// <param name="ProgrammeId">The programme; null before the first programme.</param>
/// <param name="Order">The running order of a current programme; null in a state.</param>
/// <param name="Phase">The phase; null before the first programme.</param>
/// <param name="SkipReason">The reason of the programme-level record of a skipped programme; else null.</param>
/// <param name="StartAt">The start: the running order's, or the slot in a state; null before the first programme.</param>
/// <param name="HardOutAt">The hard out: the running order's, or the slot's in a state; null before the first programme.</param>
/// <param name="Segments">The segment summary; null when the programme has none.</param>
internal sealed record CurrentProgramme(
    ProgrammeDayState State,
    string? ProgrammeId,
    RunningOrder? Order,
    StatusPhase? Phase,
    AsRunReason? SkipReason,
    DateTimeOffset? StartAt,
    DateTimeOffset? HardOutAt,
    SegmentSummary? Segments);

/// <summary>
/// Finds the current programme of the on-air day, the UTC date of now: the programme that holds the gate with a running order, also
/// past 00:00 UTC; else, among the running orders of the day's scheduled and development ids with no programme-level record, the one
/// that starts last; else a day state with the day's slot.
/// </summary>
/// <param name="gate">The programme gate.</param>
/// <param name="orders">The running-order store.</param>
/// <param name="reader">The as-run reader.</param>
/// <param name="segments">The segment summary store.</param>
/// <param name="clock">The programme clock, for the slot of the day.</param>
/// <param name="time">The clock.</param>
internal sealed class CurrentProgrammeResolver(
    ProgrammeGate gate,
    RunningOrderStore orders,
    AsRunReader reader,
    SegmentSummaryStore segments,
    ProgrammeClock clock,
    TimeProvider time)
{
    /// <summary>The days around the local day of now among which the slot of the on-air day is found.</summary>
    private static readonly int[] s_slotDays = [-1, 0, 1];

    /// <summary>Resolves the current programme.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The current programme or the day state.</returns>
    public async Task<CurrentProgramme> ResolveAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        string day = ProgrammeIds.Scheduled(now);
        IReadOnlyList<AsRunEntry> records = reader.Records();
        Dictionary<string, AsRunReason?> skipped = records
            .Where(r => r.EntryIndex is null)
            .GroupBy(r => r.ProgrammeId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Reason, StringComparer.Ordinal);
        ProgrammeGateHolder? holder = gate.Current;
        if (holder is not null && await orders.ReadAsync(holder.ProgrammeId, cancellationToken).ConfigureAwait(false) is { } held)
        {
            return await this.CurrentAsync(held, holder, records, skipped, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<string> written = orders.ProgrammeIds();
        RunningOrder? newest = null;
        foreach (string id in written.Where(id => (id == day || ProgrammeIds.SequenceOf(id, day) is not null) && !skipped.ContainsKey(id)))
        {
            RunningOrder? order = await orders.ReadAsync(id, cancellationToken).ConfigureAwait(false);
            if (order is not null && (newest is null || order.StartAt > newest.StartAt))
            {
                newest = order;
            }
        }

        if (newest is not null)
        {
            return await this.CurrentAsync(newest, holder, records, skipped, cancellationToken).ConfigureAwait(false);
        }

        if (written.Count == 0 && records.Count == 0)
        {
            return new CurrentProgramme(ProgrammeDayState.BeforeFirstProgramme, null, null, null, null, null, null, null);
        }

        ProgrammeDay slot = this.SlotOf(day, now);
        SegmentSummary? summary = await segments.ReadAsync(day, cancellationToken).ConfigureAwait(false);
        (ProgrammeDayState state, StatusPhase phase) = skipped.ContainsKey(day) ? (ProgrammeDayState.SkippedDay, StatusPhase.Skipped)
            : holder is { Phase: ProgrammePhase.Preparing } && holder.ProgrammeId == day ? (ProgrammeDayState.InPreparation, StatusPhase.Preparing)
            : (ProgrammeDayState.NextProgramme, StatusPhase.NotPrepared);
        return new CurrentProgramme(state, day, null, phase, skipped.GetValueOrDefault(day), slot.StartAt, slot.HardOutAt, summary);
    }

    /// <summary>The phases of the gate holder in the status.</summary>
    private static StatusPhase PhaseOf(ProgrammePhase phase) => phase switch
    {
        ProgrammePhase.Preparing => StatusPhase.Preparing,
        ProgrammePhase.WaitingToAir => StatusPhase.WaitingToAir,
        _ => StatusPhase.Airing,
    };

    /// <summary>
    /// A current programme: skipped with a programme-level record; else the phase of the gate while it holds the programme; else ended
    /// when every entry has a record, waiting to air when not.
    /// </summary>
    private async Task<CurrentProgramme> CurrentAsync(
        RunningOrder order,
        ProgrammeGateHolder? holder,
        IReadOnlyList<AsRunEntry> records,
        Dictionary<string, AsRunReason?> skipped,
        CancellationToken cancellationToken)
    {
        string id = order.ProgrammeId;
        HashSet<int> recorded = [.. records.Where(r => r.ProgrammeId == id && r.EntryIndex is not null).Select(r => r.EntryIndex!.Value)];
        StatusPhase phase = skipped.ContainsKey(id) ? StatusPhase.Skipped
            : holder?.ProgrammeId == id ? PhaseOf(holder.Phase)
            : order.Entries.All(e => recorded.Contains(e.Index)) ? StatusPhase.Ended
            : StatusPhase.WaitingToAir;
        SegmentSummary? summary = await segments.ReadAsync(id, cancellationToken).ConfigureAwait(false);
        return new CurrentProgramme(ProgrammeDayState.Current, id, order, phase, skipped.GetValueOrDefault(id), order.StartAt, order.HardOutAt, summary);
    }

    /// <summary>The slot of an on-air day: the local day around now whose scheduled programme has the day's id.</summary>
    private ProgrammeDay SlotOf(string day, DateTimeOffset now)
    {
        DateOnly local = clock.LocalDay(now);
        return s_slotDays.Select(d => clock.Day(local.AddDays(d))).FirstOrDefault(d => d.ProgrammeId == day) ?? clock.Day(local);
    }
}
