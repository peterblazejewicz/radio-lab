// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Writer.Host.Model;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the frozen prompts: the operations and hashes of each role, the two forms and the rendered user message.</summary>
public sealed class WriterPromptTests
{
    private const string FrozenPromptHash = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string FirstTranslationHash = "4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549";
    private const string SecondTranslationHash = "15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed";

    /// <summary>The embedded prompt hashes to the frozen value over its raw bytes.</summary>
    [Fact]
    public void LoadEmbedded_RawBytes_HashToTheG3Value()
    {
        // Arrange & Act
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Assert
        Assert.Equal(FrozenPromptHash, prompt.Hash);
        Assert.Null(prompt.Failure);
    }

    /// <summary>A role has exactly its operations, each with the prompt whose raw bytes hash to the frozen value.</summary>
    /// <param name="role">The role.</param>
    /// <param name="expected">The operations with the hashes of their prompts.</param>
    [Theory]
    [InlineData("writer", new[] { "translate " + SecondTranslationHash, "write " + FrozenPromptHash })]
    [InlineData("translator", new[] { "translate " + FirstTranslationHash })]
    public void ForRole_EachRole_GivesItsOperationsWithTheFrozenPrompts(string role, string[] expected)
    {
        // Arrange & Act
        IReadOnlyDictionary<string, WriterPrompt> prompts = WriterPrompt.ForRole(role);

        // Assert
        Assert.Equal(expected, prompts.Select(p => p.Key + " " + p.Value.Hash).Order(StringComparer.Ordinal));
        Assert.All(prompts.Values, p => Assert.Null(p.Failure));
    }

    /// <summary>The prompt of the first translation model is the whole file: its template ends with the token of the assistant and no line end.</summary>
    [Fact]
    public void ForRole_Translator_TakesTheWholeFileAsTheTemplate()
    {
        // Arrange & Act
        WriterPrompt prompt = WriterPrompt.ForRole("translator")["translate"];

        // Assert
        Assert.Empty(prompt.Instructions);
        Assert.Equal("<|user|>Translate the following Japanese text into English.\n\n{title}</s><|assistant|>", prompt.UserTemplate);
    }

    /// <summary>The prompt of the second translation model has the two sections of a chat prompt.</summary>
    [Fact]
    public void ForRole_WriterTranslate_ParsesTheSections()
    {
        // Arrange & Act
        WriterPrompt prompt = WriterPrompt.ForRole("writer")["translate"];

        // Assert
        Assert.Equal("Translate the Japanese newspaper headline into clear English. Give the translation only.", prompt.Instructions);
        Assert.Equal("{title}", prompt.UserTemplate);
    }

    /// <summary>A prompt without sections is taken whole and untrimmed; the lines that mark a section are plain text in it.</summary>
    [Fact]
    public void FromBytes_NoSections_KeepsTheTextUntrimmed()
    {
        // Arrange
        const string Text = " \n[system]\n<|user|>Line one. {title}\n[user]\n\n";
        byte[] bytes = Encoding.UTF8.GetBytes(Text);

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), hasSections: false);

        // Assert
        Assert.Null(prompt.Failure);
        Assert.Empty(prompt.Instructions);
        Assert.Equal(Text, prompt.UserTemplate);
    }

    /// <summary>A chat prompt without its two section lines, or with them in the other order, reports a failure although its hash is the expected one.</summary>
    /// <param name="text">The text of the prompt.</param>
    [Theory]
    [InlineData("Title: {title}\n")]
    [InlineData("[system]\nLine one.\nTitle: {title}\n")]
    [InlineData("[user]\nTitle: {title}\n[system]\nLine one.\n")]
    public void FromBytes_SectionsExpectedAndMissing_ReportsFailure(string text)
    {
        // Arrange
        byte[] bytes = Encoding.UTF8.GetBytes(text);

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), hasSections: true);

        // Assert
        Assert.Contains("[system]", prompt.Failure, StringComparison.Ordinal);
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
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes, FrozenPromptHash, hasSections: true);

        // Assert
        Assert.NotEqual(FrozenPromptHash, prompt.Hash);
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
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes, FrozenPromptHash, hasSections: true);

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
        byte[] bytes = WriterPrompt.ReadEmbeddedBytes(WriterPrompt.Resource);
        bytes[^2] ^= 0x01;

        // Act
        WriterPrompt prompt = WriterPrompt.FromBytes(bytes, FrozenPromptHash, hasSections: true);

        // Assert
        Assert.NotNull(prompt.Failure);
        Assert.Contains("SHA-256", prompt.Failure, StringComparison.Ordinal);
    }

    /// <summary>A title gives the user message <c>Title: &lt;title&gt;</c>.</summary>
    [Fact]
    public void RenderUser_Title_GivesTheTitleAlone()
    {
        // Arrange
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Act
        string message = prompt.RenderUser("Harbour ferry adds an evening run");

        // Assert
        Assert.Equal("Title: Harbour ferry adds an evening run", message);
    }
}
