// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.News;

/// <summary>One stored rendering of a continuity text.</summary>
/// <param name="Id">The audio id.</param>
/// <param name="Seconds">The audio length.</param>
internal sealed record PhraseEntry(string Id, double Seconds);

/// <summary>
/// The phrase index <c>phrases/index.json</c>: continuity text → audio id and length. It is updated after
/// every continuity <c>speak</c> whose WAV is stored; a lookup counts only when <c>audio/&lt;id&gt;.wav</c> exists and validates. One
/// lock covers an update from its read to its write, so no entry is lost, and each lookup, because an open reader can make the write fail.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="speech">The speech files; a lookup that finds a text uses its file.</param>
/// <param name="logger">The logger of an unreadable index.</param>
internal sealed class PhraseIndex(StateRootPaths paths, SpeechFiles speech, ILogger<PhraseIndex> logger) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>Finds the stored rendering of a text whose WAV is present and valid.</summary>
    /// <param name="text">The continuity text.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The entry, or null.</returns>
    public async Task<PhraseEntry?> LookupAsync(string text, CancellationToken cancellationToken) =>
        (await this.ReadLookupAsync(cancellationToken).ConfigureAwait(false))(text);

    /// <summary>Reads the index once, for a caller that looks up many texts.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>Finds, in the index as it was read, the stored rendering of a text whose WAV is present and valid now; else null.</returns>
    public async Task<Func<string, PhraseEntry?>> ReadLookupAsync(CancellationToken cancellationToken)
    {
        IndexFile? index;
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            index = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }

        return text => index is not null && index.Phrases.TryGetValue(text, out PhraseEntry? entry) && speech.Use(entry.Id) is not null
            ? entry
            : null;
    }

    /// <summary>Gets the audio ids that the index has for some texts, with no look at the files.</summary>
    /// <param name="texts">The continuity texts.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The audio ids; none for a text that is not in the index.</returns>
    /// <exception cref="JsonException">The index is there and cannot be read.</exception>
    public async Task<IReadOnlyList<string>> AudioIdsOfAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IndexFile? index = await AtomicFile.ReadJsonAsync<IndexFile>(paths.PhraseIndex, cancellationToken).ConfigureAwait(false);
            return [.. texts.Select(text => index?.Phrases.GetValueOrDefault(text)?.Id).OfType<string>()];
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Stores the rendering of a text, atomically.</summary>
    /// <param name="text">The continuity text.</param>
    /// <param name="id">The audio id.</param>
    /// <param name="seconds">The audio length.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public async Task UpdateAsync(string text, string id, double seconds, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IndexFile? index = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<string, PhraseEntry> phrases = new(index?.Phrases ?? [], StringComparer.Ordinal)
            {
                [text] = new PhraseEntry(id, seconds),
            };
            await AtomicFile.WriteJsonAsync(paths.PhraseIndex, new IndexFile(phrases), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Reads the index; an unreadable or incomplete index counts as none, so lookups miss and the next update writes a new one. The caller holds the lock.</summary>
    private async Task<IndexFile?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await AtomicFile.ReadJsonAsync<IndexFile>(paths.PhraseIndex, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            logger.LogWarning("Phrase index not readable; it counts as empty and the next update replaces it.");
            return null;
        }
    }

    /// <summary>The file shape: <c>{"phrases":{"&lt;text&gt;":{"id":...,"seconds":...}}}</c>.</summary>
    /// <param name="Phrases">The entries by text.</param>
    internal sealed record IndexFile(Dictionary<string, PhraseEntry> Phrases);
}
