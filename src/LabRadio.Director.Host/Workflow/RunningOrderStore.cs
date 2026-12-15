// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The store of <c>running-orders/&lt;programme_id&gt;.json</c> (FR-025, research.md R20): atomic write and read.</summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class RunningOrderStore(StateRootPaths paths)
{
    /// <summary>Writes a running order atomically.</summary>
    /// <param name="order">The running order.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(RunningOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        return AtomicFile.WriteJsonAsync(paths.RunningOrder(order.ProgrammeId), order, cancellationToken);
    }

    /// <summary>Reads the running order of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The running order, or null when there is none.</returns>
    public Task<RunningOrder?> ReadAsync(string programmeId, CancellationToken cancellationToken) =>
        AtomicFile.ReadJsonAsync<RunningOrder>(paths.RunningOrder(programmeId), cancellationToken);
}
