// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Station;

/// <summary>The state of a block. On the wire each is its snake_case name.</summary>
internal enum BlockState
{
    /// <summary>Nothing of the block is there yet.</summary>
    Planned,

    /// <summary>The preparation runs, or waits with a checkpoint.</summary>
    InPreparation,

    /// <summary>The running order is written.</summary>
    Ready,

    /// <summary>Playout has begun the block, at most a minute before its planned start, and has not gone on to the next one.</summary>
    OnAir,

    /// <summary>The time of the block has passed, or the next block has begun.</summary>
    Ended,

    /// <summary>As ended, and fill played in the block, which had no running order.</summary>
    Filled,
}

/// <summary>A block with what became of it.</summary>
/// <param name="Block">The block.</param>
/// <param name="State">Its state.</param>
/// <param name="Reason">The reason of its block-level record, which can stand beside each state; null without one.</param>
/// <param name="Filled">The time that the fill took which played in it, planned or chosen at run time.</param>
internal sealed record DayBlock(Block Block, BlockState State, AsRunReason? Reason, TimeSpan Filled)
{
    /// <summary>Gets a value indicating whether nothing more of the block can air.</summary>
    public bool IsOver => this.State is BlockState.Ended or BlockState.Filled;
}

/// <summary>What the station does in the local day of a moment.</summary>
/// <param name="Blocks">The blocks of the day; empty with an empty timetable.</param>
/// <param name="Run">The blocks of the development run that is on; empty when none is.</param>
/// <param name="OfNow">
/// The block on air, or the one whose time it is, also when it is late or was given up; of a development run the first block that is not
/// over. Null before the first block of the day and after the last one.
/// </param>
/// <param name="NextStart">The planned start of the next block; null in a pause and with an empty timetable.</param>
/// <param name="IsPaused">Whether the broadcast is paused.</param>
/// <param name="Silent">The time silent of the day so far, a silence that still lasts included.</param>
internal sealed record DayState(
    IReadOnlyList<DayBlock> Blocks,
    IReadOnlyList<DayBlock> Run,
    DayBlock? OfNow,
    DateTimeOffset? NextStart,
    bool IsPaused,
    TimeSpan Silent)
{
    /// <summary>Gets the block on air; null when none is.</summary>
    public DayBlock? OnAir => this.OfNow is { State: BlockState.OnAir } ? this.OfNow : null;
}

/// <summary>
/// Tells what is on air, what became of each block of the day and what comes next, from the timetable, the running orders, the as-run log and
/// what playout and the preparations do. Every page and route that shows the day asks here.
/// The display alone names a late block as the next one.
/// </summary>
/// <param name="player">The player of the blocks: the one that playout has.</param>
/// <param name="isPreparing">Whether the preparation of a block runs, by its id.</param>
/// <param name="orders">The running-order store.</param>
/// <param name="checkpoints">The checkpoints of the preparations.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="silences">The recorder of silences, for the one that still lasts.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">The pause and the development run.</param>
/// <param name="clock">The programme clock, for the local day.</param>
/// <param name="time">The clock.</param>
internal sealed class StationDay(
    BlockPlayer player,
    Func<string, bool> isPreparing,
    RunningOrderStore orders,
    CheckpointStore checkpoints,
    AsRunIndex index,
    SilenceRecorder silences,
    Timetable timetable,
    BroadcastControl control,
    ProgrammeClock clock,
    TimeProvider time)
{
    /// <summary>Reads the day of now.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The day.</returns>
    public async Task<DayState> ReadAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        IReadOnlyList<Block> planned = timetable.BlocksOf(clock.LocalDay(now));
        IReadOnlyList<DayBlock> blocks = await this.StatesOfAsync(planned, now, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DayBlock> run = await this.StatesOfAsync(control.RunBlocks, now, cancellationToken).ConfigureAwait(false);
        DayBlock? ofNow = run.FirstOrDefault(b => !b.IsOver)
            ?? blocks.FirstOrDefault(b => !b.IsOver && (b.State == BlockState.OnAir || b.Block.PlannedStart <= now));
        bool isPaused = control.IsPaused;
        DateTimeOffset? nextStart = isPaused ? null
            : timetable.BlocksFrom(now).FirstOrDefault(b => b.PlannedStart > now && b.Id != ofNow?.Block.Id)?.PlannedStart;
        return new DayState(blocks, run, ofNow, nextStart, isPaused, this.SilentTimeOf(planned));
    }

    /// <summary>
    /// Reads what a block airs: its running order with the entries of its fill order after it, in the order in which they began. One of the two
    /// that is missing or cannot be read is left out.
    /// </summary>
    /// <param name="blockId">The id of the block.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The running order; null when there is neither.</returns>
    public async Task<RunningOrder?> ReadOrderAsync(string blockId, CancellationToken cancellationToken)
    {
        RunningOrder? order = await ReadableAsync(orders.ReadAsync(blockId, cancellationToken)).ConfigureAwait(false);
        RunningOrder? fill = await ReadableAsync(orders.ReadFillAsync(blockId, cancellationToken)).ConfigureAwait(false);
        return order is null || fill is null ? order ?? fill : order with { Entries = [.. order.Entries, .. fill.Entries] };
    }

    /// <summary>Playout and the preparation tell of a file that cannot be read, so here it only counts as missing.</summary>
    private static async Task<RunningOrder?> ReadableAsync(Task<RunningOrder?> read)
    {
        try
        {
            return await read.ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The blocks of one day or of one run, each with its state; one that has begun ends the one before it.</summary>
    private async Task<IReadOnlyList<DayBlock>> StatesOfAsync(IReadOnlyList<Block> blocks, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string? playing = player.Current is { HasStarted: true } current ? current.Id : null;
        IReadOnlyList<string> written = orders.ProgrammeIds();
        List<DayBlock> states = [];
        bool nextHasBegun = false;
        foreach (Block block in blocks.Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<AsRunEntry> records = index.RecordsOf(block.Id);
            AsRunEntry? givenUp = records.LastOrDefault(r => r.IsProgrammeLevel);
            bool hasBegun = block.Id == playing || records.Any(r => r.EntryIndex is not null);
            bool hasOrder = written.Contains(block.Id);
            BlockState state = hasBegun && !nextHasBegun && (block.Id == playing || block.End > now) ? BlockState.OnAir
                : nextHasBegun || block.End <= now ? (!hasOrder && records.Any(r => r is { Fill: true, Outcome: AsRunOutcome.Played }) ? BlockState.Filled : BlockState.Ended)
                : hasOrder ? BlockState.Ready
                : isPreparing(block.Id) || (givenUp is null && (await checkpoints.RetrieveIndexAsync(block.Id).ConfigureAwait(false)).Any()) ? BlockState.InPreparation
                : BlockState.Planned;
            states.Add(new DayBlock(block, state, givenUp?.Reason, FilledTimeOf(records)));
            nextHasBegun = hasBegun;
        }

        states.Reverse();
        return states;
    }

    /// <summary>The time from the start to the end of each entry of fill that played; one whose start the log has lost counts as none.</summary>
    private static TimeSpan FilledTimeOf(IReadOnlyList<AsRunEntry> records)
    {
        TimeSpan filled = TimeSpan.Zero;
        DateTimeOffset? startedAt = null;
        foreach (AsRunEntry record in records.Where(r => r.Fill))
        {
            // Entries play one after another, so the start before an end is that of the same entry.
            if (record.Event == AsRunEvent.Started)
            {
                startedAt = record.At;
            }
            else if (record.Outcome == AsRunOutcome.Played && startedAt is { } start)
            {
                filled += record.At - start;
            }
        }

        return filled;
    }

    /// <summary>The time silent of a day: its records, and what the recorder knows of the silence that still lasts.</summary>
    private TimeSpan SilentTimeOf(IReadOnlyList<Block> blocks) =>
        blocks.Count == 0
            ? TimeSpan.Zero
            : silences.UnrecordedOf(blocks)
                + TimeSpan.FromSeconds(blocks.SelectMany(b => index.RecordsOf(b.Id)).Where(r => r.Event == AsRunEvent.Silence).Sum(r => r.Seconds!.Value));
}
