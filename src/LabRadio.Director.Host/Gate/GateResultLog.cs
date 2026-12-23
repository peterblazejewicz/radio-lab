// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Gate;

/// <summary>The gate result log <c>gate/gate-results.jsonl</c>: one row per checked brief.</summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of skipped lines.</param>
internal sealed class GateResultLog(StateRootPaths paths, ILogger<GateResultLog> logger)
{
    /// <summary>Appends one row.</summary>
    /// <param name="result">The gate result with its programme, feed and time.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the row is flushed.</returns>
    public Task AppendAsync(GateResult result, CancellationToken cancellationToken) =>
        JsonLines.AppendAsync(paths.GateResults, result, cancellationToken);

    /// <summary>Reads the rows, one per (<c>programme_id</c>, <c>item_id</c>); the last row wins.</summary>
    /// <returns>The rows in the order of their last write.</returns>
    public IReadOnlyList<GateResult> ReadLatest() => this.ReadLatestCounted().Rows;

    /// <summary>Reads the rows as <see cref="ReadLatest"/> does, and also returns the number of lines that do not parse.</summary>
    /// <returns>The rows in the order of their last write, and the skipped lines.</returns>
    public (IReadOnlyList<GateResult> Rows, int Skipped) ReadLatestCounted()
    {
        (IReadOnlyList<GateResult> rows, int skipped) = JsonLines.ReadCounted<GateResult>(paths.GateResults, logger);
        return (
            [.. rows
                .Select((row, index) => (row, index))
                .GroupBy(x => (x.row.ProgrammeId, x.row.ItemId))
                .Select(g => g.Last())
                .OrderBy(x => x.index)
                .Select(x => x.row)],
            skipped);
    }
}
