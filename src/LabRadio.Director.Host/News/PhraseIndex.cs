// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.News;

/// <summary>One stored rendering of a continuity text (data-model.md <c>PhraseIndex</c>).</summary>
/// <param name="Id">The audio id.</param>
/// <param name="Seconds">The audio length.</param>
internal sealed record PhraseEntry(string Id, double Seconds);

/// <summary>
/// The phrase index <c>phrases/index.json</c> (FR-020, research.md R19): continuity text → audio id and length. It is updated after
/// every continuity <c>speak</c> whose WAV is stored; a lookup counts only when <c>audio/&lt;id&gt;.wav</c> exists and validates.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of an unreadable index.</param>
internal sealed class PhraseIndex(StateRootPaths paths, ILogger<PhraseIndex> logger)
{
    private const string WavExtension = ".wav";

    /// <summary>Finds the stored rendering of a text whose WAV is present and valid.</summary>
    /// <param name="text">The continuity text.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The entry, or null.</returns>
    public async Task<PhraseEntry?> LookupAsync(string text, CancellationToken cancellationToken)
    {
        IndexFile? index = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (index is null || !index.Phrases.TryGetValue(text, out PhraseEntry? entry) || !SpeechEnvelopeCodec.IsValidId(entry.Id))
        {
            return null;
        }

        string wav = Path.Combine(paths.Audio, entry.Id + WavExtension);
        return File.Exists(wav) && AudioDownloader.HasValidRiffSize(wav) ? entry : null;
    }

    /// <summary>Stores the rendering of a text, atomically.</summary>
    /// <param name="text">The continuity text.</param>
    /// <param name="id">The audio id.</param>
    /// <param name="seconds">The audio length.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public async Task UpdateAsync(string text, string id, double seconds, CancellationToken cancellationToken)
    {
        IndexFile? index = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, PhraseEntry> phrases = new(index?.Phrases ?? [], StringComparer.Ordinal)
        {
            [text] = new PhraseEntry(id, seconds),
        };
        await AtomicFile.WriteJsonAsync(paths.PhraseIndex, new IndexFile(phrases), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the index; an unreadable or incomplete index counts as none, so lookups miss and the next update writes a new one.</summary>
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
