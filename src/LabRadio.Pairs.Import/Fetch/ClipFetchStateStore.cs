// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Storage;

namespace LabRadio.Pairs.Import.Fetch;

/// <summary>Reads and writes <c>import/fetch/&lt;clip-host&gt;.json</c>, atomically.</summary>
/// <param name="paths">The import state root layout.</param>
/// <param name="host">The clip host, lower case.</param>
internal sealed class ClipFetchStateStore(ImportPaths paths, string host)
{
    private const string Extension = ".json";

    private readonly string _path = Path.Combine(paths.Fetch, host + Extension);

    /// <summary>Reads the state; a missing file is a fresh state with no wait.</summary>
    /// <param name="now">The current time, the first request time of a fresh state.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The state.</returns>
    /// <exception cref="System.Text.Json.JsonException">The file does not hold a complete state.</exception>
    public async Task<ClipFetchState> ReadAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await AtomicFile.ReadJsonAsync<ClipFetchState>(this._path, cancellationToken).ConfigureAwait(false)
            ?? new ClipFetchState(host, StopReason: null, now, BackoffUntil: null, Backoff: 0);

    /// <summary>Writes the state.</summary>
    /// <param name="state">The state.</param>
    /// <returns>A task that completes when the file is renamed into place.</returns>
    public Task WriteAsync(ClipFetchState state) => AtomicFile.WriteJsonAsync(this._path, state, CancellationToken.None);
}
