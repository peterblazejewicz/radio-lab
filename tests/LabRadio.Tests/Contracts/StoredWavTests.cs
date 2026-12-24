// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Text;
using LabRadio.Contracts;

namespace LabRadio.Tests.Contracts;

/// <summary>Tests for the check of a stored WAV file.</summary>
public sealed class StoredWavTests : IDisposable
{
    private const int Samples = 12_000;
    private const int DataLength = Samples * 2;

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-wav-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>A written header and its samples are a valid file; the duration is data bytes over block align over sample rate.</summary>
    [Fact]
    public void TryReadSeconds_WrittenHeader_IsValidWithItsDuration()
    {
        // Arrange
        byte[] wav = new byte[44 + DataLength];
        StoredWav.WriteHeader(wav, DataLength);
        string path = this.Store(wav);

        // Act
        bool valid = StoredWav.TryReadSeconds(path, out double seconds);

        // Assert
        Assert.True(valid);
        Assert.Equal(0.5, seconds);
    }

    /// <summary>Other chunks before the data, of odd length with their pad byte too, and after it are allowed.</summary>
    /// <param name="shape">Where the other chunk is.</param>
    [Theory]
    [InlineData("list-before-data")]
    [InlineData("odd-chunk-before-data")]
    [InlineData("odd-chunk-after-data")]
    [InlineData("long-format")]
    public void TryReadSeconds_OtherChunks_IsValid(string shape)
    {
        // Arrange
        byte[] wav = shape switch
        {
            "list-before-data" => Riff(Format(), Chunk("LIST", new byte[26]), Data()),
            "odd-chunk-before-data" => Riff(Format(), Chunk("LIST", new byte[25]), Data()),
            "odd-chunk-after-data" => Riff(Format(), Data(), Chunk("LIST", new byte[25])),
            _ => Riff(Format(length: 18), Data()),
        };
        string path = this.Store(wav);

        // Act
        bool valid = StoredWav.TryReadSeconds(path, out double seconds);

        // Assert
        Assert.True(valid);
        Assert.Equal(0.5, seconds);
    }

    /// <summary>A file that misses a mark, a size, a usable format or a filled data chunk is refused, without an exception.</summary>
    /// <param name="damage">How the file is damaged.</param>
    [Theory]
    [InlineData("empty-file")]
    [InlineData("short-header")]
    [InlineData("no-riff-mark")]
    [InlineData("no-wave-mark")]
    [InlineData("riff-size-too-large")]
    [InlineData("riff-size-too-small")]
    [InlineData("riff-size-overflow")]
    [InlineData("data-length-too-large")]
    [InlineData("data-length-too-small")]
    [InlineData("data-length-overflow")]
    [InlineData("other-chunk-length-overflow")]
    [InlineData("bytes-after-the-last-chunk")]
    [InlineData("odd-chunk-without-pad")]
    [InlineData("no-format")]
    [InlineData("format-too-short")]
    [InlineData("format-after-data")]
    [InlineData("zero-rate")]
    [InlineData("zero-block-align")]
    [InlineData("no-data")]
    [InlineData("empty-data")]
    [InlineData("empty-data-before-data")]
    [InlineData("data-before-format-and-data")]
    public void TryReadSeconds_Damaged_IsRefused(string damage)
    {
        // Arrange
        byte[] good = Riff(Format(), Data());
        byte[] wav = damage switch
        {
            "empty-file" => [],
            "short-header" => good[..10],
            "no-riff-mark" => Patch(good, 0, "RIFX"u8),
            "no-wave-mark" => Patch(good, 8, "WAVX"u8),
            "riff-size-too-large" => Patch(good, 4, Number(good.Length - 8 + 4)),
            "riff-size-too-small" => Patch(good, 4, Number(good.Length - 8 - 4)),
            "riff-size-overflow" => Patch(good, 4, Number(-1)),
            "data-length-too-large" => Patch(good, 40, Number(DataLength + 2)),
            "data-length-too-small" => Patch(good, 40, Number(DataLength - 2)),
            "data-length-overflow" => Patch(good, 40, Number(-1)),
            "other-chunk-length-overflow" => Patch(Riff(Format(), Chunk("LIST", new byte[26]), Data()), 40, Number(-1)),
            "bytes-after-the-last-chunk" => Riff(Format(), Data(), new byte[4]),
            "odd-chunk-without-pad" => Riff(Format(), Data(), Chunk("LIST", new byte[25])[..^1]),
            "no-format" => Riff(Data()),
            "format-too-short" => Riff(Format(length: 14), Data()),
            "format-after-data" => Riff(Data(), Format()),
            "zero-rate" => Riff(Format(sampleRate: 0), Data()),
            "zero-block-align" => Riff(Format(blockAlign: 0), Data()),
            "no-data" => Riff(Format()),
            "empty-data-before-data" => Riff(Format(), Chunk("data", []), Data()),
            "data-before-format-and-data" => Riff(Data(), Format(), Data()),
            _ => Riff(Format(), Chunk("data", [])),
        };
        string path = this.Store(wav);

        // Act
        bool valid = StoredWav.TryReadSeconds(path, out double seconds);

        // Assert
        Assert.False(valid);
        Assert.Equal(0, seconds);
    }

    /// <summary>
    /// The WAV check reads a file while another handle with delete access is open on it, as the handle of a rename into place is for a
    /// moment after the new name appears (Windows sharing rules).
    /// </summary>
    [Fact]
    public void TryReadSeconds_HandleWithDeleteAccessOpen_ReadsTheFile()
    {
        // Arrange
        string path = this.Store(Riff(Format(), Data()));
        using Microsoft.Win32.SafeHandles.SafeFileHandle renaming = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, FileOptions.DeleteOnClose);

        // Act
        bool valid = StoredWav.TryReadSeconds(path, out _);

        // Assert
        Assert.True(valid);
    }

    private static byte[] Riff(params byte[][] chunks)
    {
        byte[] body = [.. "WAVE"u8, .. chunks.SelectMany(p => p)];
        return [.. "RIFF"u8, .. Number(body.Length), .. body];
    }

    private static byte[] Chunk(string id, byte[] content) =>
        [.. Encoding.ASCII.GetBytes(id), .. Number(content.Length), .. content, .. new byte[content.Length % 2]];

    private static byte[] Format(int sampleRate = 24_000, short blockAlign = 2, int length = 16)
    {
        byte[] content = new byte[Math.Max(length, 16)];
        BinaryPrimitives.WriteInt16LittleEndian(content.AsSpan(0), 1);
        BinaryPrimitives.WriteInt16LittleEndian(content.AsSpan(2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(8), sampleRate * blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(content.AsSpan(12), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(content.AsSpan(14), 16);
        return Chunk("fmt ", content[..length]);
    }

    private static byte[] Data() => Chunk("data", new byte[DataLength]);

    private static byte[] Number(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Patch(byte[] wav, int offset, ReadOnlySpan<byte> bytes)
    {
        byte[] copy = [.. wav];
        bytes.CopyTo(copy.AsSpan(offset));
        return copy;
    }

    private string Store(byte[] wav)
    {
        string path = Path.Combine(this._folder, "clip.wav");
        File.WriteAllBytes(path, wav);
        return path;
    }
}
