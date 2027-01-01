// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// The only writer of <c>as-run/as-run.jsonl</c>: one line per call, under one lock. A programme has either records of the entries of its
/// running order or one programme-level record, never both; the records of its fill order and of the silences in its time stand beside either.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="index">The index of the log, for the one-or-the-other check.</param>
/// <param name="newsroom">The status of the newsroom, which takes the report of each record.</param>
/// <param name="time">The clock of the <c>at</c> field.</param>
internal sealed class AsRunLog(StateRootPaths paths, AsRunIndex index, NewsroomStatus newsroom, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>Writes the <c>started</c> record of an entry that is about to play; <c>scheduled_at</c> is the programme start.</summary>
    /// <param name="order">The running order of the entry.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The time in the record, once the line is on disk.</returns>
    public async Task<DateTimeOffset> RecordStartedAsync(RunningOrder order, RunningOrderEntry entry, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using PersonaWork work = newsroom.For(order.ProgrammeId).Begin(PersonaId.AsRunRecord);
            return await this.AppendAsync(work, order.ProgrammeId, entry, AsRunEvent.Started, order.StartAt, null, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Writes the <c>ended</c> record of one entry; <c>scheduled_at</c> is the programme start.</summary>
    /// <param name="order">The running order of the entry.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="outcome">The outcome.</param>
    /// <param name="reason">The reason; null when played or interrupted.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public async Task RecordEntryAsync(RunningOrder order, RunningOrderEntry entry, AsRunOutcome outcome, AsRunReason? reason, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using PersonaWork work = newsroom.For(order.ProgrammeId).Begin(PersonaId.AsRunRecord);
            await this.AppendAsync(work, order.ProgrammeId, entry, AsRunEvent.Ended, order.StartAt, outcome, reason, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Writes the programme-level <c>skipped</c> record that makes the programme terminal.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="scheduledAt">The programme start.</param>
    /// <param name="reason">The programme-level reason.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>False, and nothing is written, when the programme already has a programme-level record or one of an entry of its running order.</returns>
    public async Task<bool> RecordProgrammeSkipAsync(string programmeId, DateTimeOffset scheduledAt, AsRunReason reason, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using PersonaWork work = newsroom.For(programmeId).Begin(PersonaId.AsRunRecord);
            if (index.HasPlannedRecord(programmeId))
            {
                work.Undo();
                return false;
            }

            await this.AppendAsync(work, programmeId, entry: null, AsRunEvent.Ended, scheduledAt, AsRunOutcome.Skipped, reason, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Writes the record of a silence, which ends nothing.</summary>
    /// <param name="block">The block in whose time it starts.</param>
    /// <param name="start">Its start, which the record has as its time.</param>
    /// <param name="length">Its length.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public async Task RecordSilenceAsync(Block block, DateTimeOffset start, TimeSpan length, AsRunReason reason, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using PersonaWork work = newsroom.For(block.Id).Begin(PersonaId.AsRunRecord);
            await this.AppendAsync(
                work,
                new AsRunEntry(block.Id, null, AsRunEvent.Silence, EntryKind.Programme, [], block.PlannedStart, start, null, reason, Seconds: length.TotalSeconds),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Appends one record with the present time and returns that time; without an entry it is a programme-level one.</summary>
    private async Task<DateTimeOffset> AppendAsync(PersonaWork work, string programmeId, RunningOrderEntry? entry, AsRunEvent asRunEvent, DateTimeOffset scheduledAt, AsRunOutcome? outcome, AsRunReason? reason, CancellationToken cancellationToken)
    {
        DateTimeOffset at = time.GetUtcNow();
        await this.AppendAsync(
            work,
            new AsRunEntry(programmeId, entry?.Index, asRunEvent, entry?.Kind ?? EntryKind.Programme, entry?.RefIds ?? [], scheduledAt, at, outcome, reason, entry?.FeedId, entry?.Fill ?? false),
            cancellationToken).ConfigureAwait(false);
        return at;
    }

    /// <summary>Appends one record and ends its piece of work.</summary>
    private async Task AppendAsync(PersonaWork work, AsRunEntry record, CancellationToken cancellationToken)
    {
        await JsonLines.AppendAsync(paths.AsRun, record, cancellationToken).ConfigureAwait(false);
        work.Add(1);
        work.Done();
    }
}
