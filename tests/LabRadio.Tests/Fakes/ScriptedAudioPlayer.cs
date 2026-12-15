// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Playout;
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
/// A scripted <see cref="IAudioPlayer"/> on a fake clock (research.md R21 step 8, R30): each play takes the next scripted result
/// (played when none is queued), records its arguments and advances the clock by the time it takes, so a test drives only the
/// timers of playout itself.
/// </summary>
/// <param name="time">The fake clock.</param>
/// <param name="margin">The play margin (<c>Playback:Margin</c>) of a hanging play.</param>
internal sealed class ScriptedAudioPlayer(FakeTimeProvider time, TimeSpan margin) : IAudioPlayer
{
    private readonly ConcurrentQueue<ScriptedResult> _script = new();
    private readonly ConcurrentQueue<ScriptedPlay> _plays = new();
    private readonly TaskCompletionSource _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the plays so far, in order.</summary>
    public IReadOnlyList<ScriptedPlay> Plays => [.. this._plays];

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
    public async Task<bool> PlayAsync(string wavPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset started = time.GetUtcNow();
        ScriptedResult result = this._script.TryDequeue(out ScriptedResult next) ? next : ScriptedResult.Played;
        TimeSpan played = leadIn + TimeSpan.FromSeconds(seconds);
        switch (result)
        {
            case ScriptedResult.Played:
                time.Advance(played);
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
        }

        this._plays.Enqueue(new ScriptedPlay(wavPath, seconds, volume, leadIn, started, time.GetUtcNow(), result));
        return result is ScriptedResult.Played or ScriptedResult.PlayedAtLimit;
    }
}
