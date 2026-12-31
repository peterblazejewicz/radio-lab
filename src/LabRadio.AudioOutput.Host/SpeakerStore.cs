// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.AudioOutput.Host;

/// <summary>What a restart of the agent and a return of the device must not change.</summary>
/// <param name="MutedAt">The time of the mute; null when the speaker is not muted.</param>
/// <param name="Level">The level in per cent (0 to 100) that was set last; null when none was.</param>
internal sealed record SavedSpeaker(DateTimeOffset? MutedAt, int? Level);

/// <summary>Reads and writes the state file of the agent.</summary>
/// <param name="settings">The settings, for the state folder.</param>
/// <param name="logger">The logger of a file that cannot be used.</param>
internal sealed class SpeakerStore(IOptions<AudioOutputSettings> settings, ILogger<SpeakerStore> logger)
{
    /// <summary>Gets a value indicating whether the last write failed, so that the file has older values than the speaker.</summary>
    public bool IsBehind { get; private set; }

    private string FilePath => Path.Combine(settings.Value.StateFolder, "audio-output.json");

    /// <summary>Reads the state file. One that cannot be read, or whose level is out of range, gives one error line and counts as none.</summary>
    /// <returns>The saved values; null when there is no usable file.</returns>
    public async Task<SavedSpeaker?> ReadAsync()
    {
        try
        {
            SavedSpeaker? saved = await AtomicFile.ReadJsonAsync<SavedSpeaker>(this.FilePath, CancellationToken.None).ConfigureAwait(false);
            return saved?.Level is < 0 or > Speaker.MaxLevel ? throw new JsonException("The level is out of range.") : saved;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("The state file of the speaker cannot be used ({Failure}); the speaker stays as it is.", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Writes the state file atomically. The first failure gives one error line, those after it none until a write works: the change of the
    /// speaker is made and stays.
    /// </summary>
    /// <param name="saved">The values.</param>
    /// <returns>A task that completes when the file is in place or has failed.</returns>
    public async Task WriteAsync(SavedSpeaker saved)
    {
        try
        {
            await AtomicFile.WriteJsonAsync(this.FilePath, saved, CancellationToken.None).ConfigureAwait(false);
            this.IsBehind = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!this.IsBehind)
            {
                logger.LogError("The state file of the speaker could not be written ({Failure}); a restart does not know the last change until a later look writes it.", ex.GetType().Name);
            }

            this.IsBehind = true;
        }
    }
}
