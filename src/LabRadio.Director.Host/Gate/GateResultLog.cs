// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Gate;

/// <summary>The gate result log <c>gate/gate-results.jsonl</c>: one row per checked brief, appended one at a time under one lock.</summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class GateResultLog(StateRootPaths paths) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>Appends one row.</summary>
    /// <param name="result">The gate result with its programme, feed and time.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the row is flushed.</returns>
    public async Task AppendAsync(GateResult result, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await JsonLines.AppendAsync(paths.GateResults, result, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }
}
