// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Programme;

namespace LabRadio.Tests.Support;

/// <summary>
/// Tests for the hold on a timer, which the tests of a killed run rely on to stop a step at its start, and for the steps of the clock from
/// timer to timer.
/// </summary>
public sealed class TrackingTimeProviderTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_held = TimeSpan.FromSeconds(77);
    private static readonly TimeSpan s_other = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The held timer exists and the timer waits see it: it fires when the clock reaches it. Its creator stays blocked, also after
    /// that, and goes on when the hold is released.
    /// </summary>
    [Fact]
    public async Task HoldNextTimer_TimerOfThatDueTime_BlocksItsCreatorUntilReleasedAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_start);
        using TimerHold hold = time.HoldNextTimer(s_held);
        bool fired = false;
        Thread? thread = null;

        // Act
        Task creator = Task.Factory.StartNew(
            () =>
            {
                thread = Thread.CurrentThread;
                time.CreateTimer(_ => fired = true, null, s_held, Timeout.InfiniteTimeSpan).Dispose();
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        await hold.WaitForTimerAsync();
        await time.AdvanceTimerAsync(s_held);

        // The thread either waits in the hold or runs to its end; both states are final, so no real time decides which one is seen.
        await Eventually.HoldsAsync(() => creator.IsCompleted || thread!.ThreadState.HasFlag(ThreadState.WaitSleepJoin));
        bool endedWhileHeld = creator.IsCompleted;
        bool firedWhileHeld = fired;
        hold.Dispose();
        await creator.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(endedWhileHeld);
        Assert.True(firedWhileHeld);
    }

    /// <summary>A hold takes one timer of its due time: a timer of another due time and a later timer of the same one block nobody.</summary>
    [Fact]
    public async Task HoldNextTimer_OtherTimers_AreNotHeldAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_start);
        using TimerHold hold = time.HoldNextTimer(s_held);

        // Act
        await CreateTimerAsync(time, s_other);
        Task held = CreateTimerAsync(time, s_held);
        await hold.WaitForTimerAsync();
        await CreateTimerAsync(time, s_held);
        hold.Dispose();
        await held.ConfigureAwait(true);

        // Assert
        await time.WaitForTimersAsync(3, TestContext.Current.CancellationToken);
    }

    /// <summary>The wait for a change of the broadcast keeps the task that wakes it; a plain delay and a limit keep none.</summary>
    [Fact]
    public async Task Running_WaitForAChangeDelayAndLimit_OnlyTheWaitKeepsItsWakeAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_start);
        using BroadcastControl control = TestSettings.CreateBroadcastControl(Path.GetTempPath(), time);
        time.WakeOf = () => control.Changed;
        Task changed = control.Changed;

        // Act
        Task wait = control.WaitAsync(changed, s_start.AddMinutes(1), TestContext.Current.CancellationToken);
        Task delay = Task.Delay(s_held, time, TestContext.Current.CancellationToken);
        using CancellationTokenSource limit = new(s_held, time);
        Task?[] wakes = [.. time.Running.Select(t => t.Wake)];
        control.Signal();
        await wait.ConfigureAwait(true);

        // The wait is over before its timer ends.
        await Eventually.HoldsAsync(() => time.Running.Count == 2);

        // Assert
        Assert.Equal([changed, null, null], wakes);
        Assert.True(changed.IsCompleted);
        Assert.Equal([null, null], time.Running.Select(t => t.Wake));
        Assert.False(delay.IsCompleted);
    }

    /// <summary>
    /// The clock goes to a timer that somebody waits for, and stands still for one that has ended and for one that has fired: a wait that a
    /// step before has left behind must not move it.
    /// </summary>
    [Fact]
    public async Task AdvanceTimersToAsync_TimerHasEndedOrFired_DoesNotMoveTheClockForItAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_start);
        using ITimer fired = time.CreateTimer(_ => { }, null, s_other, Timeout.InfiniteTimeSpan);
        time.Advance(s_other);
        await CreateTimerAsync(time, s_held);
        using ITimer wait = time.CreateTimer(_ => { }, null, s_other, Timeout.InfiniteTimeSpan);
        using ITimer last = time.CreateTimer(_ => { }, null, s_held, Timeout.InfiniteTimeSpan);

        // Act
        await time.AdvanceTimersToAsync(s_start + s_other + s_held, Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(s_start + s_other + s_other, time.GetUtcNow());
    }

    /// <summary>Creates and drops a timer on a thread of its own, so a hold never blocks the test itself.</summary>
    private static Task CreateTimerAsync(TrackingTimeProvider time, TimeSpan dueTime) =>
        Task.Run(() => time.CreateTimer(_ => { }, null, dueTime, Timeout.InfiniteTimeSpan).Dispose(), TestContext.Current.CancellationToken)
            .WaitAsync(TestContext.Current.CancellationToken);
}
