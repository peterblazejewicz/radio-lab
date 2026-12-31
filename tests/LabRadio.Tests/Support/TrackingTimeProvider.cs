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

    /// <summary>The holds that wait for their timer, by due time; guarded by the lock on <see cref="_created"/>.</summary>
    private readonly Dictionary<TimeSpan, TimerHold> _holds = [];
    private readonly SemaphoreSlim _signal = new(0);
    private long _wallStepTicks;

    /// <summary>Reads the wall clock: the fake time plus every step made by <see cref="StepWallClock"/>.</summary>
    /// <returns>The wall-clock time.</returns>
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref this._wallStepTicks));

    /// <summary>Reads the monotonic clock, which ignores steps of the wall clock.</summary>
    /// <returns>The timestamp, in ticks of the fake time.</returns>
    public override long GetTimestamp() => base.GetUtcNow().Ticks;

    /// <summary>
    /// Steps the wall clock forward or backward, as a time sync does on a real system; the timestamp and the timers keep the fake
    /// time, so no timer fires or moves.
    /// </summary>
    /// <param name="step">The step; negative steps backward.</param>
    public void StepWallClock(TimeSpan step) => Interlocked.Add(ref this._wallStepTicks, step.Ticks);

    /// <inheritdoc/>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        TimerHold? hold;
        lock (this._created)
        {
            this._created.Add(dueTime);
            this._holds.Remove(dueTime, out hold);
        }

        this._signal.Release();
        hold?.Block();
        return timer;
    }

    /// <summary>
    /// Holds the code under test at the next timer with this due time: the timer is created and the timer waits see it, but the call
    /// that creates it does not return before the hold is released. The code under test runs on another thread than the test. Give the
    /// due time a value that no other timer has.
    /// </summary>
    /// <param name="dueTime">The due time of the timer.</param>
    /// <returns>The hold; declare it after the host under test, so that a failed test releases it before the host stops.</returns>
    public TimerHold HoldNextTimer(TimeSpan dueTime)
    {
        TimerHold hold = new(TestContext.Current.CancellationToken);
        lock (this._created)
        {
            this._holds.Add(dueTime, hold);
        }

        return hold;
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

    /// <summary>Whether a timer with this due time has been created that no wait has taken.</summary>
    /// <param name="dueTime">The due time.</param>
    /// <returns>True when there is one.</returns>
    public bool HasTimer(TimeSpan dueTime)
    {
        lock (this._created)
        {
            return this._created.Contains(dueTime);
        }
    }

    /// <summary>Waits until <paramref name="count"/> more timers are created, whatever their due times, and takes them in creation order.</summary>
    /// <param name="count">The number of timers.</param>
    /// <param name="cancellationToken">The token that ends the wait.</param>
    /// <returns>A task that completes when the timers exist.</returns>
    public async Task WaitForTimersAsync(int count, CancellationToken cancellationToken)
    {
        int taken = 0;
        while (taken < count)
        {
            lock (this._created)
            {
                if (this._created.Count > 0)
                {
                    this._created.RemoveAt(0);
                    taken++;
                    continue;
                }
            }

            await this._signal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits for the next created timer whose due time is not <paramref name="ignore"/>, in creation order, takes it and returns its due
    /// time; timers with the ignored due time before it, such as request timeouts, are taken and dropped. Fails when
    /// <paramref name="ending"/> completes first, as work that will create no more timers does.
    /// </summary>
    /// <param name="ignore">A due time whose timers are taken and dropped.</param>
    /// <param name="ending">The task of the work under test.</param>
    /// <returns>The due time of the timer.</returns>
    public async Task<TimeSpan> NextTimerAsync(TimeSpan ignore, Task ending)
    {
        while (true)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            lock (this._created)
            {
                while (this._created.Count > 0)
                {
                    TimeSpan due = this._created[0];
                    this._created.RemoveAt(0);
                    if (due != ignore)
                    {
                        return due;
                    }
                }
            }

            Assert.False(ending.IsCompleted, "The work ended before its next timer.");

            // A wait on the signal that the ending outran is cancelled, so it takes no release meant for a later wait.
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            Task signalled = this._signal.WaitAsync(stop.Token);
            if (await Task.WhenAny(signalled, ending).ConfigureAwait(false) != signalled)
            {
                await stop.CancelAsync().ConfigureAwait(false);
            }

            await signalled.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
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

    /// <summary>
    /// Advances the clock by each timer's due time, in the order the timers were created, until one that is due at <paramref name="end"/>:
    /// that one is taken and not advanced. Playout that has nothing to play sets such a timer, for the end of the block of now, rounded up
    /// to a millisecond.
    /// </summary>
    /// <param name="end">The instant.</param>
    /// <param name="work">The task of the work under test, which fails the test when it ends before that timer.</param>
    /// <returns>A task that completes when the timer exists.</returns>
    public async Task AdvanceTimersToAsync(DateTimeOffset end, Task work)
    {
        while (true)
        {
            TimeSpan due = await this.NextTimerAsync(Timeout.InfiniteTimeSpan, work).ConfigureAwait(false);
            DateTimeOffset at = this.GetUtcNow() + due;
            if ((at - end).Duration() < TimeSpan.FromMilliseconds(1))
            {
                return;
            }

            Assert.True(at < end, $"A timer is due at {at:O}, after {end:O}.");
            this.Advance(due);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._signal.Dispose();
}

/// <summary>A hold on one timer of a <see cref="TrackingTimeProvider"/>. Disposing it lets the blocked caller go on.</summary>
/// <param name="ending">The test's token, which also ends the block and the wait.</param>
internal sealed class TimerHold(CancellationToken ending) : IDisposable
{
    /// <summary>Completes off the thread that sets it, so the test never continues on the thread that is about to block.</summary>
    private readonly TaskCompletionSource _created = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new();

    /// <summary>Waits until the timer is created; its caller is blocked from then on.</summary>
    /// <returns>A task that completes when the timer exists.</returns>
    public Task WaitForTimerAsync() => this._created.Task.WaitAsync(ending);

    /// <summary>Signals that the timer is created, then blocks the calling thread until the release.</summary>
    public void Block()
    {
        this._created.TrySetResult();
        this._released.Task.Wait(ending);
    }

    /// <summary>Releases the caller, now or when it creates the timer.</summary>
    public void Dispose() => this._released.TrySetResult();
}
