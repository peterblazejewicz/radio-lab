// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>The mute state: on for a broadcast day or a development run, or off.</summary>
/// <param name="On">Whether mute is on.</param>
/// <param name="ProgrammeId">The id of the broadcast day or the development run that mute belongs to; null when off.</param>
/// <param name="ChangedAt">The time of the last change; null when it has not changed since start-up and no mute file exists.</param>
internal sealed record MuteState(bool On, string? ProgrammeId, DateTimeOffset? ChangedAt);

/// <summary>Reads, writes and removes the mute file of the state root, which exists only while mute is on.</summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="logger">The logger of a file that cannot be used.</param>
internal sealed class MuteStore(StateRootPaths paths, ILogger<MuteStore> logger)
{
    /// <summary>The state of a mute file that cannot be used: off, with no change time.</summary>
    private static readonly MuteState s_unusable = new(On: false, ProgrammeId: null, ChangedAt: null);

    /// <summary>
    /// Reads the mute file. A file that cannot be read or parsed, or that is on with no programme, reads as off and gives one error
    /// log line.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The saved state; null when there is no file.</returns>
    public async Task<MuteState?> ReadAsync(CancellationToken cancellationToken)
    {
        MuteState? state;
        try
        {
            state = await AtomicFile.ReadJsonAsync<MuteState>(paths.Mute, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("The mute file cannot be read ({Failure}); mute is off.", ex.GetType().Name);
            return s_unusable;
        }

        if (state is { On: true, ProgrammeId: null })
        {
            logger.LogError("The mute file is on with no programme; mute is off.");
            return s_unusable;
        }

        return state;
    }

    /// <summary>Writes the mute file atomically.</summary>
    /// <param name="state">The state.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task WriteAsync(MuteState state, CancellationToken cancellationToken) => AtomicFile.WriteJsonAsync(paths.Mute, state, cancellationToken);

    /// <summary>Removes the mute file; a missing file is not an error.</summary>
    public void Remove() => File.Delete(paths.Mute);
}
