// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.Playout;

/// <summary>The result of a <c>mute</c> or <c>unmute</c> call.</summary>
/// <param name="Outcome">The outcome; null when the sink command failed and nothing changed.</param>
/// <param name="State">The mute state after the call.</param>
/// <param name="Saved">False when the state changed but the mute file could not be written or removed.</param>
internal sealed record MuteChange(string? Outcome, MuteState State, bool Saved);

/// <summary>The mute state at the start of one entry.</summary>
/// <param name="On">Whether mute was on.</param>
/// <param name="Changes">The count of mute changes at that time.</param>
internal readonly record struct MuteMark(bool On, long Changes);

/// <summary>
/// The mute control of the room-speaker output: it mutes and unmutes the default audio sink and never changes playout. Mute belongs
/// to the programme that holds the programme gate at the <c>mute</c> call and ends at <c>unmute</c>, when that programme has ended at
/// a release of the gate, or when another programme holds the gate. One lock guards the state and serialises every sink command.
/// The mute file exists only while mute is on. A failed sink unmute or file removal is tried again at each entry boundary and after
/// each change of the gate's holder, with one error log line per failure.
/// </summary>
[SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable", Justification = "The lock never creates its wait handle, so it holds nothing to release; disposing it would let queued work throw at shutdown.")]
internal sealed class MuteControl
{
    /// <summary>The outcome of a <c>mute</c> that turned mute on.</summary>
    public const string Muted = "muted";

    /// <summary>The outcome of a <c>mute</c> while mute is on.</summary>
    public const string AlreadyMuted = "already_muted";

    /// <summary>The outcome of a <c>mute</c> with no programme in progress.</summary>
    public const string NothingToMute = "nothing_to_mute";

    /// <summary>The outcome of an <c>unmute</c> that turned mute off.</summary>
    public const string Unmuted = "unmuted";

    /// <summary>The outcome of an <c>unmute</c> while mute is off.</summary>
    public const string NotMuted = "not_muted";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Lock _queue = new();
    private readonly ProgrammeGate _gate;
    private readonly IAudioPlayer _player;
    private readonly MuteStore _store;
    private readonly AsRunReader _reader;
    private readonly RunningOrderStore _orders;
    private readonly TimeProvider _time;
    private readonly ILogger<MuteControl> _logger;
    private MuteState _state = new(On: false, ProgrammeId: null, ChangedAt: null);
    private long _changes;
    private bool _pendingUnmute;
    private bool _pendingRemoval;
    private Task _gateWork = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="MuteControl"/> class and registers its notice on the programme gate.</summary>
    /// <param name="gate">The programme gate: its holder is the programme in progress.</param>
    /// <param name="player">The audio player, which runs the sink command.</param>
    /// <param name="store">The mute file.</param>
    /// <param name="reader">The as-run reader, for the end of a programme.</param>
    /// <param name="orders">The running-order store, for the end of a programme.</param>
    /// <param name="time">The clock of the change time.</param>
    /// <param name="logger">The logger.</param>
    public MuteControl(ProgrammeGate gate, IAudioPlayer player, MuteStore store, AsRunReader reader, RunningOrderStore orders, TimeProvider time, ILogger<MuteControl> logger)
    {
        this._gate = gate;
        this._player = player;
        this._store = store;
        this._reader = reader;
        this._orders = orders;
        this._time = time;
        this._logger = logger;
        gate.OnHolderChanged(this.HolderChanged);
    }

    /// <summary>Gets the mute state.</summary>
    public MuteState State => Volatile.Read(ref this._state);

    /// <summary>
    /// Turns mute on for the programme that holds the gate, after the work of the last gate change: the sink mute, then the file.
    /// Mute already on, or no programme in progress, changes nothing and runs no command; a failed command changes nothing. Once
    /// started, the command runs to its end or its timeout, so the state always matches the sink.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token; it ends only the wait before the command.</param>
    /// <returns>The change.</returns>
    public async Task<MuteChange> MuteAsync(CancellationToken cancellationToken)
    {
        await this.WaitForGateWorkAsync().ConfigureAwait(false);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            MuteState state = this._state;
            if (state.On)
            {
                return new MuteChange(AlreadyMuted, state, Saved: true);
            }

            if (this._gate.Current is not { } holder)
            {
                return new MuteChange(NothingToMute, state, Saved: true);
            }

            if (!await this.SetSinkAsync(muted: true, CancellationToken.None).ConfigureAwait(false))
            {
                return new MuteChange(null, state, Saved: true);
            }

            MuteState on = new(On: true, holder.ProgrammeId, this._time.GetUtcNow());
            this.Change(on);
            this._pendingUnmute = false;
            bool saved = await this.TryWriteAsync(on).ConfigureAwait(false);
            this._pendingRemoval &= !saved;
            return new MuteChange(Muted, on, saved);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Turns mute off, after the work of the last gate change: the sink unmute, then the removal of the file; a failed removal is
    /// tried again later. Mute already off changes nothing and runs no command; a failed command changes nothing. Once started, the
    /// command runs to its end or its timeout, so the state always matches the sink.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token; it ends only the wait before the command.</param>
    /// <returns>The change.</returns>
    public async Task<MuteChange> UnmuteAsync(CancellationToken cancellationToken)
    {
        await this.WaitForGateWorkAsync().ConfigureAwait(false);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            MuteState state = this._state;
            if (!state.On)
            {
                return new MuteChange(NotMuted, state, Saved: true);
            }

            if (!await this.SetSinkAsync(muted: false, CancellationToken.None).ConfigureAwait(false))
            {
                return new MuteChange(null, state, Saved: true);
            }

            MuteState off = new(On: false, ProgrammeId: null, this._time.GetUtcNow());
            this.Change(off);
            this._pendingRemoval = !this.TryRemove();
            return new MuteChange(Unmuted, off, !this._pendingRemoval);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Runs before each entry and each readiness probe, after the work of the last gate change: while mute is on it mutes the sink
    /// again (a failure gives one error line and the entry plays), and it tries a pending unmute or file removal again.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The mark of the entry, for <see cref="MutedThroughout"/>.</returns>
    public async Task<MuteMark> BeforeEntryAsync(CancellationToken cancellationToken)
    {
        await this.WaitForGateWorkAsync().ConfigureAwait(false);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._state.On)
            {
                await this.SetSinkAsync(muted: true, cancellationToken).ConfigureAwait(false);
            }

            await this.RunPendingAsync(cancellationToken).ConfigureAwait(false);
            return new MuteMark(this._state.On, Interlocked.Read(ref this._changes));
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Whether mute was on at the mark and has not changed since: a change counter, not a time, so a change and an entry start at the
    /// same instant cannot tie.
    /// </summary>
    /// <param name="mark">The mark from <see cref="BeforeEntryAsync"/>.</param>
    /// <returns>True when mute was on throughout.</returns>
    public bool MutedThroughout(MuteMark mark) => mark.On && Interlocked.Read(ref this._changes) == mark.Changes;

    /// <summary>
    /// Applies the mute file at start-up, before playout goes on: on for a programme that has not ended keeps mute on and mutes the
    /// sink; otherwise mute is off, a file is removed and the sink is unmuted. A failed command gives one error line and is tried again
    /// at the next entry boundary.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the state is applied.</returns>
    public async Task StartUpAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            MuteState? saved = await this._store.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (saved is { On: true, ProgrammeId: { } programmeId } && !await this.HasEndedAsync(programmeId, cancellationToken).ConfigureAwait(false))
            {
                Volatile.Write(ref this._state, saved);
                await this.SetSinkAsync(muted: true, cancellationToken).ConfigureAwait(false);
                return;
            }

            this._pendingRemoval = saved is not null && !this.TryRemove();
            this._pendingUnmute = !await this.SetSinkAsync(muted: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Waits for the mute work queued by the last change of the gate's holder.</summary>
    /// <returns>A task that completes when that work has run; it never fails.</returns>
    public Task WaitForGateWorkAsync()
    {
        lock (this._queue)
        {
            return this._gateWork;
        }
    }

    /// <summary>
    /// The notice of the gate: queues the work under the mute lock, so the caller of the gate never waits for a sink command. A release
    /// ends mute only when its programme has ended (a release at a host stop leaves it on); another holder ends it at once.
    /// </summary>
    private void HolderChanged(string? holder)
    {
        lock (this._queue)
        {
            Task previous = this._gateWork;
            this._gateWork = Task.Run(() => this.AfterGateChangeAsync(previous, holder));
        }
    }

    private async Task AfterGateChangeAsync(Task previous, string? holder)
    {
        await previous.ConfigureAwait(false);
        await this._lock.WaitAsync().ConfigureAwait(false);
        try
        {
            MuteState state = this._state;
            if (state is { On: true, ProgrammeId: { } programmeId }
                && (holder is null ? await this.HasEndedAsync(programmeId, CancellationToken.None).ConfigureAwait(false) : holder != programmeId))
            {
                this.Change(new MuteState(On: false, ProgrammeId: null, this._time.GetUtcNow()));
                this._pendingUnmute = true;
                this._pendingRemoval = true;
            }

            await this.RunPendingAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError("The mute work after a change of the programme gate failed ({Failure}).", ex.GetType().Name);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Whether a programme has ended: a programme-level record, or a record for every entry of its running order.</summary>
    private async Task<bool> HasEndedAsync(string programmeId, CancellationToken cancellationToken)
    {
        IReadOnlyList<AsRunEntry> records = this._reader.RecordsOf(programmeId);
        if (records.Any(r => r.EntryIndex is null))
        {
            return true;
        }

        RunningOrder? order;
        try
        {
            order = await this._orders.ReadAsync(programmeId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // Playout gives an unreadable running order a programme-level record; until then the programme has not ended.
            return false;
        }

        return order?.Entries.All(e => records.Any(r => r.EntryIndex == e.Index)) == true;
    }

    private void Change(MuteState state)
    {
        Volatile.Write(ref this._state, state);
        Interlocked.Increment(ref this._changes);
    }

    /// <summary>Tries the pending sink unmute and file removal again; the caller holds the lock.</summary>
    private async Task RunPendingAsync(CancellationToken cancellationToken)
    {
        if (this._pendingUnmute && await this.SetSinkAsync(muted: false, cancellationToken).ConfigureAwait(false))
        {
            this._pendingUnmute = false;
        }

        if (this._pendingRemoval && this.TryRemove())
        {
            this._pendingRemoval = false;
        }
    }

    private async Task<bool> SetSinkAsync(bool muted, CancellationToken cancellationToken)
    {
        bool done = await this._player.SetSinkMuteAsync(muted, cancellationToken).ConfigureAwait(false);
        if (!done)
        {
            this._logger.LogError("The sink {Command} command failed.", muted ? "mute" : "unmute");
        }

        return done;
    }

    private async Task<bool> TryWriteAsync(MuteState state)
    {
        try
        {
            await this._store.WriteAsync(state, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogError("The mute file could not be written ({Failure}); mute is on but does not survive a restart.", ex.GetType().Name);
            return false;
        }
    }

    private bool TryRemove()
    {
        try
        {
            this._store.Remove();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogError("The mute file could not be removed ({Failure}); the removal is tried again.", ex.GetType().Name);
            return false;
        }
    }
}
