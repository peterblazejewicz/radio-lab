// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Text;

namespace LabRadio.Pairs.Import.Audio;

/// <summary>The shape of a PCM WAV file, read from its <c>fmt </c> and <c>data</c> chunks.</summary>
/// <param name="Channels">The channel count.</param>
/// <param name="SampleRate">The sample rate.</param>
/// <param name="BitsPerSample">The bits per sample.</param>
/// <param name="DataBytes">The bytes of the <c>data</c> chunk.</param>
internal sealed record WavHeader(int Channels, int SampleRate, int BitsPerSample, long DataBytes)
{
    private const int RiffHeaderBytes = 12;
    private const int ChunkHeaderBytes = 8;
    private const int FormatBytes = 16;
    private const int BitsPerByte = 8;

    /// <summary>Gets the length in seconds.</summary>
    public double Seconds => (double)(this.DataBytes / (this.Channels * this.BitsPerSample / BitsPerByte)) / this.SampleRate;

    /// <summary>Reads the header of a WAV file, walking its chunks.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The header.</returns>
    /// <exception cref="InvalidDataException">The file is not a RIFF WAV with a valid <c>fmt </c> chunk before its <c>data</c> chunk.</exception>
    public static WavHeader Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[RiffHeaderBytes];
        if (stream.ReadAtLeast(header, RiffHeaderBytes, throwOnEndOfStream: false) < RiffHeaderBytes
            || !header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("The file is not a RIFF WAV.");
        }

        Span<byte> format = stackalloc byte[FormatBytes];
        bool hasFormat = false;
        Span<byte> chunk = stackalloc byte[ChunkHeaderBytes];
        while (stream.ReadAtLeast(chunk, ChunkHeaderBytes, throwOnEndOfStream: false) == ChunkHeaderBytes)
        {
            string id = Encoding.ASCII.GetString(chunk[..4]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (id == "fmt " && size >= FormatBytes)
            {
                stream.ReadExactly(format);
                stream.Seek(size - FormatBytes + (size % 2), SeekOrigin.Current);
                hasFormat = true;
            }
            else if (id == "data" && hasFormat)
            {
                WavHeader read = new(
                    BinaryPrimitives.ReadUInt16LittleEndian(format[2..]),
                    (int)BinaryPrimitives.ReadUInt32LittleEndian(format[4..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(format[14..]),
                    size);
                return read.Channels > 0 && read.SampleRate > 0 && read.BitsPerSample >= BitsPerByte && read.BitsPerSample % BitsPerByte == 0
                    ? read
                    : throw new InvalidDataException("The WAV format chunk gives no channels, no rate or a partial-byte sample size.");
            }
            else
            {
                stream.Seek(size + (size % 2), SeekOrigin.Current);
            }
        }

        throw new InvalidDataException("The WAV has no format chunk before its data chunk.");
    }
}
