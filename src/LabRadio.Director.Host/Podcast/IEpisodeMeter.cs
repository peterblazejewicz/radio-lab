// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Podcast;

/// <summary>The audio shape of an episode file, measured from the decoded audio.</summary>
/// <param name="SampleRate">The sample rate in Hz.</param>
/// <param name="Channels">The channel count.</param>
/// <param name="Seconds">The seconds of decoded audio.</param>
internal sealed record EpisodeMeasurement(int SampleRate, int Channels, double Seconds);

/// <summary>Measures the length of a stored episode file from its decoded audio, not from a header estimate or the feed.</summary>
internal interface IEpisodeMeter
{
    /// <summary>Gets a value that says whether the decoder can be used; the podcast is optional, so a missing decoder does not stop the host.</summary>
    bool IsAvailable { get; }

    /// <summary>Decodes a file and measures it.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The sample rate, channels and seconds; null when the file is unreadable.</returns>
    Task<EpisodeMeasurement?> MeasureAsync(string path, CancellationToken cancellationToken);
}
