// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Fakes;

/// <summary>The scripted result of one play.</summary>
internal enum ScriptedResult
{
    /// <summary>The play ends after the lead-in and the audio: true.</summary>
    Played,

    /// <summary>The player fails at once (it cannot start or exits non-zero): false.</summary>
    Failed,

    /// <summary>The player hangs until its limit, lead-in + seconds + margin, and is ended there: false.</summary>
    Hang,

    /// <summary>The play ends exactly at its limit, lead-in + seconds + margin, and succeeds: true (the worst case that still plays).</summary>
    PlayedAtLimit,

    /// <summary>The player runs until the caller's token is cancelled (a stop), then returns false instead of throwing.</summary>
    FalseOnStop,

    /// <summary>
    /// The play starts, signals it, and waits for the test's release; then the clock moves by the rest of the lead-in and the audio and
    /// the play succeeds: true. A stop while it waits throws the cancellation, as a killed child does.
    /// </summary>
    Held,

    /// <summary>
    /// The play waits on the clock for the lead-in and the audio, so that other work can use the clock meanwhile, and succeeds: true. While
    /// the sink is gone (<see cref="ScriptedAudioPlayer.SinkGone"/>) it fails at once, and one on air then fails at the start of that time: false.
    /// </summary>
    Timed,
}

/// <summary>One play of the scripted player.</summary>
/// <param name="Path">The audio file.</param>
/// <param name="Seconds">The audio length.</param>
/// <param name="Volume">The linear volume.</param>
/// <param name="LeadIn">The lead-in played before the audio.</param>
/// <param name="StartedAt">The fake time of the call.</param>
/// <param name="EndedAt">The fake time at which the call returned.</param>
/// <param name="Result">The scripted result.</param>
internal sealed record ScriptedPlay(string Path, double Seconds, double Volume, TimeSpan LeadIn, DateTimeOffset StartedAt, DateTimeOffset EndedAt, ScriptedResult Result);

/// <summary>
/// A scripted <see cref="IAudioPlayer"/> on a fake clock: each play takes the next scripted result
/// (that of <see cref="Unscripted"/> when none is queued), records its arguments and advances the clock by the time it takes, so a test drives only the
/// timers of playout itself.
/// </summary>
/// <param name="time">The fake clock.</param>
/// <param name="margin">The play margin (<c>Playback:Margin</c>) of a hanging play.</param>
internal sealed class ScriptedAudioPlayer(FakeTimeProvider time, TimeSpan margin) : IAudioPlayer
{
    private readonly ConcurrentQueue<ScriptedResult> _script = new();
    private readonly ConcurrentQueue<ScriptedPlay> _plays = new();
    private readonly TaskCompletionSource _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _heldStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _heldRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the plays so far, in order.</summary>
    public IReadOnlyList<ScriptedPlay> Plays => [.. this._plays];

    /// <summary>Gets or sets the result of a play for which none is queued, by its audio file.</summary>
    public Func<string, ScriptedResult> Unscripted { get; set; } = _ => ScriptedResult.Played;

    /// <summary>Gets or sets the time in which the sink is gone for each <see cref="ScriptedResult.Timed"/> play; null for none.</summary>
    public (DateTimeOffset From, DateTimeOffset Until)? SinkGone { get; set; }

    /// <summary>Waits until the current <see cref="ScriptedResult.Held"/> play has started.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the play waits for its release.</returns>
    public Task WaitForHeldAsync(CancellationToken cancellationToken) => Volatile.Read(ref this._heldStarted).Task.WaitAsync(cancellationToken);

    /// <summary>Releases the waiting <see cref="ScriptedResult.Held"/> play; the next held play waits for a new release.</summary>
    public void ReleaseHeld()
    {
        TaskCompletionSource release = Interlocked.Exchange(ref this._heldRelease, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        Interlocked.Exchange(ref this._heldStarted, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        release.TrySetResult();
    }

    /// <summary>Queues the results of the next plays.</summary>
    /// <param name="results">The results, in order.</param>
    public void Script(params ScriptedResult[] results)
    {
        foreach (ScriptedResult result in results)
        {
            this._script.Enqueue(result);
        }
    }

    /// <summary>Waits until a <see cref="ScriptedResult.FalseOnStop"/> play has begun.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the play waits on its token.</returns>
    public Task WaitForBlockedAsync(CancellationToken cancellationToken) => this._blocked.Task.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public async Task<bool> PlayAsync(string audioPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset started = time.GetUtcNow();
        ScriptedResult result = this._script.TryDequeue(out ScriptedResult next) ? next : this.Unscripted(audioPath);
        TimeSpan played = leadIn + TimeSpan.FromSeconds(seconds);
        this.TellHeld(result is ScriptedResult.FalseOnStop or ScriptedResult.Held);
        switch (result)
        {
            case ScriptedResult.Played:
                time.Advance(played);
                break;
            case ScriptedResult.Timed:
                if (this.SinkGone is { } gone && started < gone.Until && gone.From < started + played)
                {
                    played = gone.From > started ? gone.From - started : TimeSpan.Zero;
                    result = ScriptedResult.Failed;
                }

                await Task.Delay(played, time, cancellationToken).ConfigureAwait(false);
                break;
            case ScriptedResult.Hang or ScriptedResult.PlayedAtLimit:
                time.Advance(played + margin);
                break;
            case ScriptedResult.FalseOnStop:
                this._blocked.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The stop ends the play; this player reports it as a failed play, not as a cancellation.
                }

                break;
            case ScriptedResult.Held:
                TaskCompletionSource release = Volatile.Read(ref this._heldRelease);
                Volatile.Read(ref this._heldStarted).TrySetResult();
                try
                {
                    await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    this.TellHeld(false);
                    throw;
                }

                TimeSpan rest = played - (time.GetUtcNow() - started);
                if (rest > TimeSpan.Zero)
                {
                    time.Advance(rest);
                }

                break;
        }

        this.TellHeld(false);
        this._plays.Enqueue(new ScriptedPlay(audioPath, seconds, volume, leadIn, started, time.GetUtcNow(), result));
        return result is ScriptedResult.Played or ScriptedResult.PlayedAtLimit or ScriptedResult.Held or ScriptedResult.Timed;
    }

    /// <summary>Tells a clock that tracks its timers whether an entry is held on air.</summary>
    private void TellHeld(bool isHeld)
    {
        if (time is TrackingTimeProvider tracking)
        {
            tracking.IsEntryHeld = isHeld;
        }
    }
}
