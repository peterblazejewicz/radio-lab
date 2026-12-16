// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace LabRadio.Tests.Support;

/// <summary>Waits in real time for background work that waits on no timer, such as a hosted service that writes a record.</summary>
internal static class Eventually
{
    /// <summary>The real time between two checks.</summary>
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(5);

    /// <summary>The real time after which the test fails, measured on a stopwatch (a delay can last longer than asked).</summary>
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(10);

    /// <summary>Checks <paramref name="condition"/> until it holds; fails the test when it does not hold within the limit.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    public static async Task HoldsAsync(Func<bool> condition)
    {
        long started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started) < s_limit)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(s_poll, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        Assert.True(condition(), $"The condition did not hold within {s_limit}.");
    }
}
