// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The store of <c>running-orders/&lt;programme_id&gt;.json</c> and of the fill order beside it, <c>&lt;programme_id&gt;.fill.json</c>, which
/// has what playout adds to a block while it airs: atomic write and read.
/// </summary>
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

    /// <summary>
    /// Adds units at the end of the fill order of a block; the first ones make it. Each unit gets the next unit number and its entries the
    /// next indexes, both from <see cref="RunningOrder.FillIndexBase"/> on. One caller at a time.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="units">The units, whatever numbers their entries have.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The fill order as it is in the file.</returns>
    /// <exception cref="JsonException">The present fill order cannot be read; it stays as it is.</exception>
    public async Task<RunningOrder> AddFillAsync(Block block, IReadOnlyList<IReadOnlyList<RunningOrderEntry>> units, CancellationToken cancellationToken)
    {
        List<RunningOrderEntry> entries = [.. (await this.ReadFillAsync(block.Id, cancellationToken).ConfigureAwait(false))?.Entries ?? []];
        foreach (IReadOnlyList<RunningOrderEntry> unit in units)
        {
            int index = RunningOrder.FillIndexBase + entries.Count;
            int number = entries.Count == 0 ? RunningOrder.FillIndexBase : entries[^1].Unit + 1;
            entries.AddRange(unit.Select((e, i) => e with { Index = index + i, Unit = number }));
        }

        RunningOrder order = new(block.Id, block.PlannedStart, block.End, entries);
        await AtomicFile.WriteJsonAsync(paths.FillOrder(block.Id), order, cancellationToken).ConfigureAwait(false);
        return order;
    }

    /// <summary>Gets the ids of the programmes that have a running-order file, in ordinal order; a fill order is none.</summary>
    /// <returns>The programme ids; empty when the folder does not exist.</returns>
    public IReadOnlyList<string> ProgrammeIds() => this.IdsOf(paths.RunningOrder);

    /// <summary>Gets the ids of the programmes that have a fill order, in ordinal order.</summary>
    /// <returns>The programme ids; empty when the folder does not exist.</returns>
    public IReadOnlyList<string> FillIds() => this.IdsOf(paths.FillOrder);

    /// <summary>Reads the running order of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The running order, or null when there is none.</returns>
    /// <exception cref="JsonException">The file cannot be read as a running order, or one of its units has no kind.</exception>
    public Task<RunningOrder?> ReadAsync(string programmeId, CancellationToken cancellationToken) =>
        ReadFileAsync(paths.RunningOrder(programmeId), cancellationToken);

    /// <summary>Reads the fill order of a programme.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The fill order, or null when there is none.</returns>
    /// <exception cref="JsonException">The file cannot be read as a running order, or one of its units has no kind.</exception>
    public Task<RunningOrder?> ReadFillAsync(string programmeId, CancellationToken cancellationToken) =>
        ReadFileAsync(paths.FillOrder(programmeId), cancellationToken);

    private static async Task<RunningOrder?> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        RunningOrder? order = await AtomicFile.ReadJsonAsync<RunningOrder>(path, cancellationToken).ConfigureAwait(false);
        if (order is not null && RunningOrderUnits.Of(order).Any(unit => RunningOrderUnits.KindOf(unit) is null))
        {
            throw new JsonException("A unit of the running order has no kind.");
        }

        return order;
    }

    /// <summary>The programmes that have a file of one kind; the name of a fill order also ends like that of a running order, but has no id before it.</summary>
    private string[] IdsOf(Func<string, string> pathOf)
    {
        if (!Directory.Exists(paths.RunningOrders))
        {
            return [];
        }

        string ending = Path.GetFileName(pathOf(string.Empty));
        return
        [
            .. Directory.EnumerateFiles(paths.RunningOrders)
                .Select(file => Path.GetFileName(file))
                .Where(name => name.EndsWith(ending, StringComparison.Ordinal))
                .Select(name => name[..^ending.Length])
                .Where(Programme.ProgrammeIds.IsProgrammeId)
                .Order(StringComparer.Ordinal),
        ];
    }
}
