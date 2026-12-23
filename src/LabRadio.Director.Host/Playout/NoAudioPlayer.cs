// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// The player of every OS without a provider: it plays nothing, starts no process and fails at once. With no sink there is no sound
/// to control, so a sink-mute call succeeds at once.
/// </summary>
internal sealed class NoAudioPlayer : IAudioPlayer
{
    private readonly ILogger<NoAudioPlayer> _logger;

    /// <summary>Initializes a new instance of the <see cref="NoAudioPlayer"/> class.</summary>
    /// <param name="logger">The logger.</param>
    public NoAudioPlayer(ILogger<NoAudioPlayer> logger) => this._logger = logger;

    /// <inheritdoc/>
    public Task<bool> PlayAsync(string audioPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken)
    {
        this._logger.LogWarning("No audio player for this OS ({Os}); nothing is played.", OsNames.Current());
        return Task.FromResult(false);
    }

    /// <inheritdoc/>
    public Task<bool> SetSinkMuteAsync(bool muted, CancellationToken cancellationToken) => Task.FromResult(true);
}
