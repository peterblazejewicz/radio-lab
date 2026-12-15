// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playout;

/// <summary>Plays a WAV on the speaker; one provider per OS.</summary>
internal interface IAudioPlayer
{
    /// <summary>
    /// Plays the silent lead-in of length <paramref name="leadIn"/> and then the file, in one call under one limit: lead-in +
    /// <paramref name="seconds"/> + the play margin (research.md R21 step 8).
    /// </summary>
    /// <param name="wavPath">The audio file.</param>
    /// <param name="seconds">The length of the audio, from the speech reply.</param>
    /// <param name="volume">The linear volume, 10^(gain_db/20), in (0, 1].</param>
    /// <param name="leadIn">The lead-in played immediately before the audio; zero when playout finds it not due.</param>
    /// <param name="cancellationToken">The caller's token; cancelling it ends the player.</param>
    /// <returns>True when the audio played; false when the sink is unavailable or the play did not end by its limit.</returns>
    Task<bool> PlayAsync(string wavPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken);
}
