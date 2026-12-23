// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Playout;

/// <summary>Plays a WAV or MP3 file on the speaker; one provider per OS.</summary>
internal interface IAudioPlayer
{
    /// <summary>
    /// Plays the silent lead-in of length <paramref name="leadIn"/> and then the file, in one call under one limit: lead-in +
    /// <paramref name="seconds"/> + the play margin.
    /// </summary>
    /// <param name="audioPath">The audio file: a WAV, or an MP3 for an episode; the lead-in is always a WAV.</param>
    /// <param name="seconds">The length of the audio, from the speech reply.</param>
    /// <param name="volume">The linear volume, 10^(gain_db/20), in (0, 1].</param>
    /// <param name="leadIn">The lead-in played immediately before the audio; zero when playout finds it not due.</param>
    /// <param name="cancellationToken">The caller's token; cancelling it ends the player.</param>
    /// <returns>True when the audio played; false when the sink is unavailable or the play did not end by its limit.</returns>
    Task<bool> PlayAsync(string audioPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken);

    /// <summary>Mutes or unmutes the default audio sink; the call returns when the command has ended.</summary>
    /// <param name="muted">True to mute, false to unmute.</param>
    /// <param name="cancellationToken">The caller's token; cancelling it ends the command.</param>
    /// <returns>True when the command succeeded; false when it could not start, failed or did not end within its timeout.</returns>
    Task<bool> SetSinkMuteAsync(bool muted, CancellationToken cancellationToken);
}
