// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>Tests for the hold on a timer, which the tests of a killed run rely on to stop a step at its start.</summary>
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

    /// <summary>Creates and drops a timer on a thread of its own, so a hold never blocks the test itself.</summary>
    private static Task CreateTimerAsync(TrackingTimeProvider time, TimeSpan dueTime) =>
        Task.Run(() => time.CreateTimer(_ => { }, null, dueTime, Timeout.InfiniteTimeSpan).Dispose(), TestContext.Current.CancellationToken)
            .WaitAsync(TestContext.Current.CancellationToken);
}
