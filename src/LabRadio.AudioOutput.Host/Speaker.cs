// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.AudioOutput.Host;

/// <summary>
/// The room speaker: its mute and its level. Calls run one after another, and each has one time limit for its wait and all its commands.
/// A change goes to the sink first and then to the state file. A look every 2 s finds a device that comes back, gives it the mute and the
/// level of the file, ends a mute whose time has passed, and writes a file that could not be written before. What another program changes at
/// the sink stays.
/// </summary>
/// <param name="sink">The commands of the sink.</param>
/// <param name="store">The state file.</param>
/// <param name="settings">The settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger of the changes.</param>
internal sealed class Speaker(SinkCommands sink, SpeakerStore store, IOptions<AudioOutputSettings> settings, TimeProvider time, ILogger<Speaker> logger) : BackgroundService
{
    /// <summary>The highest level in per cent.</summary>
    public const int MaxLevel = 100;

    /// <summary>The error of a call without the device, or with another default sink.</summary>
    public const string NotConnected = "device_not_connected";

    /// <summary>The error of a call whose command was refused, or which did not end within its time limit.</summary>
    public const string CommandFailed = "command_failed";

    private const string UnmuteTimeChange = "unmute_time";
    private const string RestoreChange = "restore";
    private const string FailedLine = "Speaker change {Change}: {Error}.";

    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private volatile SpeakerState _state = new(Level: null, Muted: false, Connected: false);
    private SavedSpeaker? _saved;
    private bool _isFileRead;

    /// <summary>Whether the sink has had the values of the file since it was last away; from then on another program may change it.</summary>
    private bool _isRestored;

    /// <summary>Whether the failure of a look has its log line; the looks after it try the same again.</summary>
    private bool _isFailureLogged;

    /// <summary>Gets the state after the last look or change; reading it waits for no call.</summary>
    public SpeakerState State => this._state;

    /// <summary>Mutes the speaker. A repeated mute keeps the time of the first one.</summary>
    /// <param name="cancellationToken">The token of the caller, which ends only the wait for an earlier call.</param>
    /// <returns>The state after the change, or the error.</returns>
    public Task<(SpeakerState? State, string? Error)> MuteAsync(CancellationToken cancellationToken) =>
        this.RunAsync(SpeakerState.MuteTool, muted: true, level: null, cancellationToken);

    /// <summary>Unmutes the speaker.</summary>
    /// <param name="cancellationToken">The token of the caller, which ends only the wait for an earlier call.</param>
    /// <returns>The state after the change, or the error.</returns>
    public Task<(SpeakerState? State, string? Error)> UnmuteAsync(CancellationToken cancellationToken) =>
        this.RunAsync(SpeakerState.UnmuteTool, muted: false, level: null, cancellationToken);

    /// <summary>Sets the level; the mute stays.</summary>
    /// <param name="level">The level in per cent (0 to 100).</param>
    /// <param name="cancellationToken">The token of the caller, which ends only the wait for an earlier call.</param>
    /// <returns>The state after the change, or the error.</returns>
    public Task<(SpeakerState? State, string? Error)> SetLevelAsync(int level, CancellationToken cancellationToken) =>
        this.RunAsync(SpeakerTools.SetLevelTool, muted: null, level, cancellationToken);

    /// <summary>Looks at the sink once and makes up what is due: the values of the file for a device that is back, and the end of a mute.</summary>
    /// <param name="cancellationToken">The token that ends the wait for an earlier call.</param>
    /// <returns>A task that completes after the look.</returns>
    public Task LookAsync(CancellationToken cancellationToken) => this.RunAsync(tool: null, muted: null, level: null, cancellationToken);

    /// <inheritdoc/>
    public override void Dispose()
    {
        this._turn.Dispose();
        base.Dispose();
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(s_lookInterval, time);
        do
        {
            await this.LookAsync(stoppingToken).ConfigureAwait(false);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private static SpeakerState StateOf(SinkReading reading) => new(Math.Min(reading.Level, MaxLevel), reading.Muted, Connected: true);

    /// <summary>Waits for the turn and runs a tool or, without one, a look, within one time limit.</summary>
    private async Task<(SpeakerState? State, string? Error)> RunAsync(string? tool, bool? muted, int? level, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(settings.Value.CallTimeout, time);
        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            await this._turn.WaitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            return this.Failed(tool, CommandFailed);
        }

        try
        {
            // Not the token of the caller: a call that ends between the sink and the file would part them.
            return await this.ChangeAsync(tool, muted, level, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The killed command may still have changed the sink: the next look gives it the values of the file again.
            this._isRestored = false;
            if (tool is null)
            {
                this.SetNotConnected();
            }

            return this.Failed(tool, CommandFailed);
        }
        finally
        {
            this._turn.Release();
        }
    }

    private async Task<(SpeakerState? State, string? Error)> ChangeAsync(string? tool, bool? muted, int? level, CancellationToken cancellationToken)
    {
        if (!this._isFileRead)
        {
            this._saved = await store.ReadAsync().ConfigureAwait(false);
            this._isFileRead = true;
            this._state = this._state with { Muted = this._saved?.MutedAt is not null };
        }

        if (store.IsBehind)
        {
            // Before the look at the sink: what the file lacks is made already, so it does not wait for the device.
            await store.WriteAsync(this._saved!).ConfigureAwait(false);
        }

        if (await sink.ReadAsync(cancellationToken).ConfigureAwait(false) is not { } reading)
        {
            this.SetNotConnected();
            return this.Failed(tool, NotConnected);
        }

        if (!this._state.Connected)
        {
            logger.LogInformation("The speaker is connected.");
        }

        this._state = StateOf(reading);
        DateTimeOffset now = time.GetUtcNow();

        // Without a usable file the sink stays as it is, and a mute that is on counts from now, so it has an end too.
        SavedSpeaker saved = this._saved ?? new SavedSpeaker(reading.Muted ? now : null, Level: null);
        SinkReading target = this._isRestored ? reading : reading with { Level = saved.Level ?? reading.Level, Muted = saved.MutedAt is not null };
        bool isUnmuteTime = saved.MutedAt is { } mutedAt && now >= this.NextUnmuteTime(mutedAt);
        if (isUnmuteTime)
        {
            saved = saved with { MutedAt = null };
            target = target with { Muted = false };
        }

        if (muted is { } newMuted)
        {
            saved = saved with { MutedAt = newMuted ? saved.MutedAt ?? now : null };
            target = target with { Muted = newMuted };
        }

        if (level is { } newLevel)
        {
            saved = saved with { Level = newLevel };
            target = target with { Level = newLevel };
        }

        if (!await this.ApplyAsync(reading, target, cancellationToken).ConfigureAwait(false))
        {
            if (tool is null && !this._isFailureLogged)
            {
                this._isFailureLogged = true;
                logger.LogError(FailedLine, isUnmuteTime ? UnmuteTimeChange : RestoreChange, CommandFailed);
            }

            return this.Failed(tool, CommandFailed);
        }

        this._isRestored = true;
        this._isFailureLogged = false;
        this._state = StateOf(target);
        bool isSinkChanged = target != reading;
        bool isFileChanged = saved != this._saved;
        if (isFileChanged)
        {
            this._saved = saved;
            await store.WriteAsync(saved).ConfigureAwait(false);
        }

        if (isUnmuteTime)
        {
            this.LogDone(UnmuteTimeChange);
        }
        else if (tool is null && isSinkChanged)
        {
            this.LogDone(RestoreChange);
        }

        if (tool is not null && (isSinkChanged || isFileChanged))
        {
            this.LogDone(tool);
        }

        return (this._state, null);
    }

    /// <summary>Runs the commands for what differs, the level before the mute, so an unmute does not sound at the old level.</summary>
    private async Task<bool> ApplyAsync(SinkReading reading, SinkReading target, CancellationToken cancellationToken) =>
        (target.Level == reading.Level || await sink.SetLevelAsync(reading.Id, target.Level, cancellationToken).ConfigureAwait(false))
        && (target.Muted == reading.Muted || await sink.SetMuteAsync(reading.Id, target.Muted, cancellationToken).ConfigureAwait(false));

    /// <summary>The first time of the unmute after a mute; one at the very time of the unmute lasts until the next day.</summary>
    private DateTimeOffset NextUnmuteTime(DateTimeOffset mutedAt)
    {
        (TimeZoneInfo zone, TimeOnly unmuteTime) = (settings.Value.TimeZone, settings.Value.UnmuteTime);
        DateOnly day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(mutedAt, zone).DateTime);
        DateTimeOffset sameDay = ZoneTime.ToUtc(zone, day, unmuteTime);
        return sameDay > mutedAt ? sameDay : ZoneTime.ToUtc(zone, day.AddDays(1), unmuteTime);
    }

    private void SetNotConnected()
    {
        this._isRestored = false;
        if (this._state.Connected)
        {
            this._state = this._state with { Connected = false };
            logger.LogWarning("The speaker is not connected.");
        }
    }

    private (SpeakerState? State, string? Error) Failed(string? tool, string error)
    {
        if (tool is not null)
        {
            logger.LogError(FailedLine, tool, error);
        }

        return (null, error);
    }

    private void LogDone(string change)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Speaker change {Change}: done.", change);
        }
    }
}
