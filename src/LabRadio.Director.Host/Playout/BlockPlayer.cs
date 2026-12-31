// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Playout;

/// <summary>The block that playout has.</summary>
/// <param name="Id">The id of the block.</param>
/// <param name="HasStarted">False while it waits for its planned start.</param>
internal sealed record PlayingBlock(string Id, bool HasStarted);

/// <summary>
/// Airs one block after the other as <see cref="PlayoutService"/> asks: the only component that opens the sink. Every unit plays whole or is
/// skipped, never past the end of the block, and every record goes through <see cref="AsRunLog"/>. Mute changes no player call and no
/// record: before each entry and each readiness probe the mute control mutes the sink again while mute is on, and each entry is recorded
/// as without mute. After a crash or a stop of the host the next start goes on with the entries that have not ended: a cut phrase plays
/// again, cut content does not. Before each entry and each probe of a block of the timetable it asks <see cref="BroadcastControl"/>: in a pause
/// it gives the block back between two entries, and the next call goes on in the same way.
/// </summary>
internal sealed class BlockPlayer
{
    /// <summary>The name of the activity around the air of one programme.</summary>
    public const string ActivityName = "air_programme";

    /// <summary>The volume of the readiness probe, which plays silence.</summary>
    private const double ProbeVolume = 1.0;

    private readonly IAudioPlayer _player;
    private readonly RunningOrderStore _store;
    private readonly AsRunLog _asRun;
    private readonly AsRunIndex _index;
    private readonly StateRootPaths _paths;
    private readonly DirectorSettings _director;
    private readonly PlayoutSettings _playout;
    private readonly TimeProvider _time;
    private readonly BroadcastControl _control;
    private readonly MuteControl _mute;
    private readonly NewsroomStatus _newsroom;
    private readonly Reservations _reservations;
    private readonly ILogger<BlockPlayer> _logger;
    // Whether the block has begun, so that its piece of work reports a failure by itself.
    private bool _hasBegun;
    private PlayoutState _state = PlayoutState.Idle;

    /// <summary>Initializes a new instance of the <see cref="BlockPlayer"/> class.</summary>
    /// <param name="player">The audio player.</param>
    /// <param name="store">The running-order store.</param>
    /// <param name="asRun">The as-run log service, the only writer of the as-run log.</param>
    /// <param name="index">The index of the as-run log.</param>
    /// <param name="paths">The state-root paths.</param>
    /// <param name="director">The director settings: lead-in and play margin.</param>
    /// <param name="playout">The playout settings: probe interval and idle-gap limit.</param>
    /// <param name="time">The clock.</param>
    /// <param name="control">What may go on air: it counts each entry and each probe of the broadcast.</param>
    /// <param name="mute">The mute control of the room-speaker output.</param>
    /// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
    /// <param name="reservations">What the blocks hold; the end of a block frees what it held.</param>
    /// <param name="logger">The logger.</param>
    public BlockPlayer(
        IAudioPlayer player,
        RunningOrderStore store,
        AsRunLog asRun,
        AsRunIndex index,
        StateRootPaths paths,
        IOptions<DirectorSettings> director,
        IOptions<PlayoutSettings> playout,
        TimeProvider time,
        BroadcastControl control,
        MuteControl mute,
        NewsroomStatus newsroom,
        Reservations reservations,
        ILogger<BlockPlayer> logger)
    {
        this._player = player;
        this._store = store;
        this._asRun = asRun;
        this._index = index;
        this._paths = paths;
        this._director = director.Value;
        this._playout = playout.Value;
        this._time = time;
        this._control = control;
        this._mute = mute;
        this._newsroom = newsroom;
        this._reservations = reservations;
        this._logger = logger;
    }

    /// <summary>Gets what playout does with the sink now.</summary>
    public PlayoutState State => Volatile.Read(ref this._state);

    /// <summary>
    /// Gets the entry that started last in the block on air, also in the gap and the sink probe after it; null before the first entry of
    /// this session starts and when no block airs.
    /// </summary>
    public PlayoutCue? Cue
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Gets the block that waits for its planned start or is on air; null when there is none, also while a block that has passed gets its
    /// records.
    /// </summary>
    public PlayingBlock? Current
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Airs one block, then frees what it held. A failure is logged and ends that block only. A block that is given back holds its choices on.
    /// </summary>
    /// <param name="blockId">The id of the block, or of a development run.</param>
    /// <param name="end">The end of the block as the timetable gives it now, in the place of the one in its running order.</param>
    /// <param name="stoppingToken">
    /// The host's stopping token; cancelling it ends the running player and records content on air <c>shutdown</c>, a phrase not at all.
    /// </param>
    /// <returns>True when the block has ended; false when a pause of the broadcast has come before its end.</returns>
    public async Task<bool> PlayAsync(string blockId, DateTimeOffset end, CancellationToken stoppingToken)
    {
        this._hasBegun = false;
        try
        {
            if (!await this.AirAsync(blockId, end, stoppingToken).ConfigureAwait(false))
            {
                return false;
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            this._logger.LogError(ex, "Playout of programme {ProgrammeId} failed.", blockId);
            if (!this._hasBegun)
            {
                this._newsroom.Fail(PersonaId.Playout);
            }
        }
        finally
        {
            this.Current = null;
            this.Cue = null;
        }

        await this._reservations.ReleaseAsync(blockId).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Airs one block. One that had ended before this call, whose records are too old to be kept whole, or that has a record and no
    /// readable running order, airs nothing and gets no record. A running order that cannot be read gets a block-level
    /// <c>running_order_unreadable</c>. Content that a crash cut first gets its <c>interrupted</c> record, whatever the time, which can end
    /// the block. Then a block found at or after its end with no record gets a block-level record, one with some records an <c>ended</c>
    /// record for each entry without one: <c>paused</c> when the end came in a pause of the broadcast, else <c>hard_out</c>. Any other block
    /// waits for its planned start and plays the entries that have not ended, a cut phrase from its start.
    /// </summary>
    /// <returns>False when a pause has come: the block has not ended and has no record of that.</returns>
    private async Task<bool> AirAsync(string programmeId, DateTimeOffset end, CancellationToken stoppingToken)
    {
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(PreparationRunner.ProgrammeIdKey, programmeId);
        using IDisposable? scope = this._logger.BeginScope(new Dictionary<string, object> { [PreparationRunner.ProgrammeIdKey] = programmeId });

        RunningOrder? order = null;
        try
        {
            order = await this._store.ReadAsync(programmeId, stoppingToken).ConfigureAwait(false);
            if (order is null)
            {
                this._logger.LogWarning("No running order for the programme; nothing airs.");
            }
        }
        catch (JsonException ex)
        {
            this._logger.LogWarning(ex, "The running order is unreadable; nothing airs.");
        }

        if (order is null ? this._index.HasRecord(programmeId) : this._index.HasEnded(programmeId, order))
        {
            return true;
        }

        if (order is null)
        {
            // The start time is in the file that cannot be read, so the record carries the time of the read.
            await this._asRun.RecordProgrammeSkipAsync(programmeId, this._time.GetUtcNow(), AsRunReason.RunningOrderUnreadable, CancellationToken.None).ConfigureAwait(false);
            this._newsroom.Fail(PersonaId.Playout);
            return true;
        }

        order = order with { HardOutAt = end };
        await this.EndInterruptedAsync(order, this._index.RecordsOf(programmeId)).ConfigureAwait(false);
        IReadOnlyList<AsRunEntry> records = this._index.RecordsOf(programmeId);
        if (AsRunIndex.HasEnded(records, order))
        {
            return true;
        }

        bool isRun = ProgrammeIds.IsDevelopment(programmeId);
        if (this._time.GetUtcNow() >= order.HardOutAt)
        {
            AsRunReason passed = !isRun && this._control.WasPausedAt(order.HardOutAt) ? AsRunReason.Paused : AsRunReason.HardOut;
            if (records.Count == 0)
            {
                await this._asRun.RecordProgrammeSkipAsync(programmeId, order.StartAt, passed, CancellationToken.None).ConfigureAwait(false);
                return true;
            }

            await this.SkipUnrecordedAsync(order, records, passed).ConfigureAwait(false);
            return true;
        }

        this.Current = new PlayingBlock(programmeId, HasStarted: false);
        do
        {
            Task changed = this._control.Changed;
            if (!isRun && this._control.IsHeld)
            {
                return false;
            }

            await this._control.WaitAsync(changed, order.StartAt, stoppingToken).ConfigureAwait(false);
        }
        while (this._time.GetUtcNow() < order.StartAt);

        using PersonaWork work = this._newsroom.Begin(PersonaId.Playout);
        this._hasBegun = true;
        this.Current = new PlayingBlock(programmeId, HasStarted: true);
        bool ended = await new ProgrammeAir(this, order, records, isRun, work).RunAsync(stoppingToken).ConfigureAwait(false);
        work.Done();
        return ended;
    }

    /// <summary>Publishes what playout does with the sink: one value replaced at each change.</summary>
    private void Publish(PlayoutState state) => Volatile.Write(ref this._state, state);

    /// <summary>Whether an entry is content, which plays at most once; every other kind is a continuity phrase, which plays again when it was cut.</summary>
    private static bool IsContentKind(EntryKind kind) => kind is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.PairEnglish or EntryKind.Episode;

    /// <summary>Whether an <c>ended</c> record is that of content that a crash or a stop of the host cut.</summary>
    private static bool IsCut(AsRunEntry ended) =>
        IsContentKind(ended.Kind) && (ended.Outcome == AsRunOutcome.Interrupted || ended.Reason == AsRunReason.Shutdown);

    /// <summary>
    /// Whether an <c>ended</c> record breaks its unit, so that the open entries of the unit do not play: the record of an entry that did
    /// not play, except a link and cut content. An entry skipped <c>unit_incomplete</c> breaks nothing itself: it follows the one that did,
    /// or a cut Japanese sentence.
    /// </summary>
    private static bool Breaks(AsRunEntry ended) =>
        ended.Outcome != AsRunOutcome.Played && ended.Reason != AsRunReason.UnitIncomplete && ended.Kind != EntryKind.Link && !IsCut(ended);

    /// <summary>
    /// Ends the content that a crash cut, which has a <c>started</c> and no <c>ended</c> record: outcome <c>interrupted</c>, no reason and
    /// the time of the write. The English sentence of a cut Japanese one, cut by a crash or a stop, is skipped <c>unit_incomplete</c>. A cut
    /// phrase stays open, because it can play again. The writes are not cancellable.
    /// </summary>
    private async Task EndInterruptedAsync(RunningOrder order, IReadOnlyList<AsRunEntry> records)
    {
        ILookup<int?, AsRunEvent> events = records.ToLookup(r => r.EntryIndex, r => r.Event);
        HashSet<int?> cut = [.. records.Where(IsCut).Select(r => r.EntryIndex)];
        foreach (RunningOrderEntry entry in order.Entries.Where(e => !events[e.Index].Contains(AsRunEvent.Ended)).OrderBy(e => e.Index))
        {
            if (IsContentKind(entry.Kind) && events[entry.Index].Contains(AsRunEvent.Started))
            {
                await this._asRun.RecordEntryAsync(order, entry, AsRunOutcome.Interrupted, null, CancellationToken.None).ConfigureAwait(false);
                cut.Add(entry.Index);
            }
            else if (entry.Kind == EntryKind.PairEnglish && cut.Contains(entry.Index - 1))
            {
                await this._asRun.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Ends a running order found after its hard out with some records: each entry that has not ended is skipped in index order,
    /// <c>ident_unavailable</c> when the ident did not play (the ident entry itself for the reason why the block passed),
    /// <c>unit_incomplete</c> in a broken unit, else for that reason; a cut phrase is <c>interrupted</c> instead. When the block passed in a
    /// pause and the ident had not ended, the pause kept the entries after it off the air, so they get its reason. The writes are not
    /// cancellable, so the programme ends with one <c>ended</c> record per entry.
    /// </summary>
    private async Task SkipUnrecordedAsync(RunningOrder order, IReadOnlyList<AsRunEntry> records, AsRunReason passed)
    {
        Dictionary<int, AsRunEntry> ended = EndedByIndex(records);
        bool identPlayed = order.Entries.Any(e => e.Kind == EntryKind.Ident && records.Any(r => r.EntryIndex == e.Index && r.Outcome == AsRunOutcome.Played));
        bool pauseCutIdent = passed == AsRunReason.Paused && order.Entries.Any(e => e.Kind == EntryKind.Ident && !ended.ContainsKey(e.Index));
        HashSet<int> brokenUnits = [.. order.Entries.Where(e => ended.TryGetValue(e.Index, out AsRunEntry? record) && Breaks(record)).Select(e => e.Unit)];
        foreach (RunningOrderEntry entry in order.Entries.Where(e => !ended.ContainsKey(e.Index)).OrderBy(e => e.Index))
        {
            AsRunReason reason = !identPlayed && !pauseCutIdent && entry.Kind != EntryKind.Ident ? AsRunReason.IdentUnavailable
                : brokenUnits.Contains(entry.Unit) ? AsRunReason.UnitIncomplete
                : passed;
            await this.SkipAsync(order, entry, records, reason).ConfigureAwait(false);
        }
    }

    /// <summary>The <c>ended</c> record of each entry that has one.</summary>
    private static Dictionary<int, AsRunEntry> EndedByIndex(IReadOnlyList<AsRunEntry> records) =>
        records.Where(r => !r.IsProgrammeLevel && r.Event == AsRunEvent.Ended)
            .GroupBy(r => r.EntryIndex!.Value).ToDictionary(g => g.Key, g => g.Last());

    /// <summary>
    /// Ends an open entry that does not play: <c>skipped</c> with the reason, or <c>interrupted</c> with no reason when an earlier session
    /// started it, so it was cut and can no longer play again. The write is not cancellable.
    /// </summary>
    private Task SkipAsync(RunningOrder order, RunningOrderEntry entry, IReadOnlyList<AsRunEntry> earlier, AsRunReason reason) =>
        earlier.Any(r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Started)
            ? this._asRun.RecordEntryAsync(order, entry, AsRunOutcome.Interrupted, null, CancellationToken.None)
            : this._asRun.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, reason, CancellationToken.None);

    /// <summary>The state of one programme on air: units in order, the session's last played entry and the skip reasons.</summary>
    private sealed class ProgrammeAir
    {
        private readonly BlockPlayer _block;
        private readonly RunningOrder _order;
        private readonly bool _isRun;
        private readonly PersonaWork _work;
        // Every record of the earlier sessions; the dictionary holds the ended one of each entry.
        private readonly IReadOnlyList<AsRunEntry> _records;
        private readonly Dictionary<int, AsRunEntry> _earlier;
        private readonly IReadOnlyList<RunningOrderEntry[]> _units;
        private readonly RunningOrderEntry[]? _firstNews;
        private readonly RunningOrderEntry[]? _pairs;
        private readonly RunningOrderEntry[]? _podcast;
        private bool _anyRecord;
        private bool _identPlayed;
        private AsRunReason? _identReason;
        private bool _contentPlayed;
        private bool _firstNewsResolved;
        private AsRunReason? _firstNewsReason;
        private bool _firstContentResolved;
        private AsRunReason? _firstContentReason;
        private bool _needProbe = true;
        private bool _sinkLost;
        private bool _isHeld;
        // A monotonic timestamp: a step of the wall clock must neither shorten nor lengthen the idle gap.
        private long? _lastEnded;

        public ProgrammeAir(BlockPlayer player, RunningOrder order, IReadOnlyList<AsRunEntry> earlier, bool isRun, PersonaWork work)
        {
            this._block = player;
            this._order = order;
            this._isRun = isRun;
            this._work = work;
            this._records = earlier;
            this._earlier = EndedByIndex(earlier);
            this._units = RunningOrderUnits.Of(order);
            this._firstNews = this._units.FirstOrDefault(u => KindOf(u) == UnitKind.News);
            this._pairs = this._units.FirstOrDefault(u => KindOf(u) == UnitKind.Pairs);
            this._podcast = this._units.FirstOrDefault(u => KindOf(u) == UnitKind.Podcast);
            this._anyRecord = earlier.Count > 0;
            this._contentPlayed = this._earlier.Values.Any(IsCut);
        }

        private TimeSpan LeadIn => this._block._director.LeadIn;

        private DateTimeOffset Now => this._block._time.GetUtcNow();

        /// <summary>Goes through the units in order.</summary>
        /// <returns>False when a pause of the broadcast has come before an entry: that entry and those after it stay open.</returns>
        public async Task<bool> RunAsync(CancellationToken stoppingToken)
        {
            for (int u = 0; u < this._units.Count; u++)
            {
                RunningOrderEntry[] unit = this._units[u];
                RunningOrderEntry[] open = this.Open(unit);
                if (open.Length == 0)
                {
                    this.Resolve(unit, this.EarlierReason(unit));
                    continue;
                }

                AsRunReason? skip = this.SkipReason(unit);
                if (skip is null && this._needProbe && await this.AwaitSinkAsync(u, stoppingToken).ConfigureAwait(false) is { } lost)
                {
                    this.ReportLeftOut(lost);
                    await this.SkipRestAsync(u, lost).ConfigureAwait(false);
                    return true;
                }

                if (this._isHeld)
                {
                    return false;
                }

                if (skip is null && !this.Fits(open))
                {
                    skip = AsRunReason.HardOut;
                }

                if (skip is { } reason)
                {
                    this.ReportLeftOut(reason);
                    await this.SkipAsync(open, reason).ConfigureAwait(false);
                    this.Resolve(unit, reason);
                    continue;
                }

                AsRunReason? broken = await this.PlayUnitAsync(open, stoppingToken).ConfigureAwait(false);
                if (this._isHeld)
                {
                    return false;
                }

                this.Resolve(unit, broken);
            }

            return true;
        }

        /// <summary>
        /// Begins an entry or a probe as work of the broadcast; one of a development run is none, and nothing holds it. A refusal ends the air
        /// of the block for now.
        /// </summary>
        private bool TryBegin()
        {
            this._isHeld = !this._isRun && !this._block._control.TryBegin(BroadcastWork.Entry);
            return !this._isHeld;
        }

        private void End()
        {
            if (!this._isRun)
            {
                this._block._control.End(BroadcastWork.Entry);
            }
        }

        // The running-order store refuses a unit without a kind.
        private static UnitKind KindOf(RunningOrderEntry[] unit) => RunningOrderUnits.KindOf(unit)!.Value;

        private static bool IsContent(UnitKind kind) => kind is UnitKind.News or UnitKind.Pairs or UnitKind.Podcast;

        /// <summary>The entries of a unit without an <c>ended</c> record of an earlier session, a cut phrase included.</summary>
        private RunningOrderEntry[] Open(RunningOrderEntry[] unit) => [.. unit.Where(e => !this._earlier.ContainsKey(e.Index))];

        /// <summary>Whether an earlier session broke a unit, so that its open entries do not play.</summary>
        private bool IsBroken(RunningOrderEntry[] unit) => unit.Any(e => this._earlier.TryGetValue(e.Index, out AsRunEntry? record) && Breaks(record));

        /// <summary>The skip a unit takes before any fit check, or null when its open entries may play.</summary>
        private AsRunReason? SkipReason(RunningOrderEntry[] unit)
        {
            UnitKind kind = KindOf(unit);
            if (kind != UnitKind.Ident && !this._identPlayed)
            {
                return AsRunReason.IdentUnavailable;
            }

            if (this.IsBroken(unit))
            {
                return AsRunReason.UnitIncomplete;
            }

            // A broken first news unit skips the later news units; the pairs and the podcast unit do not follow it.
            if (kind == UnitKind.News && unit != this._firstNews && this._firstNewsReason is { } firstReason)
            {
                return firstReason;
            }

            if (kind == UnitKind.SignOff && !this._contentPlayed)
            {
                return this._firstContentReason ?? AsRunReason.HardOut;
            }

            return null;
        }

        /// <summary>
        /// The reason that later units take from a unit that ended in an earlier session, or null when it played; a link that did not play
        /// does not count, because the unit goes on without it, and cut content gives none, because the programme goes on after it.
        /// </summary>
        private AsRunReason? EarlierReason(RunningOrderEntry[] unit)
        {
            AsRunEntry[] records = [.. unit.Select(e => this._earlier[e.Index]).Where(r => r.Kind != EntryKind.Link || r.Outcome == AsRunOutcome.Played)];
            if (records.All(r => r.Outcome == AsRunOutcome.Played) || records.Any(IsCut))
            {
                return null;
            }

            return records.Any(r => r.Outcome == AsRunOutcome.Failed)
                ? AsRunReason.UnitIncomplete
                : records.First(r => r.Outcome != AsRunOutcome.Played).Reason ?? AsRunReason.UnitIncomplete;
        }

        /// <summary>Records how a unit ended: null when every entry played or its content was cut, else the reason that later units follow.</summary>
        private void Resolve(RunningOrderEntry[] unit, AsRunReason? broken)
        {
            UnitKind kind = KindOf(unit);
            if (kind == UnitKind.Ident)
            {
                this._identPlayed = broken is null;
                this._identReason = broken;
            }
            else if (IsContent(kind))
            {
                this._contentPlayed |= broken is null;
                if (!this._firstContentResolved)
                {
                    this._firstContentResolved = true;
                    this._firstContentReason = broken;
                }

                if (unit == this._firstNews)
                {
                    this._firstNewsResolved = true;
                    this._firstNewsReason = broken;
                }
            }
        }

        /// <summary>
        /// Reports entries that do not play: a fault, unless the hard out is the cause, be it of the entries or of the ident, without which
        /// they cannot play.
        /// </summary>
        private void ReportLeftOut(AsRunReason reason)
        {
            if ((reason == AsRunReason.IdentUnavailable ? this._identReason : reason) != AsRunReason.HardOut)
            {
                this._work.Fault();
            }
        }

        /// <summary>
        /// Probes the sink with the lead-in alone until it passes, retrying every probe interval.
        /// </summary>
        /// <returns>Null when ready or held; the skip reason when no remaining unit fits any more.</returns>
        private async Task<AsRunReason?> AwaitSinkAsync(int from, CancellationToken stoppingToken)
        {
            bool lastFailed = this._sinkLost;
            bool passed = false;
            while (true)
            {
                if (!this.SomeUnitFits(from))
                {
                    return lastFailed ? AsRunReason.SinkUnavailable : AsRunReason.HardOut;
                }

                if (passed)
                {
                    this._needProbe = false;
                    this._sinkLost = false;
                    return null;
                }

                if (!this.TryBegin())
                {
                    return null;
                }

                try
                {
                    string silence = SilenceWav.Ensure(this._block._paths.Audio, this.LeadIn);
                    await this._block._mute.BeforeEntryAsync(stoppingToken).ConfigureAwait(false);
                    this._block.Publish(PlayoutState.Probing);
                    passed = await this._block._player.PlayAsync(silence, this.LeadIn.TotalSeconds, ProbeVolume, TimeSpan.Zero, stoppingToken).ConfigureAwait(false);
                }
                finally
                {
                    this._block.Publish(PlayoutState.Idle);
                    this.End();
                }

                lastFailed = !passed;
                if (!passed)
                {
                    await Task.Delay(this._block._playout.ProbeInterval, this._block._time, stoppingToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Before the ident: whether the ident and the first news unit, the ident and the pairs unit, or the ident and the podcast unit
        /// fit. After it: whether the open entries of some remaining unit that may still play fit (a later news unit only once the first
        /// one played or was cut; the pairs and the podcast unit; the sign-off only after a content unit played
        /// or content was cut).
        /// </summary>
        private bool SomeUnitFits(int from)
        {
            if (KindOf(this._units[from]) == UnitKind.Ident)
            {
                return (this._firstNews is not null && this.Fits([.. this._units[from], .. this._firstNews]))
                    || (this._pairs is not null && this.Fits([.. this._units[from], .. this._pairs]))
                    || (this._podcast is not null && this.Fits([.. this._units[from], .. this._podcast]));
            }

            return this._units.Skip(from).Any(unit =>
                this.Open(unit) is { Length: > 0 } open
                && !this.IsBroken(unit)
                && KindOf(unit) switch
                {
                    UnitKind.News => unit == this._firstNews || (this._firstNewsResolved && this._firstNewsReason is null),
                    UnitKind.Pairs or UnitKind.Podcast => true,
                    UnitKind.SignOff => this._contentPlayed,
                    _ => false,
                }
                && this.Fits(open));
        }

        private bool Fits(RunningOrderEntry[] entries) =>
            UnitFit.Fits(this.Now, this._order.HardOutAt, entries, this.LeadInDue(), this.LeadIn, this._block._director.Margin, this._block._playout.IdleGapLimit);

        /// <summary>The lead-in is due before the session's first entry and after an idle gap of at least the limit.</summary>
        private bool LeadInDue() => this._lastEnded is not { } ended || this._block._time.GetElapsedTime(ended) >= this._block._playout.IdleGapLimit;

        /// <summary>
        /// Plays the open entries of a unit one by one; returns null when all played or a pause has come before one, or
        /// <c>unit_incomplete</c> after a failed entry. A failed link is recorded and the unit goes on after its gap, on the timeline the fit
        /// check counted. Every failed entry, a link included, makes the sink be probed before the next unit; no probe runs inside a unit.
        /// </summary>
        private async Task<AsRunReason?> PlayUnitAsync(RunningOrderEntry[] open, CancellationToken stoppingToken)
        {
            for (int i = 0; i < open.Length; i++)
            {
                RunningOrderEntry entry = open[i];
                if (!this.TryBegin())
                {
                    return null;
                }

                bool played;
                try
                {
                    played = await this.PlayEntryAsync(entry, stoppingToken).ConfigureAwait(false);
                }
                finally
                {
                    this.End();
                }

                if (!played)
                {
                    this._needProbe = true;
                    if (entry.Kind != EntryKind.Link)
                    {
                        await this.SkipAsync(open[(i + 1)..], AsRunReason.UnitIncomplete).ConfigureAwait(false);
                        this._sinkLost = true;
                        return AsRunReason.UnitIncomplete;
                    }
                }

                this._lastEnded = this._block._time.GetTimestamp();
                if (entry.GapAfter > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(entry.GapAfter), this._block._time, stoppingToken).ConfigureAwait(false);
                }
            }

            return null;
        }

        /// <summary>
        /// Plays one entry and records how it ended. Its <c>started</c> record is on storage before its player starts, lead-in included; when
        /// that write fails, the entry does not play and the failure ends the programme. A stop of the host records content on air
        /// <c>failed</c>, <c>shutdown</c>; a phrase on air gets no <c>ended</c> record, so it plays again at the next start.
        /// </summary>
        /// <returns>Whether it played.</returns>
        private async Task<bool> PlayEntryAsync(RunningOrderEntry entry, CancellationToken stoppingToken)
        {
            string path = entry.Kind == EntryKind.Episode ? this._block._paths.EpisodeFile(entry.AudioKey) : this._block._paths.AudioFile(entry.AudioKey);
            await this._block._mute.BeforeEntryAsync(stoppingToken).ConfigureAwait(false);
            TimeSpan leadIn = this.LeadInDue() ? this.LeadIn : TimeSpan.Zero;
            DateTimeOffset startedAt = await this._block._asRun.RecordStartedAsync(this._order, entry, CancellationToken.None).ConfigureAwait(false);
            PlayoutCue cue = new(this._order, entry, startedAt, Ended: false);
            this._block.Cue = cue;
            this._anyRecord = true;
            bool played;
            this._block.Publish(PlayoutState.Airing(entry));
            try
            {
                played = await this._block._player.PlayAsync(path, entry.Seconds, Math.Pow(10, entry.GainDb / 20), leadIn, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                played = false;
            }
            finally
            {
                this._block.Publish(PlayoutState.Idle);
            }

            if (!played && stoppingToken.IsCancellationRequested)
            {
                if (IsContentKind(entry.Kind))
                {
                    await this.RecordAsync(cue, AsRunOutcome.Failed, AsRunReason.Shutdown).ConfigureAwait(false);
                }

                stoppingToken.ThrowIfCancellationRequested();
            }

            if (played)
            {
                this._work.Add(1);
                await this.RecordAsync(cue, AsRunOutcome.Played, null).ConfigureAwait(false);
            }
            else
            {
                this._work.Fault();
                await this.RecordAsync(cue, AsRunOutcome.Failed, AsRunReason.PlayerFailed).ConfigureAwait(false);
            }

            return played;
        }

        /// <summary>
        /// Ends the programme when no unit fits: one programme-level record when no entry has a record yet, a <c>started</c> one included,
        /// else one <c>ended</c> record per remaining entry.
        /// </summary>
        private async Task SkipRestAsync(int from, AsRunReason reason)
        {
            if (!this._anyRecord)
            {
                await this._block._asRun.RecordProgrammeSkipAsync(this._order.ProgrammeId, this._order.StartAt, reason, CancellationToken.None).ConfigureAwait(false);
                return;
            }

            foreach (RunningOrderEntry[] unit in this._units.Skip(from))
            {
                await this.SkipAsync(this.Open(unit), reason).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Records the entry of the cue, which was on air, then marks the cue ended; the write is not cancellable, so its outcome lands also
        /// during shutdown.
        /// </summary>
        private async Task RecordAsync(PlayoutCue cue, AsRunOutcome outcome, AsRunReason? reason)
        {
            await this._block._asRun.RecordEntryAsync(this._order, cue.Entry, outcome, reason, CancellationToken.None).ConfigureAwait(false);
            this._block.Cue = cue with { Ended = true };
        }

        /// <summary>Ends open entries that do not play.</summary>
        private async Task SkipAsync(IEnumerable<RunningOrderEntry> entries, AsRunReason reason)
        {
            foreach (RunningOrderEntry entry in entries)
            {
                await this._block.SkipAsync(this._order, entry, this._records, reason).ConfigureAwait(false);
                this._anyRecord = true;
            }
        }
    }
}
