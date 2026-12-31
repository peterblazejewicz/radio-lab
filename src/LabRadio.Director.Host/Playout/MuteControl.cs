// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Playout;

/// <summary>The result of a <c>mute</c> or <c>unmute</c> call.</summary>
/// <param name="Outcome">The outcome; <see cref="MuteControl.SinkControlFailed"/> when the sink command failed and nothing changed.</param>
/// <param name="State">The mute state after the call.</param>
/// <param name="Saved">False when the state changed but the mute file could not be written or removed.</param>
internal sealed record MuteChange(string Outcome, MuteState State, bool Saved);

/// <summary>
/// The mute control of the room-speaker output: it mutes and unmutes the default audio sink and never changes playout. Mute belongs to
/// the broadcast day, or to the development run that is on at the <c>mute</c> call; it lasts over a change of block and a restart, and ends
/// at <c>unmute</c> or with that day or run. One lock guards the state and serialises every sink command. The mute file exists only while
/// mute is on. A failed sink unmute or file removal is tried again at each entry boundary and at each look of playout, with one error log
/// line per failure.
/// </summary>
[SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable", Justification = "The lock never creates its wait handle, so it holds nothing to release; disposing it would let queued work throw at shutdown.")]
internal sealed class MuteControl
{
    /// <summary>The outcome of a <c>mute</c> that turned mute on.</summary>
    public const string Muted = "muted";

    /// <summary>The outcome of a <c>mute</c> while mute is on.</summary>
    public const string AlreadyMuted = "already_muted";

    /// <summary>The outcome of a <c>mute</c> outside the broadcast day with no development run on.</summary>
    public const string NothingToMute = "nothing_to_mute";

    /// <summary>The outcome of an <c>unmute</c> that turned mute off.</summary>
    public const string Unmuted = "unmuted";

    /// <summary>The outcome of an <c>unmute</c> while mute is off.</summary>
    public const string NotMuted = "not_muted";

    /// <summary>The outcome of a <c>mute</c> or <c>unmute</c> whose sink command failed: nothing changed.</summary>
    public const string SinkControlFailed = "sink_control_failed";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly BroadcastControl _control;
    private readonly Timetable _timetable;
    private readonly ProgrammeClock _clock;
    private readonly IAudioPlayer _player;
    private readonly MuteStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<MuteControl> _logger;
    private MuteState _state = new(On: false, ProgrammeId: null, ChangedAt: null);
    private bool _pendingUnmute;
    private bool _pendingRemoval;

    /// <summary>Initializes a new instance of the <see cref="MuteControl"/> class.</summary>
    /// <param name="control">What may go on air: the development run that is on.</param>
    /// <param name="timetable">The blocks of a day: the end of the broadcast day.</param>
    /// <param name="clock">The programme clock.</param>
    /// <param name="player">The audio player, which runs the sink command.</param>
    /// <param name="store">The mute file.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public MuteControl(BroadcastControl control, Timetable timetable, ProgrammeClock clock, IAudioPlayer player, MuteStore store, TimeProvider time, ILogger<MuteControl> logger)
    {
        this._control = control;
        this._timetable = timetable;
        this._clock = clock;
        this._player = player;
        this._store = store;
        this._time = time;
        this._logger = logger;
    }

    /// <summary>Gets the mute state.</summary>
    public MuteState State => Volatile.Read(ref this._state);

    /// <summary>
    /// Gets the id of what a <c>mute</c> would belong to: the development run that is on, else the broadcast day until the end of its last
    /// block; null when there is nothing to mute.
    /// </summary>
    public string? ProgrammeToMute => this._control.DevelopmentRun?.Blocks[0].Id ?? this.BroadcastDay();

    /// <summary>
    /// Turns mute on for the development run that is on, else for the broadcast day: the sink mute, then the file. Mute already on, or
    /// nothing to mute, changes nothing and runs no command; a failed command changes nothing. Once started, the command runs to its end or
    /// its timeout, so the state always matches the sink. A mute whose day or run is over ends first.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token; it ends only the wait before the command.</param>
    /// <returns>The change.</returns>
    public async Task<MuteChange> MuteAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EndOverMuteAsync().ConfigureAwait(false);
            MuteState state = this._state;
            if (state.On)
            {
                return new MuteChange(AlreadyMuted, state, Saved: true);
            }

            if (this.ProgrammeToMute is not { } programmeId)
            {
                return new MuteChange(NothingToMute, state, Saved: true);
            }

            if (!await this.SetSinkAsync(muted: true, CancellationToken.None).ConfigureAwait(false))
            {
                return new MuteChange(SinkControlFailed, state, Saved: true);
            }

            MuteState on = new(On: true, programmeId, this._time.GetUtcNow());
            Volatile.Write(ref this._state, on);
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
    /// Turns mute off: the sink unmute, then the removal of the file; a failed removal is tried again later. Mute already off changes
    /// nothing and runs no command; a failed command changes nothing. Once started, the command runs to its end or its timeout, so the
    /// state always matches the sink. A mute whose day or run is over ends first, so the call finds it off.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token; it ends only the wait before the command.</param>
    /// <returns>The change.</returns>
    public async Task<MuteChange> UnmuteAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EndOverMuteAsync().ConfigureAwait(false);
            MuteState state = this._state;
            if (!state.On)
            {
                return new MuteChange(NotMuted, state, Saved: true);
            }

            if (!await this.SetSinkAsync(muted: false, CancellationToken.None).ConfigureAwait(false))
            {
                return new MuteChange(SinkControlFailed, state, Saved: true);
            }

            MuteState off = new(On: false, ProgrammeId: null, this._time.GetUtcNow());
            Volatile.Write(ref this._state, off);
            this._pendingRemoval = !this.TryRemove();
            return new MuteChange(Unmuted, off, !this._pendingRemoval);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Runs before each entry and each readiness probe: it ends a mute whose day or run is over, mutes the sink again while mute is on (a
    /// failure gives one error line and the entry plays), and tries a pending unmute or file removal again.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the sink commands have run.</returns>
    public async Task BeforeEntryAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.EndWhenOver();
            if (this._state.On)
            {
                await this.SetSinkAsync(muted: true, cancellationToken).ConfigureAwait(false);
            }

            await this.RunPendingAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Applies the mute file at start-up, before playout goes on: on for the broadcast day of now keeps mute on and mutes the sink;
    /// otherwise mute is off, a file is removed and the sink is unmuted. A failed command gives one error line and is tried again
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
            if (saved is { On: true, ProgrammeId: { } programmeId } && !this.IsOver(programmeId))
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

    /// <summary>
    /// Ends a mute whose broadcast day or development run is over, and tries a pending unmute or file removal again. A failure is logged
    /// and never leaves this call.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token; it ends only the wait before the commands.</param>
    /// <returns>A task that completes when the sink commands have run.</returns>
    public async Task EndWhenOverAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.EndWhenOver();
            await this.RunPendingAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError("The end of mute failed ({Failure}).", ex.GetType().Name);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>The id of the broadcast day of now: today until the end of its last block; null after that, and on a day without blocks.</summary>
    private string? BroadcastDay()
    {
        DateTimeOffset now = this._time.GetUtcNow();
        DateOnly today = this._clock.LocalDay(now);
        return this._timetable.BlocksOf(today) is [.., Block last] && now < last.End ? ProgrammeIds.Day(today) : null;
    }

    /// <summary>Whether what a mute belongs to is over: it is neither the development run that is on nor the broadcast day of now.</summary>
    private bool IsOver(string programmeId) => programmeId != this._control.DevelopmentRun?.Blocks[0].Id && programmeId != this.BroadcastDay();

    /// <summary>Turns off a mute whose day or run is over and leaves its commands pending; the caller holds the lock.</summary>
    /// <returns>True when it has turned mute off.</returns>
    private bool EndWhenOver()
    {
        if (this._state is not { On: true, ProgrammeId: { } programmeId } || !this.IsOver(programmeId))
        {
            return false;
        }

        Volatile.Write(ref this._state, new MuteState(On: false, ProgrammeId: null, this._time.GetUtcNow()));
        this._pendingUnmute = true;
        this._pendingRemoval = true;
        return true;
    }

    /// <summary>Ends a mute whose day or run is over, with its commands; the caller holds the lock.</summary>
    private async Task EndOverMuteAsync()
    {
        if (this.EndWhenOver())
        {
            await this.RunPendingAsync(CancellationToken.None).ConfigureAwait(false);
        }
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
