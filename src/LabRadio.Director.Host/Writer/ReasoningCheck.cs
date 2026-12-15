// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host.Writer;

/// <summary>The reasoning check of a writer reply (FR-011, research.md R7).</summary>
internal static class ReasoningCheck
{
    /// <summary>The thinking markers; a reply text that holds one, in any case, is a writer error.</summary>
    internal static readonly string[] Markers =
    [
        "<|think|>",
        "<|channel>",
        "<channel|>",
        "<|turn>",
        "<turn|>",
        "<think>",
        "</think>",
        "<thinking>",
        "</thinking>",
        "<start_of_turn>",
        "<end_of_turn>",
    ];

    /// <summary>Whether a reply holds reasoning: a non-blank <see cref="TextReasoningContent"/> or a thinking marker in its text.</summary>
    /// <param name="response">The agent response.</param>
    /// <returns>True when the reply is a reasoning reply.</returns>
    public static bool HasReasoning(AgentResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        bool reasoningContent = response.Messages
            .SelectMany(m => m.Contents)
            .OfType<TextReasoningContent>()
            .Any(c => !string.IsNullOrWhiteSpace(c.Text));
        string text = response.Text;
        return reasoningContent || Markers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));
    }
}
