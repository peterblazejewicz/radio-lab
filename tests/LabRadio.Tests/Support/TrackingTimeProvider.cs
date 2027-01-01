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

    /// <summary>The time between two touches of the file of the entry on air.</summary>
    private static readonly TimeSpan s_touchInterval = TimeSpan.FromSeconds(10);

    /// <summary>The timers that no wait has taken, in creation order; also those that have fired or ended.</summary>
    private readonly List<RunningTimer> _created = [];

    /// <summary>The timers for a touch; guarded by the lock on <see cref="_created"/>.</summary>
    private readonly List<RunningTimer> _touches = [];

    /// <summary>The holds that wait for their timer, by due time; guarded by the lock on <see cref="_created"/>.</summary>
    private readonly Dictionary<TimeSpan, TimerHold> _holds = [];
    private readonly SemaphoreSlim _signal = new(0);

    /// <summary>The timers that have neither fired nor ended; guarded by the lock on <see cref="_created"/>.</summary>
    private readonly List<RunningTimer> _running = [];

    /// <summary>The limit under which the present work runs, the innermost one.</summary>
    private readonly AsyncLocal<RunningTimer?> _limit = new();
    private readonly AsyncLocal<string?> _owner = new();
    private TaskCompletionSource _changed = NewChange();
    private long _wallStepTicks;
    private volatile bool _isEntryHeld;
    private Func<Task>? _wakeOf;

    /// <summary>
    /// Sets a value indicating whether the player of the test holds an entry on air. A timer of 10 s that is created then is the one for the next
    /// touch of its file, which runs beside the work under test: only a wait for that due time finds it, not one that goes from timer to timer.
    /// </summary>
    public bool IsEntryHeld
    {
        set => this._isEntryHeld = value;
    }

    /// <summary>Sets the name that every timer of the present work gets, and of the work that it starts.</summary>
    public string Owner
    {
        set => this._owner.Value = value;
    }

    /// <summary>
    /// Sets what gives the task that wakes the code under test before a wait of it is over. Each timer that a task can end keeps the one of
    /// the moment at which it is set.
    /// </summary>
    public Func<Task> WakeOf
    {
        set => this._wakeOf = value;
    }

    /// <summary>Gets the timers that have neither fired nor ended.</summary>
    public IReadOnlyList<RunningTimer> Running
    {
        get
        {
            lock (this._created)
            {
                return [.. this._running];
            }
        }
    }

    /// <summary>Gets a task that completes when a timer starts, fires or ends. Take it before the look at <see cref="Running"/>.</summary>
    public Task Changed => Volatile.Read(ref this._changed).Task;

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
        // Work sets a limit by a token source with a delay; every other timer is a wait.
        RunningTimer running = new(dueTime, this._owner.Value, state is CancellationTokenSource, this._limit.Value?.OrNextRunning());
        if (running.IsLimit)
        {
            // The work goes on under the limit until the asynchronous method that has set it ends.
            this._limit.Value = running;
        }
        else if (state is Task && state.GetType().IsGenericType)
        {
            // The state of a wait for a task with a due time; that of a plain delay has no type parameter.
            running.Wake = this._wakeOf?.Invoke();
        }

        ITimer timer = new FollowedTimer(this, running, base.CreateTimer(Fire, state, dueTime, period));
        this.Follow(running, dueTime);
        TimerHold? hold;
        lock (this._created)
        {
            (this._isEntryHeld && dueTime == s_touchInterval ? this._touches : this._created).Add(running);
            this._holds.Remove(dueTime, out hold);
        }

        this._signal.Release();
        hold?.Block();
        return timer;

        void Fire(object? value)
        {
            this.Follow(running, period == TimeSpan.Zero ? Timeout.InfiniteTimeSpan : period, hasFired: true);
            callback(value);
        }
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
                if (Take(this._created, dueTime) || Take(this._touches, dueTime))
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
            return this._created.Exists(t => t.DueTime == dueTime);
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
    public async Task<TimeSpan> NextTimerAsync(TimeSpan ignore, Task ending) =>
        (await this.TakeNextAsync(ignore, ending).ConfigureAwait(false)).DueTime;

    /// <summary>Takes the next created timer, waiting for it, and drops those with a due time to ignore.</summary>
    private async Task<RunningTimer> TakeNextAsync(TimeSpan ignore, Task ending)
    {
        while (true)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            lock (this._created)
            {
                while (this._created.Count > 0)
                {
                    RunningTimer timer = this._created[0];
                    this._created.RemoveAt(0);
                    if (timer.DueTime != ignore)
                    {
                        return timer;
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
    /// Advances the clock over the wait of playout for the last minute of a block, in which the sign-off airs. Call it once the clock stands
    /// still: after the gap of the last entry before the sign-off.
    /// </summary>
    /// <param name="blockEnd">The end of the block.</param>
    /// <returns>A task that completes when the clock has moved.</returns>
    public Task AdvanceToTheLastMinuteAsync(DateTimeOffset blockEnd) => this.AdvanceTimerAsync(this.UntilTheLastMinute(blockEnd));

    /// <summary>The due time of the timer with which playout waits now for the last minute of a block: whole milliseconds.</summary>
    /// <param name="blockEnd">The end of the block.</param>
    /// <returns>The due time.</returns>
    public TimeSpan UntilTheLastMinute(DateTimeOffset blockEnd) =>
        TimeSpan.FromMilliseconds(Math.Ceiling((blockEnd.AddSeconds(-60) - this.GetUtcNow()).TotalMilliseconds));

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
                    next = this._created[0].DueTime;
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
    /// Advances the clock to each timer, in the order the timers were created, until one that is due at <paramref name="end"/>: that one is
    /// taken and not advanced. Playout that has nothing to play sets such a timer, for the end of the block of now, rounded up to a
    /// millisecond. A timer that has fired or ended, as the limits of a preparation before this call, is dropped: nobody waits for it, and
    /// playout works while the clock moves.
    /// </summary>
    /// <param name="end">The instant.</param>
    /// <param name="work">The task of the work under test, which fails the test when it ends before that timer.</param>
    /// <returns>A task that completes when the timer exists.</returns>
    public async Task AdvanceTimersToAsync(DateTimeOffset end, Task work)
    {
        while (true)
        {
            if ((await this.TakeNextAsync(Timeout.InfiniteTimeSpan, work).ConfigureAwait(false)).DueAt is not { } dueAt)
            {
                continue;
            }

            TimeSpan due = TimeSpan.FromTicks(dueAt - this.GetTimestamp());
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

    private static TaskCompletionSource NewChange() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Takes the first timer with a due time out of a list.</summary>
    /// <returns>False when there is none.</returns>
    private static bool Take(List<RunningTimer> timers, TimeSpan dueTime)
    {
        int index = timers.FindIndex(t => t.DueTime == dueTime);
        if (index >= 0)
        {
            timers.RemoveAt(index);
        }

        return index >= 0;
    }

    /// <summary>
    /// Notes that a timer fires at a time, or that it does not fire again. It is noted after it is set, so that nobody moves the clock for a
    /// timer that is not there yet; when the clock moves all the same between the two, it is noted as due later than it is, never earlier. One
    /// that has fired meanwhile stays as it is.
    /// </summary>
    private void Follow(RunningTimer timer, TimeSpan dueTime, bool hasFired = false)
    {
        lock (this._created)
        {
            if (timer.HasFired && !hasFired)
            {
                return;
            }

            timer.HasFired |= hasFired;
            _ = this._running.Remove(timer);
            timer.DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : this.GetTimestamp() + dueTime.Ticks;
            if (timer.DueAt is not null)
            {
                this._running.Add(timer);
            }
        }

        Interlocked.Exchange(ref this._changed, NewChange()).TrySetResult();
    }

    /// <summary>A timer of the fake clock whose changes and end this provider notes.</summary>
    private sealed class FollowedTimer(TrackingTimeProvider time, RunningTimer running, ITimer timer) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            running.HasFired = false;
            bool isSet = timer.Change(dueTime, period);
            time.Follow(running, dueTime);
            return isSet;
        }

        public void Dispose()
        {
            timer.Dispose();
            time.Follow(running, Timeout.InfiniteTimeSpan, hasFired: true);
        }

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A timer of a <see cref="TrackingTimeProvider"/>.</summary>
/// <param name="dueTime">The due time with which it was created.</param>
/// <param name="owner">The name that the work that created it has; null for none.</param>
/// <param name="isLimit">Whether it ends work that takes too long; else work waits for it.</param>
/// <param name="within">The innermost limit under which it was created; null for none.</param>
internal sealed class RunningTimer(TimeSpan dueTime, string? owner, bool isLimit, RunningTimer? within)
{
    /// <summary>Gets the due time with which it was created.</summary>
    public TimeSpan DueTime => dueTime;

    /// <summary>Gets the name that the work that created it has; null for none.</summary>
    public string? Owner => owner;

    /// <summary>Gets a value indicating whether it ends work that takes too long; else work waits for it.</summary>
    public bool IsLimit => isLimit;

    /// <summary>Gets a value indicating whether it was created under no limit.</summary>
    public bool IsOutermost => within is null;

    /// <summary>Gets or sets the timestamp at which it fires; null when it does not.</summary>
    public long? DueAt { get; set; }

    /// <summary>Gets or sets the task that ends the wait for this timer when it completes; null when only the clock does.</summary>
    public Task? Wake { get; set; }

    /// <summary>Gets or sets a value indicating whether it has fired, or ended, since it was set.</summary>
    public bool HasFired { get; set; }

    /// <summary>Whether the work that waits for this timer, or that this limit ends, runs under a limit.</summary>
    /// <param name="limit">The limit.</param>
    /// <returns>True for the limit itself and for each one around this timer.</returns>
    public bool IsUnder(RunningTimer limit) => this == limit || within?.IsUnder(limit) == true;

    /// <summary>Gives this timer while it runs, else the innermost running one around it.</summary>
    /// <returns>The timer; null for none.</returns>
    public RunningTimer? OrNextRunning() => this.DueAt is not null ? this : within?.OrNextRunning();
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
