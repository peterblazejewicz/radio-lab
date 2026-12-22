// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;

namespace LabRadio.Tests.Fakes;

/// <summary>
/// MP3 bytes built in code, never committed: copies of one silent MPEG-2 Layer III frame at 22.05 kHz, 64 kbps, mono, so the byte
/// length and the sample count are exact by construction.
/// </summary>
internal static class GeneratedMp3
{
    /// <summary>The bytes of one frame.</summary>
    public const int FrameBytes = 208;

    /// <summary>The samples of one frame.</summary>
    public const int SamplesPerFrame = 576;

    /// <summary>The sample rate in Hz.</summary>
    public const int SampleRate = 22050;

    private const int Id3HeaderBytes = 10;

    private static readonly byte[] s_header = [0xFF, 0xF3, 0x80, 0xC0];

    /// <summary>Builds a silent MP3.</summary>
    /// <param name="frames">The frame count.</param>
    /// <param name="tag">Text for a short ID3v2 header in front of the frames, so the same frames give another SHA-256; null for none.</param>
    /// <returns>The file bytes: <c>208 * frames</c> long without a tag.</returns>
    public static byte[] Build(int frames, string? tag = null)
    {
        byte[] id3 = tag is null ? [] : Id3(tag);
        byte[] bytes = new byte[id3.Length + (FrameBytes * frames)];
        id3.CopyTo(bytes, 0);
        for (int frame = 0; frame < frames; frame++)
        {
            s_header.CopyTo(bytes, id3.Length + (frame * FrameBytes));
        }

        return bytes;
    }

    /// <summary>The seconds of decoded audio of a frame count.</summary>
    /// <param name="frames">The frame count.</param>
    /// <returns>The seconds.</returns>
    public static double Seconds(int frames) => (double)(SamplesPerFrame * frames) / SampleRate;

    /// <summary>The lower-case hexadecimal SHA-256 of bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The 64 characters.</returns>
    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>An unreadable form: bytes that are no audio.</summary>
    /// <param name="length">The length.</param>
    /// <returns>Random bytes from a fixed seed.</returns>
    public static byte[] RandomBytes(int length)
    {
        byte[] bytes = new byte[length];
        new Random(1).NextBytes(bytes);
        return bytes;
    }

    /// <summary>An unreadable form: the frames cut in the middle of the last frame.</summary>
    /// <param name="frames">The frame count before the cut.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Truncated(int frames) => Build(frames)[..((FrameBytes * frames) - (FrameBytes / 2))];

    private static byte[] Id3(string tag)
    {
        byte[] payload = Encoding.UTF8.GetBytes(tag);
        byte[] bytes = new byte[Id3HeaderBytes + payload.Length];
        "ID3"u8.CopyTo(bytes);
        bytes[3] = 4;

        // The tag size is four bytes of seven bits each; a tag text is far below 128 bytes.
        bytes[9] = (byte)payload.Length;
        payload.CopyTo(bytes, Id3HeaderBytes);
        return bytes;
    }
}
