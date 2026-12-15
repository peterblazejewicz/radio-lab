// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that reports each timer it creates, so a test advances the clock only after the code under test
/// waits on it. A request seen by a fake server does not show that its caller has started the next delay; a created timer does.
/// </summary>
/// <param name="start">The start time.</param>
internal sealed class TrackingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start), IDisposable
{
    private readonly List<TimeSpan> _created = [];
    private readonly SemaphoreSlim _signal = new(0);

    /// <inheritdoc/>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        lock (this._created)
        {
            this._created.Add(dueTime);
        }

        this._signal.Release();
        return timer;
    }

    /// <summary>Waits until a timer with this due time is created, and takes it, so the next call waits for the next such timer.</summary>
    /// <param name="dueTime">The due time of the timer (a <c>Task.Delay</c> or a <c>CancellationTokenSource</c> delay).</param>
    /// <returns>A task that completes when the timer exists.</returns>
    public async Task WaitForTimerAsync(TimeSpan dueTime)
    {
        while (true)
        {
            lock (this._created)
            {
                if (this._created.Remove(dueTime))
                {
                    return;
                }
            }

            await this._signal.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Takes the next timer with <paramref name="dueTime"/>, then advances the clock by it.</summary>
    /// <param name="dueTime">The due time.</param>
    /// <returns>A task that completes after the advance.</returns>
    public async Task AdvanceTimerAsync(TimeSpan dueTime)
    {
        await this.WaitForTimerAsync(dueTime).ConfigureAwait(false);
        this.Advance(dueTime);
    }

    /// <inheritdoc/>
    public void Dispose() => this._signal.Dispose();
}
