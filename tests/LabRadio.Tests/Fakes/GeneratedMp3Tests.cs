// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;

namespace LabRadio.Tests.Fakes;

/// <summary>Tests for the generated MP3 bytes, whose shape the episode tests rely on.</summary>
public sealed class GeneratedMp3Tests
{
    /// <summary>The byte length is 208 per frame, so the length is exact by construction.</summary>
    /// <param name="frames">The frame count.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public void Build_Frames_HasExactByteLength(int frames)
    {
        // Arrange & Act
        byte[] bytes = GeneratedMp3.Build(frames);

        // Assert
        Assert.Equal(208 * frames, bytes.Length);
    }

    /// <summary>Every frame starts with the header of MPEG-2 Layer III, 64 kbps, 22.05 kHz, mono.</summary>
    [Fact]
    public void Build_ThreeFrames_EachFrameStartsWithTheHeader()
    {
        // Arrange & Act
        byte[] bytes = GeneratedMp3.Build(3);

        // Assert
        byte[] header = [0xFF, 0xF3, 0x80, 0xC0];
        Assert.Equal(header, bytes[..4]);
        Assert.Equal(header, bytes[208..212]);
        Assert.Equal(header, bytes[416..420]);
    }

    /// <summary>The tag header gives a different SHA-256 for the same frames and adds its own bytes in front of them.</summary>
    [Fact]
    public void Build_WithTag_StartsWithId3AndDiffersInHash()
    {
        // Arrange
        byte[] plain = GeneratedMp3.Build(2);

        // Act
        byte[] tagged = GeneratedMp3.Build(2, "distinct");

        // Assert
        Assert.Equal("ID3"u8.ToArray(), tagged[..3]);
        Assert.NotEqual(GeneratedMp3.Sha256(plain), GeneratedMp3.Sha256(tagged));
        Assert.Equal(plain, tagged[^plain.Length..]);
    }

    /// <summary>The SHA-256 is the lower-case hexadecimal of the bytes.</summary>
    [Fact]
    public void Sha256_Bytes_IsLowerHexOfTheDigest()
    {
        // Arrange
        byte[] bytes = GeneratedMp3.Build(5);

        // Act
        string hash = GeneratedMp3.Sha256(bytes);

        // Assert
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), hash);
        Assert.Equal(64, hash.Length);
    }

    /// <summary>The seconds of N frames are 576 samples per frame at 22.05 kHz.</summary>
    [Fact]
    public void Seconds_Frames_IsSamplesOverSampleRate()
    {
        // Arrange & Act
        double seconds = GeneratedMp3.Seconds(100);

        // Assert
        Assert.Equal(57600 / 22050.0, seconds);
    }

    /// <summary>The truncated form is cut inside its last frame, and the random form has the asked length.</summary>
    [Fact]
    public void UnreadableForms_TruncatedAndRandom_HaveTheirShape()
    {
        // Arrange & Act
        byte[] truncated = GeneratedMp3.Truncated(4);
        byte[] random = GeneratedMp3.RandomBytes(1000);

        // Assert
        Assert.Equal((208 * 4) - 104, truncated.Length);
        Assert.Equal(1000, random.Length);
    }
}
