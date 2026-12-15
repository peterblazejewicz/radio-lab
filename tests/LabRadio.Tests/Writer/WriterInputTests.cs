// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the writer input: the title alone, form T (FR-008, SC-016: title alone).</summary>
public sealed class WriterInputTests
{
    /// <summary>An item with a lead gives <c>Title: &lt;title&gt;</c> and no lead text.</summary>
    [Fact]
    public void Build_ItemWithLead_SendsTheTitleAlone()
    {
        // Arrange
        FeedItem item = new(
            "item-9",
            "mainichi-en",
            "The Mainichi",
            "Harbour ferry adds an evening run",
            "KOBE -- The harbour ferry will add a run at 9 p.m. from next month, the operator said on",
            new DateTimeOffset(2026, 12, 15, 1, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero),
            "https://feed.example/articles/item-9");

        // Act
        WriterInput input = WriterInput.Build(item, WriterPrompt.LoadEmbedded());

        // Assert
        Assert.Equal("item-9", input.ItemId);
        Assert.Equal("Harbour ferry adds an evening run", input.Title);
        Assert.Equal("Title: Harbour ferry adds an evening run", input.UserMessage);
    }
}
