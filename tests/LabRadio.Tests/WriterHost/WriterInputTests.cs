// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Writer.Host.Model;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the writer input: the title alone.</summary>
public sealed class WriterInputTests
{
    /// <summary>A title gives the user message <c>Title: &lt;title&gt;</c>.</summary>
    [Fact]
    public void Build_Title_SendsTheTitleAlone()
    {
        // Arrange
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();

        // Act
        WriterInput input = WriterInput.Build("Harbour ferry adds an evening run", prompt);

        // Assert
        Assert.Equal("Harbour ferry adds an evening run", input.Title);
        Assert.Equal("Title: Harbour ferry adds an evening run", input.UserMessage);
    }
}
