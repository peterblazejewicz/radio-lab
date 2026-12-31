// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Station;

/// <summary>Whether there is a current programme, or which state the block of now is in without one.</summary>
internal enum ProgrammeDayState
{
    /// <summary>A programme is current.</summary>
    Current,

    /// <summary>There is nothing to name: no running order and no as-run record but those of silences exist, or nothing is scheduled.</summary>
    BeforeFirstProgramme,

    /// <summary>The block of now has a programme-level record.</summary>
    SkippedDay,

    /// <summary>The preparation of the block of now runs.</summary>
    InPreparation,

    /// <summary>The preparation of the block of now has not started.</summary>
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
    /// The running order is written and has an entry without an <c>ended</c> record: playout holds it before or during its start, or no
    /// one holds it and it has no programme-level record, also past its hard out.
    /// </summary>
    WaitingToAir,

    /// <summary>Playout airs the programme.</summary>
    Airing,

    /// <summary>Every entry has an <c>ended</c> record.</summary>
    Ended,

    /// <summary>The programme has a programme-level record.</summary>
    Skipped,
}

/// <summary>
/// The current programme, a block or a development run, or the block of now in a state without one: its id, running order (null in a state),
/// phase, skip reason, start and hard out, and segment summary. Before the first programme only <see cref="State"/> is set.
/// </summary>
/// <param name="State">The day state.</param>
/// <param name="ProgrammeId">The programme; null before the first programme.</param>
/// <param name="Order">The running order of a current programme; null in a state.</param>
/// <param name="Phase">The phase; null before the first programme.</param>
/// <param name="SkipReason">The reason of the programme-level record of a skipped programme; else null.</param>
/// <param name="StartAt">The start: the running order's, or the planned start in a state; null before the first programme.</param>
/// <param name="HardOutAt">The hard out: the running order's, or the end of the block in a state; null before the first programme.</param>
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
/// Finds the current programme: the block, or the development run, that playout has, on air or waiting for its start; else, among the running
/// orders of the local day with no programme-level record, the one that starts last; else the state of the block of now, which is the first
/// one that has not passed.
/// </summary>
/// <param name="player">The player of the blocks: the one that playout has.</param>
/// <param name="isPreparing">Whether the preparation of a block runs, by its id.</param>
/// <param name="orders">The running-order store.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="segments">The segment summary store.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="clock">The programme clock, for the local day.</param>
/// <param name="time">The clock.</param>
internal sealed class CurrentProgrammeResolver(
    BlockPlayer player,
    Func<string, bool> isPreparing,
    RunningOrderStore orders,
    AsRunIndex index,
    SegmentSummaryStore segments,
    Timetable timetable,
    ProgrammeClock clock,
    TimeProvider time)
{
    /// <summary>Resolves the current programme.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The current programme or the state of the block of now.</returns>
    public async Task<CurrentProgramme> ResolveAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        IReadOnlyDictionary<string, AsRunReason?> skipped = index.TerminalProgrammes();
        PlayingBlock? playing = player.Current;
        if (playing is not null && await orders.ReadAsync(playing.Id, cancellationToken).ConfigureAwait(false) is { } held)
        {
            return await this.CurrentAsync(held, playing, cancellationToken).ConfigureAwait(false);
        }

        DateOnly today = clock.LocalDay(now);
        IReadOnlyList<string> written = orders.ProgrammeIds();
        RunningOrder? newest = null;
        foreach (string id in written.Where(id => ProgrammeIds.DateOf(id) == today && !skipped.ContainsKey(id)))
        {
            RunningOrder? order = await orders.ReadAsync(id, cancellationToken).ConfigureAwait(false);
            if (order is not null && (newest is null || order.StartAt > newest.StartAt))
            {
                newest = order;
            }
        }

        if (newest is not null)
        {
            return await this.CurrentAsync(newest, playing, cancellationToken).ConfigureAwait(false);
        }

        if ((written.Count == 0 && !index.ProgrammeIds().Any(index.HasRecord)) || timetable.BlocksFrom(now) is not [Block ofNow, ..])
        {
            return new CurrentProgramme(ProgrammeDayState.BeforeFirstProgramme, null, null, null, null, null, null, null);
        }

        SegmentSummary? summary = await segments.ReadAsync(ofNow.Id, cancellationToken).ConfigureAwait(false);
        (ProgrammeDayState state, StatusPhase phase) = skipped.ContainsKey(ofNow.Id) ? (ProgrammeDayState.SkippedDay, StatusPhase.Skipped)
            : isPreparing(ofNow.Id) ? (ProgrammeDayState.InPreparation, StatusPhase.Preparing)
            : (ProgrammeDayState.NextProgramme, StatusPhase.NotPrepared);
        return new CurrentProgramme(state, ofNow.Id, null, phase, skipped.GetValueOrDefault(ofNow.Id), ofNow.PlannedStart, ofNow.End, summary);
    }

    /// <summary>
    /// A current programme: skipped with a programme-level record; else what playout does with it while it has it; else ended when every
    /// entry has an <c>ended</c> record, waiting to air when not.
    /// </summary>
    private async Task<CurrentProgramme> CurrentAsync(RunningOrder order, PlayingBlock? playing, CancellationToken cancellationToken)
    {
        string id = order.ProgrammeId;

        // The end is asked first, so a programme-level record written in between still gives its reason.
        bool hasEnded = index.HasEnded(id, order);
        IReadOnlyDictionary<string, AsRunReason?> skipped = index.TerminalProgrammes();
        StatusPhase phase = skipped.ContainsKey(id) ? StatusPhase.Skipped
            : playing?.Id == id ? (playing.HasStarted ? StatusPhase.Airing : StatusPhase.WaitingToAir)
            : hasEnded ? StatusPhase.Ended
            : StatusPhase.WaitingToAir;
        SegmentSummary? summary = await segments.ReadAsync(id, cancellationToken).ConfigureAwait(false);
        return new CurrentProgramme(ProgrammeDayState.Current, id, order, phase, skipped.GetValueOrDefault(id), order.StartAt, order.HardOutAt, summary);
    }
}
