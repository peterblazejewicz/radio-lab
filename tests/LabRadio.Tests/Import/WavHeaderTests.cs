// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Audio;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the WAV header reader.</summary>
public sealed class WavHeaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-wav-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>The header of a generated clip gives its channels, rate, data length and seconds.</summary>
    /// <param name="channels">The channel count.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="samples">The samples per channel.</param>
    [Theory]
    [InlineData(1, 32000, 16000)]
    [InlineData(2, 44100, 4410)]
    public void Read_GeneratedClip_GivesItsShape(int channels, int sampleRate, int samples)
    {
        // Arrange
        string path = Path.Combine(this._folder, "clip.wav");
        File.WriteAllBytes(path, TestClips.Build(channels, sampleRate, samples));

        // Act
        WavHeader header = WavHeader.Read(path);

        // Assert
        Assert.Equal(channels, header.Channels);
        Assert.Equal(sampleRate, header.SampleRate);
        Assert.Equal(channels * 2 * samples, header.DataBytes);
        Assert.Equal(samples / (double)sampleRate, header.Seconds);
    }

    /// <summary>A file that is not a RIFF WAV is refused.</summary>
    [Fact]
    public void Read_NotAWav_Throws()
    {
        // Arrange
        string path = Path.Combine(this._folder, "not.wav");
        File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);

        // Act & Assert
        Assert.Throws<InvalidDataException>(() => WavHeader.Read(path));
    }
}
