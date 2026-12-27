// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Display;

/// <summary>
/// Reads the pair pool once in the background when the host starts. The first read of a process is slow, because its code is not compiled
/// yet; after this one a display request does not meet it. The start does not wait for the read, and nothing is logged.
/// </summary>
/// <param name="findPair">Reads a pair of the pool by its id.</param>
internal sealed class PairPoolWarmUp(Func<string, PairRecord?> findPair) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // No pair has an empty id, so the whole file is read.
        Task read = Task.Run(() => findPair(string.Empty), CancellationToken.None);

        // An exception that leaves this method would stop the host. A display request meets the same failure and logs it.
        await read.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
