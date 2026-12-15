// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// The only writer of <c>as-run/as-run.jsonl</c> (FR-032; research.md R22): one <c>ended</c> line per call, under one lock.
/// A programme has either one record per entry or one programme-level record, never both.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="reader">The as-run reader, for the one-or-the-other check.</param>
/// <param name="time">The clock of the <c>at</c> field.</param>
internal sealed class AsRunLog(StateRootPaths paths, AsRunReader reader, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>Writes the record of one entry; <c>scheduled_at</c> is the programme start.</summary>
    /// <param name="order">The running order of the entry.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="outcome">The outcome.</param>
    /// <param name="reason">The reason; null when played.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public async Task RecordEntryAsync(RunningOrder order, RunningOrderEntry entry, AsRunOutcome outcome, AsRunReason? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(entry);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.AppendAsync(order.ProgrammeId, entry.Index, entry.Kind, entry.RefIds, order.StartAt, outcome, reason, cancellationToken).ConfigureAwait(false);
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

            await this.AppendAsync(programmeId, null, EntryKind.Programme, [], scheduledAt, AsRunOutcome.Skipped, reason, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    private Task AppendAsync(string programmeId, int? entryIndex, EntryKind kind, IReadOnlyList<string> refIds, DateTimeOffset scheduledAt, AsRunOutcome outcome, AsRunReason? reason, CancellationToken cancellationToken) =>
        JsonLines.AppendAsync(
            paths.AsRun,
            new AsRunEntry(programmeId, entryIndex, AsRunEvent.Ended, kind, refIds, scheduledAt, time.GetUtcNow(), outcome, reason),
            cancellationToken);
}
