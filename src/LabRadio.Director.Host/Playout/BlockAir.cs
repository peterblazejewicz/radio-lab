// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// A block on air. Each look decides from the records, the running order and the stores as they are then, and plays one unit at most. So a
/// block goes on in the same way after a pause, after a restart and when its running order comes late.
/// </summary>
/// <param name="player">Holds what outlasts the block: whether a probe is due, when the last entry ended, and what the other surfaces read.</param>
/// <param name="block">The block.</param>
/// <param name="isRun">Whether it is a block of a development run, which no pause holds.</param>
/// <param name="orders">The running order and the fill order of the block.</param>
/// <param name="work">The piece of work of playout for the block.</param>
/// <param name="reports">The reports of the work for the block.</param>
/// <param name="audio">The audio player.</param>
/// <param name="store">The running-order store.</param>
/// <param name="asRun">The as-run log service.</param>
/// <param name="paths">The state-root paths.</param>
/// <param name="director">The director settings: lead-in and play margin.</param>
/// <param name="playout">The playout settings: probe interval and idle-gap limit.</param>
/// <param name="time">The clock.</param>
/// <param name="control">What may go on air: it counts each entry and each probe of the broadcast.</param>
/// <param name="filler">The filler of the gaps.</param>
/// <param name="silences">The recorder of silences, which learns what sounds and why nothing plays.</param>
/// <param name="logger">The logger of playout.</param>
internal sealed class BlockAir(
    BlockPlayer player,
    Block block,
    bool isRun,
    BlockOrders orders,
    PersonaWork work,
    NewsroomReports reports,
    IAudioPlayer audio,
    RunningOrderStore store,
    AsRunLog asRun,
    StateRootPaths paths,
    DirectorSettings director,
    PlayoutSettings playout,
    TimeProvider time,
    BroadcastControl control,
    GapFiller filler,
    SilenceRecorder silences,
    ILogger logger)
{
    /// <summary>The volume of the readiness probe, which plays silence.</summary>
    private const double ProbeVolume = 1.0;

    // The last probe or entry failed.
    private bool _sinkLost;

    // The last try of the ident failed: a recording of a human, or a wait, comes before the next one.
    private bool _identFailed;

    // The last look found no recording of the ident, or found something that only waits for the ident.
    private bool _identMissing;
    private bool _waitsForIdent;

    // The filler failed in the last look.
    private bool _fillFailed;

    // The time by which content ends: that of the sign-off is kept free.
    private DateTimeOffset _contentEnd;

    private DateTimeOffset Now => time.GetUtcNow();

    private DateTimeOffset LastPartAt => block.End - BlockPlayer.LastPart;

    /// <summary>Plays the block to its end.</summary>
    /// <param name="stoppingToken">The host's stopping token.</param>
    /// <returns>False when the caller has to look again, as <see cref="BlockPlayer.PlayAsync"/> says.</returns>
    public async Task<bool> RunAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            // Taken before the look, so that a change during the look ends the wait after it.
            Task changed = control.Changed;
            if (!isRun && control.IsHeld)
            {
                return false;
            }

            await orders.ReadAsync(stoppingToken).ConfigureAwait(false);
            if (this.Now >= block.End || (orders.HasSignedOff && orders.IsKnown))
            {
                return await this.CloseAsync().ConfigureAwait(false);
            }

            bool again = false;
            if (!orders.HasSignedOff)
            {
                if (this._sinkLost)
                {
                    await this.ProbeAsync(stoppingToken).ConfigureAwait(false);
                    continue;
                }

                this._fillFailed = false;
                if (await this.PlayNextAsync(stoppingToken).ConfigureAwait(false))
                {
                    continue;
                }

                this._identFailed = false;
                again = this._waitsForIdent || this._fillFailed;
                if (this.Now >= this.LastPartAt && orders.IsKnown && !(again && block.Last))
                {
                    return await this.CloseAsync().ConfigureAwait(false);
                }
            }

            // Nothing to play. No signal tells of a recording that a store gets, so only what waits for one looks again by itself.
            player.Current = null;
            player.Cue = null;
            silences.NothingPlays(AsRunReason.NothingFits);
            await this.WaitAsync(changed, this.Now < this.LastPartAt ? this.LastPartAt : block.End, again, stoppingToken).ConfigureAwait(false);
            if (changed.IsCompleted)
            {
                return false;
            }
        }
    }

    /// <summary>Waits for a change, at most until an instant, and when a new try is due before it, at most for the interval of the probe.</summary>
    private async Task WaitAsync(Task changed, DateTimeOffset until, bool again, CancellationToken stoppingToken)
    {
        if (!again || until - this.Now <= playout.ProbeInterval)
        {
            await control.WaitAsync(changed, until, stoppingToken).ConfigureAwait(false);
            return;
        }

        await player.WaitForNextTryAsync(changed, stoppingToken).ConfigureAwait(false);
    }

    private async Task<bool> CloseAsync()
    {
        AsRunReason reason = this._sinkLost ? AsRunReason.SinkUnavailable
            : !isRun && control.WasPausedAt(block.End) ? AsRunReason.Paused
            : AsRunReason.HardOut;
        if (reason == AsRunReason.SinkUnavailable)
        {
            work.Fault();
        }

        // The ident is why the units did not air, so each entry says so, also when none has a record.
        if (this._identMissing && !orders.HasPlayedIdent && orders.Planned is { } planned)
        {
            await orders.SkipUnrecordedAsync(planned, reason).ConfigureAwait(false);
        }

        await orders.CloseAsync(reason).ConfigureAwait(false);
        return orders.IsKnown;
    }

    /// <summary>
    /// Plays the first of these that there is, or leaves out what can no longer play: a unit of the running order, after its ident; an open
    /// unit of the fill order; a new piece of fill; in the last part of the last block the sign-off. The ident plays only when one of them
    /// follows it. While no ident has played, a recording of a human comes instead, and the ident is tried again after each one.
    /// </summary>
    /// <returns>False when there is nothing to do.</returns>
    private async Task<bool> PlayNextAsync(CancellationToken stoppingToken)
    {
        AirUnit[] planned = this.OpenUnits(orders.Planned);
        AirUnit[] fill = this.OpenUnits(orders.Fill);
        AirUnit[] content = [.. planned.Where(u => u.IsContent)];
        bool isPlanned = content.Length > 0;
        AirUnit[] fillContent = [.. fill.Where(u => u.IsContent)];
        content = isPlanned ? content : fillContent;
        foreach (AirUnit unit in content)
        {
            if (this.SkipReason(unit) is { } reason)
            {
                await this.SkipAsync(unit, reason).ConfigureAwait(false);
                return true;
            }
        }

        AirUnit? signOff = !block.Last ? null
            : planned.Concat(fill).FirstOrDefault(u => u.Kind == UnitKind.SignOff) ?? await this.NewAsync(EntryKind.SignOff, stoppingToken).ConfigureAwait(false);
        this._contentEnd = block.End - (signOff is null ? TimeSpan.Zero : this.LengthOf(signOff.Open, leadInDue: false));

        // A late block has its own ident again after the fill that bridged it.
        AirUnit? plannedIdent = planned.FirstOrDefault(u => u.Kind == UnitKind.Ident);
        AirUnit? ident = isPlanned ? plannedIdent : null;
        this._identMissing = false;
        this._waitsForIdent = false;
        if (!orders.HasPlayedIdent)
        {
            ident ??= fill.FirstOrDefault(u => u.Kind == UnitKind.Ident) ?? plannedIdent ?? await this.NewAsync(EntryKind.Ident, stoppingToken).ConfigureAwait(false);
            this._identMissing = ident is null;
            if (ident is null || this._identFailed)
            {
                this._waitsForIdent = isPlanned || (signOff is not null && this.Now >= this.LastPartAt);
                return await this.PlayWithoutIdentAsync(isPlanned ? [.. content, .. fillContent] : content, stoppingToken).ConfigureAwait(false);
            }
        }

        if (content.Length > 0)
        {
            return await this.PlayContentAsync(ident, content, isPlanned, signOff, stoppingToken).ConfigureAwait(false);
        }

        if (await this.AddFillAsync(this.GapAfter(ident, hasIdentPlayed: true), ident is { Order: null } ? ident.Open[0] : null, stoppingToken).ConfigureAwait(false))
        {
            return true;
        }

        if (signOff is null || this.Now < this.LastPartAt)
        {
            return false;
        }

        if (this.Fits([.. ident?.Open ?? [], .. signOff.Open], block.End))
        {
            return await this.PlayUnitAsync(ident ?? signOff, stoppingToken).ConfigureAwait(false);
        }

        if (signOff.Order is null)
        {
            return false;
        }

        await this.SkipAsync(signOff, AsRunReason.HardOut).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Plays the first unit, or the ident when one is due and a unit that follows it fits. A unit that no longer fits is left out; when no
    /// entry of the running order has a record and none of it can play, the block gets one record instead.
    /// </summary>
    private async Task<bool> PlayContentAsync(AirUnit? ident, AirUnit[] content, bool isPlanned, AirUnit? signOff, CancellationToken stoppingToken)
    {
        if (ident is null)
        {
            if (this.Fits(content[0].Open, this._contentEnd))
            {
                return await this.PlayUnitAsync(content[0], stoppingToken).ConfigureAwait(false);
            }

            await this.SkipAsync(content[0], AsRunReason.HardOut).ConfigureAwait(false);
            return true;
        }

        // The later news units follow the first one.
        AirUnit? firstNews = content.FirstOrDefault(u => u.Kind == UnitKind.News);
        if (content.Any(u => (u.Kind != UnitKind.News || u == firstNews) && this.Fits([.. ident.Open, .. u.Open], this._contentEnd)))
        {
            return await this.PlayUnitAsync(ident, stoppingToken).ConfigureAwait(false);
        }

        if (isPlanned && !orders.HasPlannedRecord && (signOff is null || !this.Fits([.. ident.Open, .. signOff.Open], block.End)))
        {
            await asRun.RecordProgrammeSkipAsync(block.Id, block.PlannedStart, AsRunReason.HardOut, CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        // The tries of an ident that failed took the time.
        AsRunReason reason = !orders.HasPlayedIdent && orders.Ended.Values.Any(r => r.Kind == EntryKind.Ident) ? AsRunReason.IdentUnavailable : AsRunReason.HardOut;
        foreach (AirUnit unit in content)
        {
            await this.SkipAsync(unit, reason).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Plays one recording of a human, a Japanese sentence, an episode or a story, of the units that are there or as new fill. The phrases
    /// before it in its unit and the English sentence after it are synthetic, so they do not air.
    /// </summary>
    private async Task<bool> PlayWithoutIdentAsync(AirUnit[] content, CancellationToken stoppingToken)
    {
        foreach (AirUnit unit in content)
        {
            int human = Array.FindIndex(unit.Open, e => e.Kind is EntryKind.PairJapanese or EntryKind.Episode or EntryKind.Story);
            if (human < 0 || !this.Fits([unit.Open[human]], this._contentEnd))
            {
                continue;
            }

            await this.PlayUnitAsync(unit with { Open = [unit.Open[human]] }, stoppingToken).ConfigureAwait(false);
            await orders.ReadAsync(stoppingToken).ConfigureAwait(false);
            if (orders.Ended.ContainsKey(unit.Open[human].Index))
            {
                this._identFailed = false;
                await this.SkipAsync(unit with { Open = [.. unit.Open[..human], .. unit.Open[(human + 1)..].TakeWhile(e => e.Kind == EntryKind.PairEnglish)] }, AsRunReason.IdentUnavailable).ConfigureAwait(false);
            }

            return true;
        }

        return await this.AddFillAsync(this.GapAfter(ident: null, hasIdentPlayed: false), ident: null, stoppingToken).ConfigureAwait(false);
    }

    /// <summary>The units of a running order or a fill order with entries that have not ended.</summary>
    private AirUnit[] OpenUnits(RunningOrder? order) =>
        order is null ? []
        : [.. RunningOrderUnits.Of(order).Select(u => new AirUnit(order, u, [.. u.Where(e => !orders.Ended.ContainsKey(e.Index))])).Where(u => u.Open.Length > 0)];

    /// <summary>A new unit of the ident or the sign-off; null without a recording. An ident of the running order that failed can play again.</summary>
    private async Task<AirUnit?> NewAsync(EntryKind kind, CancellationToken stoppingToken)
    {
        RunningOrderEntry? entry = await this.ContainAsync(() => filler.FindAsync(kind, stoppingToken), stoppingToken).ConfigureAwait(false)
            ?? orders.Planned?.Entries.FirstOrDefault(e => e.Kind == kind);
        return entry is null ? null : new AirUnit(Order: null, [entry], [entry]);
    }

    /// <summary>The time after the ident, when one comes first, up to the time by which content ends.</summary>
    private FillGap GapAfter(AirUnit? ident, bool hasIdentPlayed)
    {
        bool leadInDue = this.LeadInDue();
        TimeSpan left = this._contentEnd - this.Now - (player.NeedProbe ? director.LeadIn : TimeSpan.Zero);
        if (ident is not null)
        {
            left -= this.LengthOf(ident.Open, leadInDue);
            leadInDue = TimeSpan.FromSeconds(ident.Open[^1].GapAfter) >= playout.IdleGapLimit;
        }

        // The time of the sign-off is off already, so to the choice this is a block like any other.
        return new FillGap(block with { Last = false }, left, leadInDue, IsLate: !orders.IsKnown, hasIdentPlayed);
    }

    /// <summary>Adds a new piece of fill to the fill order, after the ident when one is given.</summary>
    /// <returns>False when nothing fits, or the filler failed.</returns>
    private Task<bool> AddFillAsync(FillGap gap, RunningOrderEntry? ident, CancellationToken stoppingToken) =>
        this.AddFillAsync(() => filler.FillAsync(gap, ident, stoppingToken), stoppingToken);

    private async Task<bool> AddFillAsync(Func<Task<RunningOrder?>> add, CancellationToken stoppingToken)
    {
        if (await this.ContainAsync(add, stoppingToken).ConfigureAwait(false) is not { } fill)
        {
            return false;
        }

        orders.Fill = fill;
        return true;
    }

    /// <summary>Asks for fill or a phrase. A failure is logged and gives null: it must end neither the block nor its records.</summary>
    private async Task<T?> ContainAsync<T>(Func<Task<T?>> ask, CancellationToken stoppingToken)
        where T : class
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The filler failed.");
            reports.Fail(PersonaId.Continuity);
            this._fillFailed = true;
            return null;
        }
    }

    /// <summary>
    /// Begins an entry or a probe as work of the broadcast; one of a development run is none, and nothing holds it. After a refusal the next
    /// look finds the pause.
    /// </summary>
    private bool TryBegin() => isRun || control.TryBegin(BroadcastWork.Entry);

    private void End()
    {
        if (!isRun)
        {
            control.End(BroadcastWork.Entry);
        }
    }

    /// <summary>
    /// Why a unit is left out before any look at the time: an entry of it has failed, or it is news after a first news unit that did not play.
    /// The other units do not follow the news. Null when its open entries may play.
    /// </summary>
    private AsRunReason? SkipReason(AirUnit unit)
    {
        if (unit.Entries.Any(e => orders.Ended.TryGetValue(e.Index, out AsRunEntry? record) && BlockOrders.Breaks(record)))
        {
            return AsRunReason.UnitIncomplete;
        }

        if (unit.Kind != UnitKind.News)
        {
            return null;
        }

        RunningOrderEntry[] firstNews = RunningOrderUnits.Of(unit.Order!).First(u => RunningOrderUnits.KindOf(u) == UnitKind.News);
        return firstNews[0].Unit != unit.Entries[0].Unit && firstNews.All(e => orders.Ended.ContainsKey(e.Index)) ? this.ReasonOf(firstNews) : null;
    }

    /// <summary>
    /// The reason that later units take from a unit that has ended, or null when it played; a link that did not play does not count, because
    /// the unit goes on without it, and cut content gives none, because the block goes on after it.
    /// </summary>
    private AsRunReason? ReasonOf(RunningOrderEntry[] unit)
    {
        AsRunEntry[] records = [.. unit.Select(e => orders.Ended[e.Index]).Where(r => r.Kind != EntryKind.Link || r.Outcome == AsRunOutcome.Played)];
        if (records.All(r => r.Outcome == AsRunOutcome.Played) || records.Any(BlockOrders.IsCut))
        {
            return null;
        }

        return records.Any(r => r.Outcome == AsRunOutcome.Failed)
            ? AsRunReason.UnitIncomplete
            : records.First(r => r.Outcome != AsRunOutcome.Played).Reason ?? AsRunReason.UnitIncomplete;
    }

    private bool Fits(RunningOrderEntry[] entries, DateTimeOffset end) => this.LengthOf(entries, this.LeadInDue()) <= end - this.Now;

    private TimeSpan LengthOf(RunningOrderEntry[] entries, bool leadInDue) =>
        UnitFit.Length(entries, leadInDue, director.LeadIn, director.Margin, playout.IdleGapLimit);

    /// <summary>The lead-in is due before the first entry of the process and after an idle gap of at least the limit.</summary>
    private bool LeadInDue() => player.LastEnded is not { } ended || time.GetElapsedTime(ended) >= playout.IdleGapLimit;

    /// <summary>
    /// Probes the sink with the lead-in alone. When it does not answer, waits for the interval of the probe, at most until the end of the block.
    /// </summary>
    private async Task ProbeAsync(CancellationToken stoppingToken)
    {
        Task changed = control.Changed;
        if (!this.TryBegin())
        {
            return;
        }

        bool passed;
        player.Current = new PlayingBlock(block.Id, HasStarted: true);
        try
        {
            string silence = SilenceWav.Ensure(paths.Audio, director.LeadIn);
            player.Publish(PlayoutState.Probing);
            passed = await audio.PlayAsync(silence, director.LeadIn.TotalSeconds, ProbeVolume, TimeSpan.Zero, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            player.Publish(PlayoutState.Idle);
            this.End();
        }

        player.NeedProbe = !passed;
        this._sinkLost = !passed;
        if (!passed)
        {
            silences.NothingPlays(AsRunReason.SinkUnavailable);
            await this.WaitAsync(changed, block.End, again: true, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Plays the open entries of a unit one by one, after a probe of the sink when one is due; a new unit first goes to the fill order. After
    /// a failed entry the rest of the unit is left out. A failed link is recorded and the unit goes on after its gap, on the timeline the fit
    /// check counted. Every failed entry, a link included, makes the sink be probed before the next unit; no probe runs inside a unit. In a
    /// pause the entries that have not begun stay open.
    /// </summary>
    /// <returns>False when a new unit cannot be added to the fill order.</returns>
    private async Task<bool> PlayUnitAsync(AirUnit unit, CancellationToken stoppingToken)
    {
        if (player.NeedProbe)
        {
            await this.ProbeAsync(stoppingToken).ConfigureAwait(false);
            return true;
        }

        if (unit.Order is null)
        {
            if (!await this.AddFillAsync(async () => await store.AddFillAsync(block, [unit.Open], stoppingToken).ConfigureAwait(false), stoppingToken).ConfigureAwait(false))
            {
                return false;
            }

            unit = this.OpenUnits(orders.Fill)[^1];
        }

        player.Current = new PlayingBlock(block.Id, HasStarted: true);
        for (int i = 0; i < unit.Open.Length; i++)
        {
            RunningOrderEntry entry = unit.Open[i];
            if (!this.TryBegin())
            {
                return true;
            }

            bool played;
            try
            {
                played = await this.PlayEntryAsync(unit.Order!, entry, stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                this.End();
            }

            if (!played)
            {
                player.NeedProbe = true;
                if (entry.Kind != EntryKind.Link)
                {
                    this._identFailed = entry.Kind == EntryKind.Ident;
                    this._sinkLost = true;
                    await this.SkipAsync(unit with { Open = unit.Open[(i + 1)..] }, AsRunReason.UnitIncomplete).ConfigureAwait(false);
                    return true;
                }
            }

            player.LastEnded = time.GetTimestamp();
            if (entry.GapAfter > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(entry.GapAfter), time, stoppingToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Plays one entry and records how it ended. Its <c>started</c> record is on storage before its player starts, lead-in included; when
    /// that write fails, the entry does not play and the block fails. A stop of the host records content on air
    /// <c>failed</c>, <c>shutdown</c>; a phrase on air gets no <c>ended</c> record, so it plays again at the next start.
    /// </summary>
    /// <returns>Whether it played.</returns>
    private async Task<bool> PlayEntryAsync(RunningOrder order, RunningOrderEntry entry, CancellationToken stoppingToken)
    {
        string path = entry.Kind switch
        {
            EntryKind.Episode => paths.EpisodeFile(entry.AudioKey),
            EntryKind.Story => paths.StoryFile(entry.AudioKey),
            _ => paths.AudioFile(entry.AudioKey),
        };

        // An entry that a stop comes before has no record, so that the next start does not take it for a cut one.
        stoppingToken.ThrowIfCancellationRequested();
        TimeSpan leadIn = this.LeadInDue() ? director.LeadIn : TimeSpan.Zero;
        DateTimeOffset startedAt = await asRun.RecordStartedAsync(order, entry, CancellationToken.None).ConfigureAwait(false);
        PlayoutCue cue = new(order, entry, startedAt, Ended: false);
        player.Cue = cue;
        bool played;
        player.Publish(PlayoutState.Airing(entry));
        try
        {
            played = await silences.AirAsync(() => audio.PlayAsync(path, entry.Seconds, Math.Pow(10, entry.GainDb / 20), leadIn, stoppingToken)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            played = false;
        }
        finally
        {
            player.Publish(PlayoutState.Idle);
        }

        if (!played && stoppingToken.IsCancellationRequested)
        {
            if (BlockOrders.IsContentKind(entry.Kind))
            {
                await this.RecordAsync(cue, AsRunOutcome.Failed, AsRunReason.Shutdown).ConfigureAwait(false);
            }

            stoppingToken.ThrowIfCancellationRequested();
        }

        if (played)
        {
            work.Add(1);
            await this.RecordAsync(cue, AsRunOutcome.Played, null).ConfigureAwait(false);
        }
        else
        {
            work.Fault();
            await this.RecordAsync(cue, AsRunOutcome.Failed, AsRunReason.PlayerFailed).ConfigureAwait(false);
        }

        return played;
    }

    /// <summary>
    /// Records the entry of the cue, which was on air, then marks the cue ended; the write is not cancellable, so its outcome lands also
    /// during shutdown.
    /// </summary>
    private async Task RecordAsync(PlayoutCue cue, AsRunOutcome outcome, AsRunReason? reason)
    {
        await asRun.RecordEntryAsync(cue.Order, cue.Entry, outcome, reason, CancellationToken.None).ConfigureAwait(false);
        player.Cue = cue with { Ended = true };
    }

    /// <summary>Ends the open entries of a unit that do not play, and reports a fault, unless the end of the block is the cause.</summary>
    private async Task SkipAsync(AirUnit unit, AsRunReason reason)
    {
        if (reason != AsRunReason.HardOut)
        {
            work.Fault();
        }

        foreach (RunningOrderEntry entry in unit.Open)
        {
            await orders.SkipAsync(unit.Order!, entry, reason).ConfigureAwait(false);
        }
    }

    /// <summary>A unit with entries that have not ended.</summary>
    /// <param name="Order">The running order or the fill order that has it; null for one that goes to the fill order before it plays.</param>
    /// <param name="Entries">All its entries.</param>
    /// <param name="Open">Those that have not ended, a cut phrase included.</param>
    private sealed record AirUnit(RunningOrder? Order, RunningOrderEntry[] Entries, RunningOrderEntry[] Open)
    {
        // The running-order store refuses a unit without a kind.
        public UnitKind Kind => RunningOrderUnits.KindOf(this.Entries)!.Value;

        public bool IsContent => this.Kind is not (UnitKind.Ident or UnitKind.SignOff);
    }
}
