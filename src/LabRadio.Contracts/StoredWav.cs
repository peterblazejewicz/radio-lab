// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;

namespace LabRadio.Contracts;

/// <summary>
/// The WAV files that the speech host and the director store: the format of speech audio and the one check of a stored file.
/// </summary>
public static class StoredWav
{
    /// <summary>The sample rate of speech audio in Hz.</summary>
    public const int SampleRate = 24_000;

    /// <summary>The bytes of one sample of speech audio: mono, 16-bit PCM.</summary>
    public const int BytesPerSample = 2;

    /// <summary>The length of the header that <see cref="WriteHeader"/> writes; no valid file is shorter.</summary>
    public const int HeaderLength = 44;

    private const int RiffHeaderLength = 12;
    private const int ChunkHeaderLength = 8;
    private const int FormatLength = 16;

    /// <summary>Writes the header of speech audio into the first <see cref="HeaderLength"/> bytes of a file.</summary>
    /// <param name="wav">The file bytes.</param>
    /// <param name="dataLength">The length of the samples in bytes, which follow the header.</param>
    public static void WriteHeader(Span<byte> wav, int dataLength)
    {
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav[4..], HeaderLength - ChunkHeaderLength + dataLength);
        "WAVEfmt "u8.CopyTo(wav[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(wav[16..], FormatLength);
        BinaryPrimitives.WriteInt16LittleEndian(wav[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav[28..], SampleRate * BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(wav[32..], BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(wav[34..], BytesPerSample * 8);
        "data"u8.CopyTo(wav[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(wav[40..], dataLength);
    }

    /// <summary>
    /// Checks a stored file and reads its duration. It is valid with the <c>RIFF</c> and <c>WAVE</c> marks, the stated RIFF size,
    /// chunks that fill the file exactly to its end, a usable <c>fmt </c> chunk before the <c>data</c> chunk, and data that is not
    /// empty. Chunks other than these two are allowed.
    /// </summary>
    /// <param name="path">The path of an existing file; a file that cannot be read throws.</param>
    /// <param name="seconds">The duration; 0 for a file that is not valid.</param>
    /// <returns>True for a valid file.</returns>
    public static bool TryReadSeconds(string path, out double seconds)
    {
        seconds = 0;

        // Delete sharing: a rename into place holds a handle with delete access for a moment after the new name appears.
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        long length = file.Length;
        Span<byte> riff = stackalloc byte[RiffHeaderLength];
        if (file.ReadAtLeast(riff, RiffHeaderLength, throwOnEndOfStream: false) < RiffHeaderLength
            || !riff[..4].SequenceEqual("RIFF"u8)
            || !riff[8..].SequenceEqual("WAVE"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(riff[4..]) + (long)ChunkHeaderLength != length)
        {
            return false;
        }

        Span<byte> chunk = stackalloc byte[ChunkHeaderLength];
        Span<byte> format = stackalloc byte[FormatLength];
        uint sampleRate = 0;
        ushort blockAlign = 0;
        double? duration = null;
        for (long position = RiffHeaderLength, next; position < length; position = next)
        {
            file.Position = position;
            if (file.ReadAtLeast(chunk, ChunkHeaderLength, throwOnEndOfStream: false) < ChunkHeaderLength)
            {
                return false;
            }

            // A chunk of odd length is followed by one pad byte.
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            next = position + ChunkHeaderLength + size + (size % 2);
            if (next > length)
            {
                return false;
            }

            if (chunk[..4].SequenceEqual("fmt "u8) && size >= FormatLength)
            {
                file.ReadExactly(format);
                sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(format[4..]);
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(format[12..]);
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                duration ??= sampleRate > 0 && blockAlign > 0 ? (double)size / blockAlign / sampleRate : 0;
            }
        }

        seconds = duration ?? 0;
        return seconds > 0;
    }
}
