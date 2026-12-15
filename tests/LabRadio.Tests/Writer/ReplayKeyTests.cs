// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Writer;

/// <summary>
/// Tests for the replay key (FR-038; data-model.md <c>ReplayRecord.key</c>, <c>WriterInput.user_message</c>): lower-case hex SHA-256 over
/// UTF-8 <c>&lt;prompt sha256&gt;\n&lt;writer input text&gt;\n&lt;model file&gt;</c>, with no programme id and no time.
/// </summary>
public sealed class ReplayKeyTests
{
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string ModelFile = "test-model.gguf";

    /// <summary>The key over the rendered user message <c>Title: Ferry adds a late run</c>, computed outside the product.</summary>
    private const string FerryKey = "3e3f38fb1a9df4194b80b1c0d2d1140d06e4804fd6af296d8741e8c252e9a2e7";

    /// <summary>The key is the lower-case hex SHA-256 of the prompt hash, the writer input text and the model file, joined by <c>\n</c>.</summary>
    [Fact]
    public void Key_RenderedUserMessage_IsLowerHexSha256OfTheThreeParts()
    {
        // Arrange
        const string Input = "Title: Ferry adds a late run";

        // Act
        string key = ReplayCorpus.Key(PromptSha256, Input, ModelFile);

        // Assert
        Assert.Equal(FerryKey, key);
    }

    /// <summary>The writer input text of an item is the rendered user message, not the bare title.</summary>
    [Fact]
    public void Key_InputOfAnItem_IsOverTheRenderedUserMessage()
    {
        // Arrange
        WriterInput input = WriterInput.Build(ProgrammeRig.Item("ferry", "Ferry adds a late run"), WriterPrompt.LoadEmbedded());

        // Act
        string key = ReplayCorpus.Key(PromptSha256, input.UserMessage, ModelFile);

        // Assert
        Assert.Equal("Title: Ferry adds a late run", input.UserMessage);
        Assert.Equal(FerryKey, key);
    }

    /// <summary>Another model file gives another key.</summary>
    [Fact]
    public void Key_OtherModelFile_GivesAnotherKey()
    {
        // Arrange
        const string Input = "Title: Ferry adds a late run";

        // Act
        string key = ReplayCorpus.Key(PromptSha256, Input, "other-model.gguf");

        // Assert
        Assert.Equal("417940f8d39f562ed7e499680038cab0b3da2ae81a68b3411fbcb17cf2d2ce7a", key);
    }
}
