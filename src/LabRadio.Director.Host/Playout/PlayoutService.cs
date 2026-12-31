// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// Playout: goes from block to block in the order that the timetable gives, or airs the blocks of a development run alone while one is on. A
/// block whose preparation has ended and whose running order is there can start; after another block of the day or of the run up to a minute
/// early, when that one has nothing more to play. Any other block of the timetable goes to the player at its planned start too, which fills
/// it. A pause or a failure makes the player give a block back; the resume or the next look takes it again. It gives the blocks that have
/// passed or have left the timetable their last records, also in a pause. Why a block has no running order it does not record: the
/// preparations do that. A change that <see cref="BroadcastControl"/> reports, the planned start of the next block and the end of the block
/// of now wake it. A look that fails, as when the as-run log cannot be read, is logged, and playout looks again after a while.
/// </summary>
/// <param name="player">Airs one block.</param>
/// <param name="orders">The running orders.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air.</param>
/// <param name="mute">The mute control of the room-speaker output.</param>
/// <param name="silences">The recorder of silences.</param>
/// <param name="playout">The playout settings; the interval between two probes is also the longest wait after a look that failed.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class PlayoutService(
    BlockPlayer player,
    RunningOrderStore orders,
    AsRunIndex index,
    Timetable timetable,
    BroadcastControl control,
    MuteControl mute,
    SilenceRecorder silences,
    IOptions<PlayoutSettings> playout,
    TimeProvider time,
    ILogger<PlayoutService> logger) : BackgroundService
{
    /// <summary>The blocks that playout has done with, in this process or, by the as-run log, before it.</summary>
    private readonly HashSet<string> _over = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the saved pause and development run, then applies the saved mute state, which can be that of the run, to the sink and reads which
    /// of the blocks that have passed need no more records, before the background air starts.
    /// </summary>
    /// <param name="cancellationToken">The host's start token.</param>
    /// <returns>A task that completes when the background air has started.</returns>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await control.StartAsync(cancellationToken).ConfigureAwait(false);
        await mute.StartUpAsync(cancellationToken).ConfigureAwait(false);
        HashSet<string> open = [.. orders.FillIds(), .. timetable.BlocksFrom(time.GetUtcNow()).Select(b => b.Id)];
        this._over.UnionWith(orders.ProgrammeIds().Where(id => ProgrammeIds.IsBlock(id) && index.HasEnded(id, order: null) && !open.Contains(id)));
        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                // Both taken before the look: a change, or the end of a block, during the look ends the wait after it.
                Task changed = control.Changed;
                DateTimeOffset now = time.GetUtcNow();
                try
                {
                    await silences.RecordPassedAsync().ConfigureAwait(false);
                    await mute.EndWhenOverAsync(stoppingToken).ConfigureAwait(false);
                    await this.ClosePassedAsync(now, stoppingToken).ConfigureAwait(false);
                    Block? next = this.NextOf(control.MayAir(now));
                    if (next is not null && this.CanStart(next, now))
                    {
                        await this.PlayAsync(next, now, stoppingToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await this.WaitAsync(changed, next, now, stoppingToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // An exception that leaves this method would stop the host.
                    logger.LogError("Look of playout failed ({Failure}).", ex.GetType().Name);
                    await changed.WaitAsync(playout.Value.ProbeInterval, time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    stoppingToken.ThrowIfCancellationRequested();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops: content on air is already recorded shutdown, and a phrase on air plays again at the next start.
        }
    }

    /// <summary>
    /// Gives the blocks that have passed, or that the timetable no longer has, their last records. One without a running order is looked at
    /// again until its preparation has recorded why.
    /// </summary>
    private async Task ClosePassedAsync(DateTimeOffset now, CancellationToken stoppingToken)
    {
        foreach (string id in orders.ProgrammeIds().Union(orders.FillIds()).Where(id => ProgrammeIds.IsBlock(id) && !this._over.Contains(id)))
        {
            DateTimeOffset end = timetable.BlocksOf(ProgrammeIds.DateOf(id)!.Value).FirstOrDefault(b => b.Id == id)?.End ?? DateTimeOffset.MinValue;
            if (end <= now && await player.CloseAsync(id, end, stoppingToken).ConfigureAwait(false))
            {
                this._over.Add(id);
            }
        }
    }

    /// <summary>
    /// The block that goes on or comes next: the last one that has begun, because a block can begin before the end of the one before it, else
    /// the first one; null when nothing may air.
    /// </summary>
    private Block? NextOf(IReadOnlyList<Block> blocks)
    {
        Block[] open = [.. blocks.Where(b => !this._over.Contains(b.Id))];
        return open.LastOrDefault(b => index.RecordsOf(b.Id).Any(r => r.EntryIndex is not null)) ?? open.FirstOrDefault();
    }

    /// <summary>
    /// Whether the player can take a block. A block of a development run starts only with its running order: without one it ends with its
    /// preparation.
    /// </summary>
    private bool CanStart(Block block, DateTimeOffset now) =>
        player.IsReady(block.Id) || (!ProgrammeIds.IsDevelopment(block.Id) && block.PlannedStart <= now);

    /// <summary>Has the player air a block. One that it gives back is not over.</summary>
    private async Task PlayAsync(Block block, DateTimeOffset now, CancellationToken stoppingToken)
    {
        // Only a block that follows another one may come early: the first one of a day opens the on-air hours. The one before it in a run has
        // ended, so it is no longer among those that may air.
        bool follows = control.MayAir(now).Concat(control.RunBlocks).Any(b => b.End == block.PlannedStart);
        if (await player.PlayAsync(block, follows ? block.PlannedStart - BlockPlayer.LastPart : block.PlannedStart, stoppingToken).ConfigureAwait(false))
        {
            this._over.Add(block.Id);
            control.EndRunBlock(block.Id);
        }
    }

    /// <summary>
    /// Waits for a change, at most until the planned start of the next block, or the end of the block of now, where a block passes and a
    /// broadcast day can end.
    /// </summary>
    private Task WaitAsync(Task changed, Block? next, DateTimeOffset now, CancellationToken stoppingToken)
    {
        DateTimeOffset[] times = [.. timetable.BlocksFrom(now).Take(1).Select(b => b.End), .. next is not null && next.PlannedStart > now ? [next.PlannedStart] : Array.Empty<DateTimeOffset>()];
        return times.Length > 0 ? control.WaitAsync(changed, times.Min(), stoppingToken) : changed.WaitAsync(stoppingToken);
    }
}
