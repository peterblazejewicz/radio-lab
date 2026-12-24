// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The store of <c>running-orders/&lt;programme_id&gt;.json</c>: atomic write and read.</summary>
/// <param name="paths">The state-root layout.</param>
internal sealed class RunningOrderStore(StateRootPaths paths)
{
    /// <summary>Writes a running order atomically.</summary>
    /// <param name="order">The running order.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(RunningOrder order, CancellationToken cancellationToken)
    {
        return AtomicFile.WriteJsonAsync(paths.RunningOrder(order.ProgrammeId), order, cancellationToken);
    }

    /// <summary>Gets the ids of the programmes that have a running-order file, in ordinal order.</summary>
    /// <returns>The programme ids; empty when the folder does not exist.</returns>
    public IReadOnlyList<string> ProgrammeIds() =>
        Directory.Exists(paths.RunningOrders)
            ? [.. Directory.EnumerateFiles(paths.RunningOrders)
                .Select(file => (File: file, Id: Path.GetFileNameWithoutExtension(file)))
                .Where(f => string.Equals(paths.RunningOrder(f.Id), f.File, StringComparison.Ordinal))
                .Select(f => f.Id)
                .Order(StringComparer.Ordinal)]
            : [];

    /// <summary>Reads the running order of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The running order, or null when there is none.</returns>
    /// <exception cref="JsonException">The file cannot be read as a running order, or one of its units has no kind.</exception>
    public async Task<RunningOrder?> ReadAsync(string programmeId, CancellationToken cancellationToken)
    {
        RunningOrder? order = await AtomicFile.ReadJsonAsync<RunningOrder>(paths.RunningOrder(programmeId), cancellationToken).ConfigureAwait(false);
        if (order is not null && RunningOrderUnits.Of(order).Any(unit => RunningOrderUnits.KindOf(unit) is null))
        {
            throw new JsonException("A unit of the running order has no kind.");
        }

        return order;
    }
}
