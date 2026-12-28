// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the episode meter that decodes through the system libsndfile. They run only where the library loads (linux with
/// libsndfile installed) and are skipped elsewhere, always on Windows.
/// </summary>
public sealed class SndfileEpisodeMeterTests : IDisposable
{
    private const string LibraryName = "libsndfile.so.1";
    private const int SamplesPerFrame = 576;
    private const int SampleRate = 22050;
    private const int Channels = 1;
    private readonly string _dir = Directory.CreateTempSubdirectory("labradio-meter-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    /// <summary>
    /// Every sample of the generated frames is decoded: the file has no Xing or LAME header, so the decoder trims nothing, and the
    /// seconds are the decoded frames over the rate. 500 frames span many decode chunks and end in a part chunk.
    /// </summary>
    [Fact]
    public async Task MeasureAsync_GeneratedMp3_DecodesEveryFrameAsync()
    {
        // Arrange
        SkipUnlessLibraryLoads();
        const int Frames = 500;
        string path = await this.WriteAsync("episode.mp3", GeneratedMp3.Build(Frames));
        SndfileEpisodeMeter meter = new(NullLogger<SndfileEpisodeMeter>.Instance);

        // Act
        EpisodeMeasurement? measurement = await meter.MeasureAsync(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(measurement);
        Assert.Equal(SampleRate, measurement.SampleRate);
        Assert.Equal(Channels, measurement.Channels);
        Assert.Equal((double)(SamplesPerFrame * Frames) / SampleRate, measurement.Seconds);
    }

    /// <summary>
    /// A download in progress with zeros between its ID3 tag and its first frame is measured: the library does not know such a file by its
    /// first bytes, only by the end of its name.
    /// </summary>
    [Fact]
    public async Task MeasureAsync_PartFileWithZerosAfterTheTag_DecodesEveryFrameAsync()
    {
        // Arrange
        SkipUnlessLibraryLoads();
        const int Frames = 50;
        byte[] emptyTagThenZeros = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 0, .. new byte[10]];
        string name = Path.GetFileName(new StateRootPaths(this._dir).EpisodePart(new string('a', 64)));
        string path = await this.WriteAsync(name, [.. emptyTagThenZeros, .. GeneratedMp3.Build(Frames)]);
        SndfileEpisodeMeter meter = new(NullLogger<SndfileEpisodeMeter>.Instance);

        // Act
        EpisodeMeasurement? measurement = await meter.MeasureAsync(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(measurement);
        Assert.Equal((double)(SamplesPerFrame * Frames) / SampleRate, measurement.Seconds);
    }

    /// <summary>Bytes that are no audio give no measurement.</summary>
    [Fact]
    public async Task MeasureAsync_RandomBytes_ReturnsNullAsync()
    {
        // Arrange
        SkipUnlessLibraryLoads();
        string path = await this.WriteAsync("random.mp3", GeneratedMp3.RandomBytes(4096));
        SndfileEpisodeMeter meter = new(NullLogger<SndfileEpisodeMeter>.Instance);

        // Act
        EpisodeMeasurement? measurement = await meter.MeasureAsync(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(measurement);
    }

    /// <summary>A body cut inside its first frame holds no whole frame to decode and gives no measurement.</summary>
    [Fact]
    public async Task MeasureAsync_TruncatedBody_ReturnsNullAsync()
    {
        // Arrange
        SkipUnlessLibraryLoads();
        string path = await this.WriteAsync("truncated.mp3", GeneratedMp3.Truncated(1));
        SndfileEpisodeMeter meter = new(NullLogger<SndfileEpisodeMeter>.Instance);

        // Act
        EpisodeMeasurement? measurement = await meter.MeasureAsync(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(measurement);
    }

    private static void SkipUnlessLibraryLoads()
    {
        if (!NativeLibrary.TryLoad(LibraryName, out _))
        {
            Assert.Skip($"{LibraryName} cannot be loaded on this machine.");
        }
    }

    private async Task<string> WriteAsync(string fileName, byte[] bytes)
    {
        string path = Path.Combine(this._dir, fileName);
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken).ConfigureAwait(true);
        return path;
    }
}
