// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Writer.Host.Replay;

/// <summary>
/// The marks of a reply, its origin and whether the corpus holds it. The chat client that answers sets them in the additional
/// properties of its response, which the response of the agent takes over.
/// </summary>
internal static class ReplyMarks
{
    private const string OriginKey = "origin";
    private const string RecordedKey = "recorded";

    /// <summary>Marks a chat response.</summary>
    /// <param name="response">The response.</param>
    /// <param name="source">Where the reply came from.</param>
    /// <param name="recorded">Whether the corpus holds the reply.</param>
    public static void Set(ChatResponse response, WriteSource source, bool recorded)
    {
        response.AdditionalProperties ??= [];
        response.AdditionalProperties[OriginKey] = source;
        response.AdditionalProperties[RecordedKey] = recorded;
    }

    /// <summary>Reads the marks of an agent response; a missing one is a fault and has no default.</summary>
    /// <param name="response">The response of the agent.</param>
    /// <returns>The marks.</returns>
    public static (WriteSource Source, bool Recorded) Read(AgentResponse response) =>
        response.AdditionalProperties is { } properties
        && properties.TryGetValue(OriginKey, out WriteSource source)
        && properties.TryGetValue(RecordedKey, out bool recorded)
            ? (source, recorded)
            : throw new InvalidOperationException("The reply does not carry its origin and its recorded mark.");
}
