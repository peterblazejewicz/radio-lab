// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Writer;

/// <summary>
/// The writer input of one item (data-model.md <c>WriterInput</c>, research.md R9): form T, the title alone. The rendered user
/// message is the writer input text everywhere.
/// </summary>
/// <param name="ItemId">The item id.</param>
/// <param name="Title">The item title.</param>
/// <param name="UserMessage">The <c>[user]</c> section rendered with the title: <c>Title: &lt;title&gt;</c>.</param>
internal sealed record WriterInput(string ItemId, string Title, string UserMessage)
{
    /// <summary>Builds the input of an item; the lead is never sent.</summary>
    /// <param name="item">The item.</param>
    /// <param name="prompt">The frozen prompt.</param>
    /// <returns>The input.</returns>
    public static WriterInput Build(FeedItem item, WriterPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(prompt);
        return new WriterInput(item.ItemId, item.Title, prompt.RenderUser(item.Title));
    }
}
