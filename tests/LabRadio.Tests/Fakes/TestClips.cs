// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Fakes;

/// <summary>Generated test clips: silent <c>pcm_s16le</c> RIFF WAV files of a chosen shape, written by test code.</summary>
internal static class TestClips
{
    /// <summary>The length of the RIFF, <c>fmt </c> and <c>data</c> headers.</summary>
    public const int HeaderLength = 44;

    private const int BytesPerSample = 2;

    /// <summary>Builds a silent clip; its length is <c>44 + (channels * 2 * samples)</c> bytes.</summary>
    /// <param name="channels">The channel count, 1 or 2.</param>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="samples">The samples per channel.</param>
    /// <returns>The file bytes.</returns>
    private static byte[] Build(int channels, int sampleRate, int samples)
    {
        int dataLength = channels * BytesPerSample * samples;
        using MemoryStream stream = new(HeaderLength + dataLength);
        using BinaryWriter writer = new(stream, Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(HeaderLength - 8 + dataLength);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * BytesPerSample);
        writer.Write((short)(channels * BytesPerSample));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Writes a silent clip into a folder under the name <c>&lt;sha-256&gt;.wav</c>.</summary>
    /// <param name="folder">The folder; created when missing.</param>
    /// <param name="channels">The channel count, 1 or 2.</param>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="samples">The samples per channel.</param>
    /// <returns>The lower-case hexadecimal SHA-256 of the file bytes.</returns>
    public static string Write(string folder, int channels, int sampleRate, int samples)
    {
        byte[] wav = Build(channels, sampleRate, samples);
        string key = Convert.ToHexStringLower(SHA256.HashData(wav));
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, key + StateRootLayout.WavExtension), wav);
        return key;
    }
}
