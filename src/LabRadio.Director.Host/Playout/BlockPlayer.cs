// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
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
/// Airs one block after the other as <see cref="PlayoutService"/> asks. With <see cref="BlockAir"/>, which plays one block to its end, it
/// is the only component that opens the sink. A block plays the units of its running order that still fit, then what
/// <see cref="GapFiller"/> finds, up to its end. While its preparation runs it has fill alone, and the running order follows the piece on
/// air when it comes. The last block of the day signs off in its last minute. Every unit plays whole or is skipped, never past the end of
/// the block, and every record goes through <see cref="AsRunLog"/>. The sink is probed before the first block of a day and after a failed
/// entry, not between two blocks. After a crash or a stop of the host the next start goes on with the entries that have not ended: a cut
/// phrase plays again, cut content does not. Before each entry and each probe of a block of the timetable it asks
/// <see cref="BroadcastControl"/>: in a pause it gives the block back between two entries, and the next call goes on in the same way.
/// </summary>
internal sealed class BlockPlayer
{
    /// <summary>The name of the activity around the air of one programme.</summary>
    public const string ActivityName = "air_programme";

    /// <summary>
    /// The last part of a block: when nothing fits any more, the next block may start in it, and the last block of the day signs off in it.
    /// </summary>
    public static readonly TimeSpan LastPart = TimeSpan.FromSeconds(60);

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
    /// Gets or sets the entry that started last in the block on air, also in the gap and the sink probe after it; null before the first entry
    /// of this session starts, when no block airs, and while a block has nothing to play. <see cref="BlockAir"/> sets it.
    /// </summary>
    public PlayoutCue? Cue
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Gets or sets the block that waits for its planned start or is on air; null when there is none, also while a block has nothing to play
    /// and while one that has passed gets its records. <see cref="BlockAir"/> sets it while the block airs.
    /// </summary>
    public PlayingBlock? Current
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether a probe of the sink comes before the next entry. The sink outlasts a block, so this does too.
    /// </summary>
    public bool NeedProbe { get; set; } = true;

    /// <summary>
    /// Gets or sets when the last entry ended, in this block or one before it; null before the first one. The time is a monotonic one: a step of
    /// the wall clock must neither shorten nor lengthen the idle gap.
    /// </summary>
    public long? LastEnded { get; set; }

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

                BlockOrders orders = this.OrdersOf(blockId);
                await orders.StartAsync(stoppingToken).ConfigureAwait(false);
                await orders.CloseAsync(this._control.WasPausedAt(end) ? AsRunReason.Paused : AsRunReason.HardOut).ConfigureAwait(false);
                return orders.IsKnown;
            },
            stoppingToken);

    /// <summary>Publishes what playout does with the sink: one value replaced at each change.</summary>
    /// <param name="state">The state.</param>
    public void Publish(PlayoutState state) => Volatile.Write(ref this._state, state);

    /// <summary>Waits for a change, at most for the interval of the probe.</summary>
    /// <param name="changed">Completes at the change.</param>
    /// <param name="stoppingToken">The host's stopping token.</param>
    /// <returns>A task that completes when the wait has ended.</returns>
    public async Task WaitForNextTryAsync(Task changed, CancellationToken stoppingToken)
    {
        await changed.WaitAsync(this._playout.ProbeInterval, this._time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        stoppingToken.ThrowIfCancellationRequested();
    }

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

        BlockOrders orders = this.OrdersOf(block.Id);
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
            this.NeedProbe = true;
        }

        this._lastBlock = block;
        NewsroomReports reports = this._newsroom.For(block.Id);
        using PersonaWork work = reports.Begin(PersonaId.Playout);
        this._hasBegun = true;
        BlockAir air = new(this, block, isRun, orders, work, reports, this._player, this._store, this._asRun, this._paths, this._director, this._playout, this._time, this._control, this._filler, this._silences, this._logger);
        bool ended = await air.RunAsync(stoppingToken).ConfigureAwait(false);
        work.Done();
        return ended;
    }

    private BlockOrders OrdersOf(string blockId) =>
        new(blockId, this._store, this._asRun, this._index, this._time, this._newsroom.For(blockId), this._isPreparing, this._logger);

    /// <summary>Begins the count of the block on air, unless the block goes on after a pause or a failure.</summary>
    private void ResetFor(Block block)
    {
        if (this._countedBlockId != block.Id)
        {
            this._countedBlockId = block.Id;
            this._newsroom.ResetForBlock();
        }
    }
}
