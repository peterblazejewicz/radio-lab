// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playback;

/// <summary>Plays a WAV on the speaker; one provider per OS.</summary>
internal interface IAudioPlayer
{
    /// <summary>Plays the file, with a lead-in where the provider has one.</summary>
    /// <param name="wavPath">The audio file.</param>
    /// <param name="seconds">The length of the audio, from the speech reply.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>True when the audio played; false when the sink is unavailable.</returns>
    Task<bool> PlayAsync(string wavPath, double seconds, CancellationToken cancellationToken);
}
