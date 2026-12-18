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
    /// <summary>The real time between two checks for a new timer or the end of the work.</summary>
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(5);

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
    /// <param name="cancellationToken">The token that ends the wait; the test's token when none is given.</param>
    /// <returns>A task that completes when the timer exists.</returns>
    public async Task WaitForTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken = default)
    {
        CancellationToken ending = cancellationToken.CanBeCanceled ? cancellationToken : TestContext.Current.CancellationToken;
        while (true)
        {
            lock (this._created)
            {
                if (this._created.Remove(dueTime))
                {
                    return;
                }
            }

            await this._signal.WaitAsync(ending).ConfigureAwait(false);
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

    /// <summary>
    /// Advances the clock by each timer's due time, in the order the timers were created, until <paramref name="work"/> ends. Use it
    /// only when the work under test is the one creator of timers and waits on nothing but them, so each step is lockstep.
    /// </summary>
    /// <param name="work">The work under test.</param>
    /// <param name="maxTimers">The most timers the work may create before the test fails.</param>
    /// <param name="ignore">A due time whose timers are taken but never advanced, such as a request timeout; null takes none.</param>
    /// <returns>The due times advanced, in order.</returns>
    public async Task<IReadOnlyList<TimeSpan>> AdvanceTimersUntilAsync(Task work, int maxTimers = 100, TimeSpan? ignore = null)
    {
        List<TimeSpan> taken = [];
        while (true)
        {
            TimeSpan? next = null;
            lock (this._created)
            {
                if (this._created.Count > 0)
                {
                    next = this._created[0];
                    this._created.RemoveAt(0);
                }
            }

            if (next is { } skipped && skipped == ignore)
            {
                continue;
            }

            if (next is { } due)
            {
                Assert.True(taken.Count < maxTimers, $"The work created more than {maxTimers} timers.");
                taken.Add(due);
                this.Advance(due);
                continue;
            }

            if (work.IsCompleted)
            {
                await work.ConfigureAwait(false);
                return taken;
            }

            // A poll, not a wait on the signal: a waiter left on the signal would take a release meant for the next timer wait.
            await Task.Delay(s_poll, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._signal.Dispose();
}
