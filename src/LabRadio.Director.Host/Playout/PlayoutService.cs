// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// Playout: goes from block to block in the order that the timetable gives, or airs the blocks of a development run alone while one is on. It
/// takes a block when its preparation has ended and its running order is there, at any time before the end that the timetable gives the block
/// now, and has it wait for its planned start. A pause makes the player give a block back; the resume takes it again. It closes the running
/// orders of blocks that have passed or have left the timetable, also in a pause. It writes nothing for a block without a running order: the
/// preparations do that. A change that <see cref="BroadcastControl"/> reports and the end of the block of now wake it. A look that fails, as
/// when the as-run log cannot be read, is logged, and playout looks again after a while.
/// </summary>
/// <param name="player">Airs one block.</param>
/// <param name="orders">The running orders.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air.</param>
/// <param name="mute">The mute control of the room-speaker output.</param>
/// <param name="isPreparing">Whether the preparation of a block runs, by its id.</param>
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
    Func<string, bool> isPreparing,
    IOptions<PlayoutSettings> playout,
    TimeProvider time,
    ILogger<PlayoutService> logger) : BackgroundService
{
    /// <summary>The blocks that playout has done with, in this process or, by the as-run log, before it.</summary>
    private readonly HashSet<string> _over = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the saved pause and development run, then applies the saved mute state, which can be that of the run, to the sink and reads which
    /// blocks have ended, before the background air starts.
    /// </summary>
    /// <param name="cancellationToken">The host's start token.</param>
    /// <returns>A task that completes when the background air has started.</returns>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await control.StartAsync(cancellationToken).ConfigureAwait(false);
        await mute.StartUpAsync(cancellationToken).ConfigureAwait(false);
        this._over.UnionWith(orders.ProgrammeIds().Where(id => ProgrammeIds.IsBlock(id) && index.HasEnded(id, order: null)));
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
                    await mute.EndWhenOverAsync(stoppingToken).ConfigureAwait(false);
                    await this.ClosePassedAsync(now, stoppingToken).ConfigureAwait(false);
                    if (!await this.PlayNextAsync(now, stoppingToken).ConfigureAwait(false))
                    {
                        await this.WaitAsync(changed, now, stoppingToken).ConfigureAwait(false);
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

    /// <summary>Gives the running orders of blocks that have passed, or that the timetable no longer has, their last records.</summary>
    private async Task ClosePassedAsync(DateTimeOffset now, CancellationToken stoppingToken)
    {
        foreach (string id in orders.ProgrammeIds().Where(id => ProgrammeIds.IsBlock(id) && !this._over.Contains(id)))
        {
            DateTimeOffset end = timetable.BlocksOf(ProgrammeIds.DateOf(id)!.Value).FirstOrDefault(b => b.Id == id)?.End ?? DateTimeOffset.MinValue;
            if (end <= now && await player.PlayAsync(id, end, stoppingToken).ConfigureAwait(false))
            {
                this._over.Add(id);
            }
        }
    }

    /// <summary>
    /// Airs the first block that may air and is not over, when its running order is ready. A block that its preparation has skipped is over
    /// too, so the next one can wait for its start. One that the player gives back in a pause is not over.
    /// </summary>
    /// <returns>False when it is not ready, or nothing may air: there is nothing to do before the next change.</returns>
    private async Task<bool> PlayNextAsync(DateTimeOffset now, CancellationToken stoppingToken)
    {
        if (control.MayAir(now).FirstOrDefault(b => !this._over.Contains(b.Id) && !index.HasEnded(b.Id, order: null)) is not { } next
            || !orders.ProgrammeIds().Contains(next.Id)
            || isPreparing(next.Id))
        {
            return false;
        }

        if (await player.PlayAsync(next.Id, next.End, stoppingToken).ConfigureAwait(false))
        {
            this._over.Add(next.Id);
            control.EndRunBlock(next.Id);
        }

        return true;
    }

    /// <summary>Waits for a change, at most until the end of the block of now, where a block passes and a broadcast day can end.</summary>
    private Task WaitAsync(Task changed, DateTimeOffset now, CancellationToken stoppingToken) =>
        timetable.BlocksFrom(now) is [Block ofNow, ..]
            ? control.WaitAsync(changed, ofNow.End, stoppingToken)
            : changed.WaitAsync(stoppingToken);
}
