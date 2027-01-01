// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// What the gate result log says, kept in memory: the last row of each programme and item whose time is in the window of the drop rates,
/// and of the whole log only which item is dropped in which programme. Each question first reads the rows that were added since the last
/// one, so the log is read whole once.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="time">The clock of the window.</param>
/// <param name="logger">The logger of skipped lines.</param>
internal sealed class GateResultIndex(StateRootPaths paths, TimeProvider time, ILogger<GateResultIndex> logger)
{
    /// <summary>The window of the drop rates in days, for which the last rows are kept.</summary>
    public const int WindowDays = 7;

    private static readonly TimeSpan s_window = TimeSpan.FromDays(WindowDays);

    private readonly Lock _lock = new();
    private readonly JsonLinesTail<GateResult> _tail = new(paths.GateResults, logger);
    private readonly Dictionary<(string ProgrammeId, string ItemId), GateResult> _recent = [];
    private readonly HashSet<(string ProgrammeId, string ItemId)> _dropped = [];

    /// <summary>Gets how often the log was read from its start.</summary>
    public int CompleteReads
    {
        get
        {
            lock (this._lock)
            {
                return this._tail.CompleteReads;
            }
        }
    }

    /// <summary>
    /// Gets the last row of each programme and item, when its time is from now minus the window to now, both included, and the lines of
    /// the whole log that do not parse.
    /// </summary>
    /// <returns>The rows and the skipped lines.</returns>
    public (IReadOnlyList<GateResult> Rows, int Skipped) Recent()
    {
        lock (this._lock)
        {
            DateTimeOffset now = this.ReadNew();
            return ([.. this._recent.Values.Where(r => r.At <= now)], this._tail.SkippedLines);
        }
    }

    /// <summary>Gets the items that the gate dropped: those whose last row in any programme, a development run included, is a drop.</summary>
    /// <returns>The item ids.</returns>
    public IReadOnlySet<string> DroppedItemIds()
    {
        lock (this._lock)
        {
            _ = this.ReadNew();
            return this._dropped.Select(d => d.ItemId).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Reads the rows that were added and lets go of those that left the window; the caller holds the lock.</summary>
    /// <returns>The time now, the end of the window.</returns>
    private DateTimeOffset ReadNew()
    {
        // The row time is an instant kept in the log, so the window starts on the wall clock.
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset start = now - s_window;
        this._tail.Read(
            () =>
            {
                this._recent.Clear();
                this._dropped.Clear();
            },
            row => this.Add(row, start));
        foreach (((string, string) key, GateResult row) in this._recent)
        {
            if (row.At < start)
            {
                this._recent.Remove(key);
            }
        }

        return now;
    }

    private void Add(GateResult row, DateTimeOffset start)
    {
        (string, string) key = (row.ProgrammeId, row.ItemId);
        if (row.Verdict == GateVerdict.Drop)
        {
            this._dropped.Add(key);
        }
        else
        {
            this._dropped.Remove(key);
        }

        // An old row is not kept, not even until the end of the read: the first read goes over the whole log.
        if (row.At >= start)
        {
            this._recent[key] = row;
        }
        else
        {
            this._recent.Remove(key);
        }
    }
}
