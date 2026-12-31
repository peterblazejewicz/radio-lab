// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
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
/// Airs one block after the other as <see cref="PlayoutService"/> asks: the only component that opens the sink. A block plays the units of its
/// running order that still fit, then what <see cref="GapFiller"/> finds, up to its end. While its preparation runs it has fill alone, and the
/// running order follows the piece on air when it comes. The last block of the day signs off in its last minute. Every unit plays whole or
/// is skipped, never past the end of the block, and every record goes through <see cref="AsRunLog"/>. The sink is probed before the first
/// block of a day and after a failed entry, not between two blocks. After a crash or a stop of the host the next start goes on with the
/// entries that have not ended: a cut phrase plays again, cut content does not. Before each entry and each probe of a block of the timetable it
/// asks <see cref="BroadcastControl"/>: in a pause it gives the block back between two entries, and the next call goes on in the same way.
/// </summary>
internal sealed class BlockPlayer
{
    /// <summary>The name of the activity around the air of one programme.</summary>
    public const string ActivityName = "air_programme";

    /// <summary>
    /// The last part of a block: when nothing fits any more, the next block may start in it, and the last block of the day signs off in it.
    /// </summary>
    public static readonly TimeSpan LastPart = TimeSpan.FromSeconds(60);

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
    private readonly NewsroomStatus _newsroom;
    private readonly Reservations _reservations;
    private readonly GapFiller _filler;
    private readonly SilenceRecorder _silences;
    private readonly Func<string, bool> _isPreparing;
    private readonly ILogger<BlockPlayer> _logger;

    // The sink outlasts a block, so whether a probe comes before the next entry does too. The time of the last entry is a monotonic one: a
    // step of the wall clock must neither shorten nor lengthen the idle gap.
    private bool _needProbe = true;
    private long? _lastEnded;
    private Block? _lastBlock;

    // The block whose count the two personas of the air have begun; a new try after a failure goes on with it.
    private string? _countedBlockId;

    // When the caller could look again after the last failure of a block that had not reached its end; a monotonic time too.
    private long? _lastFailed;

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
    /// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
    /// <param name="reservations">What the blocks hold; the end of a block frees what it held.</param>
    /// <param name="filler">The filler of the gaps.</param>
    /// <param name="silences">The recorder of silences, which learns what sounds and why nothing plays.</param>
    /// <param name="isPreparing">Whether the preparation of a block runs, by its id.</param>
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
        NewsroomStatus newsroom,
        Reservations reservations,
        GapFiller filler,
        SilenceRecorder silences,
        Func<string, bool> isPreparing,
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
        this._newsroom = newsroom;
        this._reservations = reservations;
        this._filler = filler;
        this._silences = silences;
        this._isPreparing = isPreparing;
        this._logger = logger;
    }

    /// <summary>Gets what playout does with the sink now.</summary>
    public PlayoutState State => Volatile.Read(ref this._state);

    /// <summary>
    /// Gets the entry that started last in the block on air, also in the gap and the sink probe after it; null before the first entry of
    /// this session starts, when no block airs, and while a block has nothing to play.
    /// </summary>
    public PlayoutCue? Cue
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Gets the block that waits for its planned start or is on air; null when there is none, also while a block has nothing to play and
    /// while one that has passed gets its records.
    /// </summary>
    public PlayingBlock? Current
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>Whether a block can start: its preparation has ended and its running order is there.</summary>
    /// <param name="blockId">The id of the block.</param>
    /// <returns>True when it can.</returns>
    public bool IsReady(string blockId) => !this._isPreparing(blockId) && this._store.ProgrammeIds().Contains(blockId);

    /// <summary>
    /// Airs one block, then frees what it held. A failure is logged. Before the end of the block it gives the block back, so that it goes on as
    /// after a restart; from its end on it ends that block only. A block that is given back holds its choices on.
    /// </summary>
    /// <param name="block">The block, of the timetable as it is now or of a development run; it has not passed, or is one of a run.</param>
    /// <param name="startAt">The earliest start: the planned one, or up to a minute before it when the block follows another one.</param>
    /// <param name="stoppingToken">
    /// The host's stopping token; cancelling it ends the running player and records content on air <c>shutdown</c>, a phrase not at all.
    /// </param>
    /// <returns>
    /// True when the block has ended. False when the caller has to look again: a pause of the broadcast has come, something changed while there
    /// was nothing to play, the block has failed before its end, or it has passed with no running order and no record that says why.
    /// </returns>
    public Task<bool> PlayAsync(Block block, DateTimeOffset startAt, CancellationToken stoppingToken) =>
        this.ContainAsync(block.Id, block.End, () => this.AirAsync(block, startAt, stoppingToken), stoppingToken);

    /// <summary>
    /// Gives a block that has passed, or that the timetable no longer has, its last records and frees what it held. One whose records are too
    /// old to be kept whole gets none.
    /// </summary>
    /// <param name="blockId">The id of the block.</param>
    /// <param name="end">The end of the block as the timetable gives it now.</param>
    /// <param name="stoppingToken">The host's stopping token; it does not cancel a record.</param>
    /// <returns>False when the block has no running order and no record that says why: one of the two can still come.</returns>
    public Task<bool> CloseAsync(string blockId, DateTimeOffset end, CancellationToken stoppingToken) =>
        this.ContainAsync(
            blockId,
            end,
            async () =>
            {
                IReadOnlyList<AsRunEntry> records = this._index.RecordsOf(blockId);
                if (records.Count == 0 && this._index.HasRecord(blockId))
                {
                    return true;
                }

                BlockOrders orders = new(this, blockId);
                await orders.StartAsync(stoppingToken).ConfigureAwait(false);
                await orders.CloseAsync(this._control.WasPausedAt(end) ? AsRunReason.Paused : AsRunReason.HardOut).ConfigureAwait(false);
                return orders.IsKnown;
            },
            stoppingToken);

    /// <summary>
    /// Runs the work on a block, logs its failure and frees what the block held when it has ended. A failure before the end of the block does
    /// not end it: the caller looks again at once, so that one failure leaves no silence, and after a failure that follows another one within
    /// the interval of the probe only after that interval or a change.
    /// </summary>
    private async Task<bool> ContainAsync(string blockId, DateTimeOffset end, Func<Task<bool>> work, CancellationToken stoppingToken)
    {
        // Taken before the work, so that a change during it ends the wait after its failure.
        Task changed = this._control.Changed;
        bool failed = false;
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(PreparationRunner.ProgrammeIdKey, blockId);
        using IDisposable? scope = this._logger.BeginScope(new Dictionary<string, object> { [PreparationRunner.ProgrammeIdKey] = blockId });
        this._hasBegun = false;
        try
        {
            if (!await work().ConfigureAwait(false))
            {
                return false;
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            failed = true;
            this._logger.LogError(ex, "Playout of programme {ProgrammeId} failed.", blockId);
            if (!this._hasBegun)
            {
                this._newsroom.For(blockId).Fail(PersonaId.Playout);
            }
        }
        finally
        {
            this.Current = null;
            this.Cue = null;
        }

        if (failed && this._time.GetUtcNow() < end)
        {
            if (this._lastFailed is { } last && this._time.GetElapsedTime(last) < this._playout.ProbeInterval)
            {
                await this.WaitForNextTryAsync(changed, stoppingToken).ConfigureAwait(false);
            }

            this._lastFailed = this._time.GetTimestamp();
            return false;
        }

        await this._reservations.ReleaseAsync(blockId).ConfigureAwait(false);
        return true;
    }

    /// <summary>Waits for a change, at most for the interval of the probe.</summary>
    private async Task WaitForNextTryAsync(Task changed, CancellationToken stoppingToken)
    {
        await changed.WaitAsync(this._playout.ProbeInterval, this._time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        stoppingToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Airs one block. Content that a crash cut first gets its <c>interrupted</c> record. A block that has signed off is over. Any other one
    /// waits for its start and plays up to its end.
    /// </summary>
    private async Task<bool> AirAsync(Block block, DateTimeOffset startAt, CancellationToken stoppingToken)
    {
        // While the block waits for its start, the two personas of the air keep what they did for the one before it.
        bool waits = this._time.GetUtcNow() < startAt;
        if (!waits)
        {
            this.ResetFor(block);
        }

        BlockOrders orders = new(this, block.Id);
        await orders.StartAsync(stoppingToken).ConfigureAwait(false);
        if (orders.HasSignedOff && orders.IsKnown)
        {
            await orders.CloseAsync(AsRunReason.HardOut).ConfigureAwait(false);
            return true;
        }

        bool isRun = ProgrammeIds.IsDevelopment(block.Id);
        if (waits)
        {
            this.Current = new PlayingBlock(block.Id, HasStarted: false);
            do
            {
                Task changed = this._control.Changed;
                if (!isRun && this._control.IsHeld)
                {
                    return false;
                }

                await this._control.WaitAsync(changed, startAt, stoppingToken).ConfigureAwait(false);
            }
            while (this._time.GetUtcNow() < startAt);
            this.ResetFor(block);
        }

        if (this._lastBlock is not { } last || (last.Id != block.Id && last.End != block.PlannedStart))
        {
            this._needProbe = true;
        }

        this._lastBlock = block;
        using PersonaWork work = this._newsroom.For(block.Id).Begin(PersonaId.Playout);
        this._hasBegun = true;
        bool ended = await new BlockAir(this, block, isRun, orders, work).RunAsync(stoppingToken).ConfigureAwait(false);
        work.Done();
        return ended;
    }

    /// <summary>Begins the count of the block on air, unless the block goes on after a pause or a failure.</summary>
    private void ResetFor(Block block)
    {
        if (this._countedBlockId != block.Id)
        {
            this._countedBlockId = block.Id;
            this._newsroom.ResetForBlock();
        }
    }

    /// <summary>Publishes what playout does with the sink: one value replaced at each change.</summary>
    private void Publish(PlayoutState state) => Volatile.Write(ref this._state, state);

    /// <summary>Whether an entry is content, which plays at most once; every other kind is a continuity phrase, which plays again when it was cut.</summary>
    private static bool IsContentKind(EntryKind kind) => kind is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.PairEnglish or EntryKind.Episode or EntryKind.Story;

    /// <summary>Whether an <c>ended</c> record is that of content that a crash or a stop of the host cut.</summary>
    private static bool IsCut(AsRunEntry ended) =>
        IsContentKind(ended.Kind) && (ended.Outcome == AsRunOutcome.Interrupted || ended.Reason == AsRunReason.Shutdown);

    /// <summary>
    /// Whether an <c>ended</c> record breaks its unit, so that the open entries of the unit do not play: the record of an entry that did
    /// not play, except a link, cut content, and a phrase that did not air because the ident had not played. An entry skipped
    /// <c>unit_incomplete</c> breaks nothing itself: it follows the one that did, or a cut Japanese sentence.
    /// </summary>
    private static bool Breaks(AsRunEntry ended) =>
        ended.Outcome != AsRunOutcome.Played
        && ended.Reason is not (AsRunReason.UnitIncomplete or AsRunReason.IdentUnavailable)
        && ended.Kind != EntryKind.Link
        && !IsCut(ended);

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
    /// Ends each entry of a running order or a fill order that has not ended, in index order: <c>ident_unavailable</c> when no ident of the
    /// block played, <c>unit_incomplete</c> in a broken unit, else for the reason why the block ends; a cut phrase is <c>interrupted</c>
    /// instead. An ident entry gets the reason why the block ends. When that is a pause or the sink and an ident is still open, the same kept
    /// the entries after it off the air. The writes are not cancellable, so the block ends with one <c>ended</c> record per entry.
    /// </summary>
    private async Task SkipUnrecordedAsync(RunningOrder order, IReadOnlyList<AsRunEntry> records, AsRunReason passed)
    {
        Dictionary<int, AsRunEntry> ended = EndedByIndex(records);
        bool identPlayed = records.Any(r => r.Kind == EntryKind.Ident && r.Outcome == AsRunOutcome.Played);
        bool identCut = passed != AsRunReason.HardOut && order.Entries.Any(e => e.Kind == EntryKind.Ident && !ended.ContainsKey(e.Index));
        HashSet<int> brokenUnits = [.. order.Entries.Where(e => ended.TryGetValue(e.Index, out AsRunEntry? record) && Breaks(record)).Select(e => e.Unit)];
        foreach (RunningOrderEntry entry in order.Entries.Where(e => !ended.ContainsKey(e.Index)).OrderBy(e => e.Index))
        {
            AsRunReason reason = !identPlayed && !identCut && entry.Kind != EntryKind.Ident ? AsRunReason.IdentUnavailable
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

    /// <summary>The running order and the fill order of one block, with what its records say of them.</summary>
    private sealed class BlockOrders(BlockPlayer player, string blockId)
    {
        /// <summary>Gets the records of the block at the last read.</summary>
        public IReadOnlyList<AsRunEntry> Records { get; private set; } = [];

        /// <summary>Gets the <c>ended</c> record of each entry that has one, at the last read.</summary>
        public Dictionary<int, AsRunEntry> Ended { get; private set; } = [];

        /// <summary>Gets the running order; null while it is not there, and when the block has a record of its own, so that nothing of it airs.</summary>
        public RunningOrder? Planned
        {
            get => this.IsGivenUp ? null : field;
            private set;
        }

        /// <summary>Gets or sets the fill order; null when the block has none.</summary>
        public RunningOrder? Fill { get; set; }

        /// <summary>Gets a value indicating whether the block has its running order or a record that says why it has none; else it is late.</summary>
        public bool IsKnown => this.Planned is not null || this.IsGivenUp;

        /// <summary>Gets a value indicating whether an entry of the running order has a record.</summary>
        public bool HasPlannedRecord => this.Records.Any(r => r.EntryIndex < RunningOrder.FillIndexBase);

        /// <summary>Gets a value indicating whether an ident of the block has played, planned or not.</summary>
        public bool HasPlayedIdent => this.Records.Any(r => r.Kind == EntryKind.Ident && r.Outcome == AsRunOutcome.Played);

        /// <summary>Gets a value indicating whether the sign-off of the block has ended, whatever its outcome: it airs once.</summary>
        public bool HasSignedOff => this.Records.Any(r => r.Kind == EntryKind.SignOff && r.Event == AsRunEvent.Ended);

        /// <summary>Gets or sets a value indicating whether nothing of a running order airs: it is unreadable, or the block has a record of its own.</summary>
        private bool IsGivenUp
        {
            get => field || this.Records.Any(r => r.IsProgrammeLevel);
            set;
        }

        /// <summary>
        /// Reads the fill order and, as <see cref="ReadAsync"/>, the running order. A fill order that cannot be read is logged and counts as none.
        /// </summary>
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            this.ReadRecords();
            try
            {
                this.Fill = await player._store.ReadFillAsync(blockId, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                player._logger.LogWarning(ex, "The fill order is unreadable; it does not go on.");
            }

            if (this.Fill is { } fill)
            {
                await player.EndInterruptedAsync(fill, this.Records).ConfigureAwait(false);
            }

            await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Reads the records, and the running order when it was not there and the preparation has ended. One that cannot be read gets a
        /// block-level <c>running_order_unreadable</c>. Content that a crash cut gets its <c>interrupted</c> record.
        /// </summary>
        public async Task ReadAsync(CancellationToken cancellationToken)
        {
            this.ReadRecords();
            if (this.IsKnown || player._isPreparing(blockId))
            {
                return;
            }

            try
            {
                this.Planned = await player._store.ReadAsync(blockId, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                player._logger.LogWarning(ex, "The running order is unreadable; nothing of it airs.");

                // The start time is in the file that cannot be read, so the record carries the time of the read.
                this.IsGivenUp = true;
                if (await player._asRun.RecordProgrammeSkipAsync(blockId, player._time.GetUtcNow(), AsRunReason.RunningOrderUnreadable, CancellationToken.None).ConfigureAwait(false))
                {
                    player._newsroom.For(blockId).Fail(PersonaId.Playout);
                }
            }

            if (this.Planned is { } planned)
            {
                await player.EndInterruptedAsync(planned, this.Records).ConfigureAwait(false);
            }

            this.ReadRecords();
        }

        /// <summary>
        /// Ends the block: each entry without an <c>ended</c> record gets one. A running order of which no entry has a record gets one record
        /// for the block instead.
        /// </summary>
        public async Task CloseAsync(AsRunReason reason)
        {
            this.ReadRecords();
            if (this.Planned is { } planned)
            {
                if (this.HasPlannedRecord)
                {
                    await player.SkipUnrecordedAsync(planned, this.Records, reason).ConfigureAwait(false);
                }
                else
                {
                    await player._asRun.RecordProgrammeSkipAsync(blockId, planned.StartAt, reason, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (this.Fill is { } fill)
            {
                await player.SkipUnrecordedAsync(fill, this.Records, reason).ConfigureAwait(false);
            }
        }

        private void ReadRecords()
        {
            this.Records = player._index.RecordsOf(blockId);
            this.Ended = EndedByIndex(this.Records);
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

    /// <summary>
    /// A block on air. Each look decides from the records, the running order and the stores as they are then, and plays one unit at most. So a
    /// block goes on in the same way after a pause, after a restart and when its running order comes late.
    /// </summary>
    private sealed class BlockAir(BlockPlayer player, Block block, bool isRun, BlockOrders orders, PersonaWork work)
    {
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

        private DateTimeOffset Now => player._time.GetUtcNow();

        private DateTimeOffset LastPartAt => block.End - LastPart;

        /// <summary>Plays the block to its end.</summary>
        /// <returns>False when the caller has to look again, as <see cref="PlayAsync"/> says.</returns>
        public async Task<bool> RunAsync(CancellationToken stoppingToken)
        {
            while (true)
            {
                // Taken before the look, so that a change during the look ends the wait after it.
                Task changed = player._control.Changed;
                if (!isRun && player._control.IsHeld)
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
                player._silences.NothingPlays(AsRunReason.NothingFits);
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
            if (!again || until - this.Now <= player._playout.ProbeInterval)
            {
                await player._control.WaitAsync(changed, until, stoppingToken).ConfigureAwait(false);
                return;
            }

            await player.WaitForNextTryAsync(changed, stoppingToken).ConfigureAwait(false);
        }

        private async Task<bool> CloseAsync()
        {
            AsRunReason reason = this._sinkLost ? AsRunReason.SinkUnavailable
                : !isRun && player._control.WasPausedAt(block.End) ? AsRunReason.Paused
                : AsRunReason.HardOut;
            if (reason == AsRunReason.SinkUnavailable)
            {
                work.Fault();
            }

            // The ident is why the units did not air, so each entry says so, also when none has a record.
            if (this._identMissing && !orders.HasPlayedIdent && orders.Planned is { } planned)
            {
                await player.SkipUnrecordedAsync(planned, orders.Records, reason).ConfigureAwait(false);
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
                await player._asRun.RecordProgrammeSkipAsync(block.Id, block.PlannedStart, AsRunReason.HardOut, CancellationToken.None).ConfigureAwait(false);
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
            RunningOrderEntry? entry = await this.ContainAsync(() => player._filler.FindAsync(kind, stoppingToken), stoppingToken).ConfigureAwait(false)
                ?? orders.Planned?.Entries.FirstOrDefault(e => e.Kind == kind);
            return entry is null ? null : new AirUnit(Order: null, [entry], [entry]);
        }

        /// <summary>The time after the ident, when one comes first, up to the time by which content ends.</summary>
        private FillGap GapAfter(AirUnit? ident, bool hasIdentPlayed)
        {
            bool leadInDue = this.LeadInDue();
            TimeSpan left = this._contentEnd - this.Now - (player._needProbe ? player._director.LeadIn : TimeSpan.Zero);
            if (ident is not null)
            {
                left -= this.LengthOf(ident.Open, leadInDue);
                leadInDue = TimeSpan.FromSeconds(ident.Open[^1].GapAfter) >= player._playout.IdleGapLimit;
            }

            // The time of the sign-off is off already, so to the choice this is a block like any other.
            return new FillGap(block with { Last = false }, left, leadInDue, IsLate: !orders.IsKnown, hasIdentPlayed);
        }

        /// <summary>Adds a new piece of fill to the fill order, after the ident when one is given.</summary>
        /// <returns>False when nothing fits, or the filler failed.</returns>
        private Task<bool> AddFillAsync(FillGap gap, RunningOrderEntry? ident, CancellationToken stoppingToken) =>
            this.AddFillAsync(() => player._filler.FillAsync(gap, ident, stoppingToken), stoppingToken);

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
                player._logger.LogError(ex, "The filler failed.");
                player._newsroom.For(block.Id).Fail(PersonaId.Continuity);
                this._fillFailed = true;
                return null;
            }
        }

        /// <summary>
        /// Begins an entry or a probe as work of the broadcast; one of a development run is none, and nothing holds it. After a refusal the next
        /// look finds the pause.
        /// </summary>
        private bool TryBegin() => isRun || player._control.TryBegin(BroadcastWork.Entry);

        private void End()
        {
            if (!isRun)
            {
                player._control.End(BroadcastWork.Entry);
            }
        }

        /// <summary>
        /// Why a unit is left out before any look at the time: an entry of it has failed, or it is news after a first news unit that did not play.
        /// The other units do not follow the news. Null when its open entries may play.
        /// </summary>
        private AsRunReason? SkipReason(AirUnit unit)
        {
            if (unit.Entries.Any(e => orders.Ended.TryGetValue(e.Index, out AsRunEntry? record) && Breaks(record)))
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
            if (records.All(r => r.Outcome == AsRunOutcome.Played) || records.Any(IsCut))
            {
                return null;
            }

            return records.Any(r => r.Outcome == AsRunOutcome.Failed)
                ? AsRunReason.UnitIncomplete
                : records.First(r => r.Outcome != AsRunOutcome.Played).Reason ?? AsRunReason.UnitIncomplete;
        }

        private bool Fits(RunningOrderEntry[] entries, DateTimeOffset end) => this.LengthOf(entries, this.LeadInDue()) <= end - this.Now;

        private TimeSpan LengthOf(RunningOrderEntry[] entries, bool leadInDue) =>
            UnitFit.Length(entries, leadInDue, player._director.LeadIn, player._director.Margin, player._playout.IdleGapLimit);

        /// <summary>The lead-in is due before the first entry of the process and after an idle gap of at least the limit.</summary>
        private bool LeadInDue() => player._lastEnded is not { } ended || player._time.GetElapsedTime(ended) >= player._playout.IdleGapLimit;

        /// <summary>
        /// Probes the sink with the lead-in alone. When it does not answer, waits for the interval of the probe, at most until the end of the block.
        /// </summary>
        private async Task ProbeAsync(CancellationToken stoppingToken)
        {
            Task changed = player._control.Changed;
            if (!this.TryBegin())
            {
                return;
            }

            bool passed;
            player.Current = new PlayingBlock(block.Id, HasStarted: true);
            try
            {
                string silence = SilenceWav.Ensure(player._paths.Audio, player._director.LeadIn);
                player.Publish(PlayoutState.Probing);
                passed = await player._player.PlayAsync(silence, player._director.LeadIn.TotalSeconds, ProbeVolume, TimeSpan.Zero, stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                player.Publish(PlayoutState.Idle);
                this.End();
            }

            player._needProbe = !passed;
            this._sinkLost = !passed;
            if (!passed)
            {
                player._silences.NothingPlays(AsRunReason.SinkUnavailable);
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
            if (player._needProbe)
            {
                await this.ProbeAsync(stoppingToken).ConfigureAwait(false);
                return true;
            }

            if (unit.Order is null)
            {
                if (!await this.AddFillAsync(async () => await player._store.AddFillAsync(block, [unit.Open], stoppingToken).ConfigureAwait(false), stoppingToken).ConfigureAwait(false))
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
                    player._needProbe = true;
                    if (entry.Kind != EntryKind.Link)
                    {
                        this._identFailed = entry.Kind == EntryKind.Ident;
                        this._sinkLost = true;
                        await this.SkipAsync(unit with { Open = unit.Open[(i + 1)..] }, AsRunReason.UnitIncomplete).ConfigureAwait(false);
                        return true;
                    }
                }

                player._lastEnded = player._time.GetTimestamp();
                if (entry.GapAfter > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(entry.GapAfter), player._time, stoppingToken).ConfigureAwait(false);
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
                EntryKind.Episode => player._paths.EpisodeFile(entry.AudioKey),
                EntryKind.Story => player._paths.StoryFile(entry.AudioKey),
                _ => player._paths.AudioFile(entry.AudioKey),
            };

            // An entry that a stop comes before has no record, so that the next start does not take it for a cut one.
            stoppingToken.ThrowIfCancellationRequested();
            TimeSpan leadIn = this.LeadInDue() ? player._director.LeadIn : TimeSpan.Zero;
            DateTimeOffset startedAt = await player._asRun.RecordStartedAsync(order, entry, CancellationToken.None).ConfigureAwait(false);
            PlayoutCue cue = new(order, entry, startedAt, Ended: false);
            player.Cue = cue;
            bool played;
            player.Publish(PlayoutState.Airing(entry));
            try
            {
                played = await player._silences.AirAsync(() => player._player.PlayAsync(path, entry.Seconds, Math.Pow(10, entry.GainDb / 20), leadIn, stoppingToken)).ConfigureAwait(false);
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
                if (IsContentKind(entry.Kind))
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
            await player._asRun.RecordEntryAsync(cue.Order, cue.Entry, outcome, reason, CancellationToken.None).ConfigureAwait(false);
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
                await player.SkipAsync(unit.Order!, entry, orders.Records, reason).ConfigureAwait(false);
            }
        }
    }
}
