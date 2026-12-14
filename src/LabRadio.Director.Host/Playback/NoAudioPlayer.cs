// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playback;

/// <summary>The player of every OS without a provider: it plays nothing, starts no process and fails at once.</summary>
internal sealed class NoAudioPlayer : IAudioPlayer
{
    private readonly ILogger<NoAudioPlayer> _logger;

    /// <summary>Initializes a new instance of the <see cref="NoAudioPlayer"/> class.</summary>
    /// <param name="logger">The logger.</param>
    public NoAudioPlayer(ILogger<NoAudioPlayer> logger) => this._logger = logger;

    /// <inheritdoc/>
    public Task<bool> PlayAsync(string wavPath, double seconds, CancellationToken cancellationToken)
    {
        this._logger.LogWarning("No audio player for this OS ({Os}); nothing is played.", OsName());
        return Task.FromResult(false);
    }

    private static string OsName() =>
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other";
}
