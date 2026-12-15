// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the frozen writer prompt: its hash and its sections (FR-010, contracts/writer-request.md "Prompt").</summary>
public sealed class WriterPromptTests
{
    /// <summary>The embedded prompt hashes to the G3 value over its raw bytes.</summary>
    [Fact]
    public void LoadEmbedded_RawBytes_HashToTheG3Value()
    {
        // Arrange & Act
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Assert
        Assert.Equal("08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c", prompt.Hash);
        Assert.Null(prompt.Failure);
    }

    /// <summary>Lines before <c>[system]</c> are not sent; the sections become the instructions and the user template.</summary>
    [Fact]
    public void LoadEmbedded_Sections_ParseIntoInstructionsAndUserTemplate()
    {
        // Arrange & Act
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Assert
        Assert.StartsWith("You write short items for a radio news bulletin.\n", prompt.Instructions, StringComparison.Ordinal);
        Assert.EndsWith("\nReply with the flash text only: no heading, no quotes, no comments.", prompt.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("SPDX", prompt.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("[user]", prompt.Instructions, StringComparison.Ordinal);
        Assert.Equal("Title: {title}", prompt.UserTemplate);
    }

    /// <summary>CRLF becomes LF after the hash: the hash sees the raw bytes, the sections hold no CR.</summary>
    [Fact]
    public void FromBytes_CrLfText_HashesRawBytesAndParsesWithLf()
    {
        // Arrange
        byte[] bytes = Encoding.UTF8.GetBytes("# header\r\n[system]\r\nLine one.\r\nLine two.\r\n[user]\r\nTitle: {title}\r\n");

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes);

        // Assert
        Assert.NotEqual("08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c", prompt.Hash);
        Assert.NotNull(prompt.Failure);
        Assert.Equal("Line one.\nLine two.", prompt.Instructions);
        Assert.Equal("Title: {title}", prompt.UserTemplate);
    }

    /// <summary>A leading UTF-8 byte order mark stays in the hashed bytes, so the hash fails; the sections still parse.</summary>
    [Fact]
    public void FromBytes_LeadingByteOrderMark_HashesItAndParsesTheSections()
    {
        // Arrange
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("[system]\nLine one.\n[user]\nTitle: {title}\n")];

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes);

        // Assert
        Assert.Equal("Line one.", prompt.Instructions);
        Assert.Equal("Title: {title}", prompt.UserTemplate);
        Assert.Contains("SHA-256", prompt.Failure, StringComparison.Ordinal);
    }

    /// <summary>A prompt changed by one byte reports a hash failure.</summary>
    [Fact]
    public void FromBytes_OneByteChanged_ReportsHashFailure()
    {
        // Arrange
        byte[] bytes = WriterPrompt.ReadEmbeddedBytes();
        bytes[^2] ^= 0x01;

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes);

        // Assert
        Assert.NotNull(prompt.Failure);
        Assert.Contains("SHA-256", prompt.Failure, StringComparison.Ordinal);
    }
}
