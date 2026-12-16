// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// Advances a <see cref="FakeTimeProvider"/> step by step until a condition holds. The pump sets no limit of its own: it ends when
/// the condition holds or when the test's cancellation token is cancelled.
/// </summary>
internal static class ClockPump
{
    /// <summary>The real time given to background work after each step.</summary>
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(5);

    /// <summary>Advances the clock by <paramref name="step"/> until <paramref name="condition"/> holds.</summary>
    /// <param name="time">The fake clock.</param>
    /// <param name="condition">The condition, checked before each step.</param>
    /// <param name="step">The fake time of one step.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    public static async Task AdvanceUntilAsync(FakeTimeProvider time, Func<bool> condition, TimeSpan step)
    {
        while (true)
        {
            // Background work woken by the last step may still be running: give it real time before deciding.
            await Task.Delay(s_settle, TestContext.Current.CancellationToken).ConfigureAwait(false);
            if (condition())
            {
                return;
            }

            time.Advance(step);
        }
    }
}
