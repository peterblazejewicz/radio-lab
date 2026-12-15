// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>Advances a <see cref="FakeTimeProvider"/> step by step until a condition holds, under a fake-time bound (research.md R30).</summary>
internal static class ClockPump
{
    /// <summary>The real time given to background work after each step.</summary>
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// Advances the clock by <paramref name="step"/> until <paramref name="condition"/> holds; fails the test when the
    /// clock has moved by <paramref name="limit"/> and the condition still does not hold.
    /// </summary>
    /// <param name="time">The fake clock.</param>
    /// <param name="condition">The condition, checked before each step and after the last one.</param>
    /// <param name="step">The fake time of one step.</param>
    /// <param name="limit">The most fake time the pump may advance.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    public static async Task AdvanceUntilAsync(FakeTimeProvider time, Func<bool> condition, TimeSpan step, TimeSpan limit)
    {
        TimeSpan advanced = TimeSpan.Zero;
        while (true)
        {
            // Background work woken by the last step may still be running: give it real time before deciding.
            await Task.Delay(s_settle, TestContext.Current.CancellationToken).ConfigureAwait(false);
            if (condition())
            {
                return;
            }

            if (advanced >= limit)
            {
                Assert.Fail($"The condition did not hold within {limit} of fake time.");
            }

            time.Advance(step);
            advanced += step;
        }
    }
}
