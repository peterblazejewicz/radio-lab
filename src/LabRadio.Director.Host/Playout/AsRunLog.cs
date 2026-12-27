// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// The only writer of <c>as-run/as-run.jsonl</c>: one line per call, under one lock. A programme has either records of its entries or
/// one programme-level record, never both.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="reader">The as-run reader, for the one-or-the-other check.</param>
/// <param name="time">The clock of the <c>at</c> field.</param>
internal sealed class AsRunLog(StateRootPaths paths, AsRunReader reader, TimeProvider time) : IDisposable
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
            return await this.AppendAsync(order.ProgrammeId, entry.Index, AsRunEvent.Started, entry.Kind, entry.RefIds, order.StartAt, null, null, entry.FeedId, cancellationToken).ConfigureAwait(false);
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
            await this.AppendAsync(order.ProgrammeId, entry.Index, AsRunEvent.Ended, entry.Kind, entry.RefIds, order.StartAt, outcome, reason, entry.FeedId, cancellationToken).ConfigureAwait(false);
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
    /// <returns>False, and nothing is written, when the programme already has any record.</returns>
    public async Task<bool> RecordProgrammeSkipAsync(string programmeId, DateTimeOffset scheduledAt, AsRunReason reason, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (reader.RecordsOf(programmeId).Count > 0)
            {
                return false;
            }

            await this.AppendAsync(programmeId, null, AsRunEvent.Ended, EntryKind.Programme, [], scheduledAt, AsRunOutcome.Skipped, reason, null, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Appends one record with the present time and returns that time.</summary>
    private async Task<DateTimeOffset> AppendAsync(string programmeId, int? entryIndex, AsRunEvent asRunEvent, EntryKind kind, IReadOnlyList<string> refIds, DateTimeOffset scheduledAt, AsRunOutcome? outcome, AsRunReason? reason, string? feedId, CancellationToken cancellationToken)
    {
        DateTimeOffset at = time.GetUtcNow();
        await JsonLines.AppendAsync(
            paths.AsRun,
            new AsRunEntry(programmeId, entryIndex, asRunEvent, kind, refIds, scheduledAt, at, outcome, reason, feedId),
            cancellationToken).ConfigureAwait(false);
        return at;
    }
}
