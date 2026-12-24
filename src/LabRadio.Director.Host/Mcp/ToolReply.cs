// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using ModelContextProtocol.Protocol;

namespace LabRadio.Director.Host.Mcp;

/// <summary>The one form of a tool reply, a success and an error alike.</summary>
internal static class ToolReply
{
    /// <summary>Builds a reply: the structured content and one text block with the same JSON.</summary>
    /// <typeparam name="T">The type of the structured content.</typeparam>
    /// <param name="content">The structured content.</param>
    /// <param name="isError">Whether the reply is a tool error.</param>
    /// <returns>The reply.</returns>
    public static CallToolResult Of<T>(T content, bool isError)
    {
        JsonElement structured = JsonSerializer.SerializeToElement(content, RecordJson.Options);
        return new CallToolResult
        {
            IsError = isError,
            StructuredContent = structured,
            Content = [new TextContentBlock { Text = structured.GetRawText() }],
        };
    }
}
