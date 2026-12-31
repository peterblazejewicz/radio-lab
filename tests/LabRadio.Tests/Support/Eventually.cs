// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>
/// Waits for background work that waits on no timer, such as a hosted service that writes a record. The wait has no real-time
/// limit: it ends when the condition holds or when the test's cancellation token is cancelled.
/// </summary>
internal static class Eventually
{
    /// <summary>The real time between two checks.</summary>
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(5);

    /// <summary>Checks <paramref name="condition"/> until it holds.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    public static Task HoldsAsync(Func<bool> condition) => HoldsAsync(() => Task.FromResult(condition()));

    /// <summary>Checks <paramref name="condition"/> until it holds.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    public static async Task HoldsAsync(Func<Task<bool>> condition)
    {
        while (!await condition().ConfigureAwait(false))
        {
            await Task.Delay(s_poll, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
