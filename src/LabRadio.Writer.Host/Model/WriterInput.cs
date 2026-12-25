// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Writer.Host.Model;

/// <summary>The writer input of one news item: the title alone. The rendered user message is the writer input text everywhere.</summary>
/// <param name="Title">The item title.</param>
/// <param name="UserMessage">The <c>[user]</c> section rendered with the title: <c>Title: &lt;title&gt;</c>.</param>
internal sealed record WriterInput(string Title, string UserMessage)
{
    /// <summary>Builds the input of a title.</summary>
    /// <param name="title">The item title.</param>
    /// <param name="prompt">The frozen prompt.</param>
    /// <returns>The input.</returns>
    public static WriterInput Build(string title, WriterPrompt prompt) => new(title, prompt.RenderUser(title));
}
