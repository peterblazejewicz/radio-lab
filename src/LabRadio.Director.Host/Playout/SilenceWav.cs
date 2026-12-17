// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Playout;

/// <summary>A silent WAV in the format of the speech audio: 24 kHz, mono, 16-bit PCM.</summary>
internal static class SilenceWav
{
    private const int SampleRate = 24000;
    private const int BytesPerSample = 2;
    private const int HeaderLength = 44;

    /// <summary>Writes the silent file for a duration, unless a file of the right length is already there.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="duration">The length of the silence.</param>
    /// <returns>The path of the file.</returns>
    public static string Ensure(string directory, TimeSpan duration)
    {
        int samples = (int)Math.Round(duration.TotalSeconds * SampleRate);
        byte[] wav = Create(samples);
        string path = Path.Combine(directory, $"lead-in-{samples}{StateRootPaths.WavExtension}");
        Directory.CreateDirectory(directory);
        if (!File.Exists(path) || new FileInfo(path).Length != wav.Length)
        {
            File.WriteAllBytes(path, wav);
        }

        return path;
    }

    private static byte[] Create(int samples)
    {
        int dataLength = samples * BytesPerSample;
        byte[] wav = new byte[HeaderLength + dataLength];
        Span<byte> header = wav;
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], wav.Length - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], SampleRate * BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], dataLength);
        return wav;
    }
}
