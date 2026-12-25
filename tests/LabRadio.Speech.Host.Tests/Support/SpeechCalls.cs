// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using A2A;
using LabRadio.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;

namespace LabRadio.Speech.Host.Tests.Support;

/// <summary>Calls the speech agent over A2A HTTP+JSON, as the director does.</summary>
internal static class SpeechCalls
{
    /// <summary>Builds an A2A client agent for <c>/speech</c> on the client's base address.</summary>
    public static AIAgent CreateAgent(HttpClient client) =>
        new A2AAgent(new A2AHttpJsonClient(new Uri(client.BaseAddress!, SpeechEnvelope.AgentPath), client));

    /// <summary>Sends one text part with the given metadata and returns the text of the reply.</summary>
    public static async Task<string> SendAsync(AIAgent agent, string textPart, AdditionalPropertiesDictionary? metadata)
    {
        AgentRunOptions options = new() { AdditionalProperties = metadata };
        AgentResponse response = await agent.RunAsync(
            [new ChatMessage(ChatRole.User, [new TextContent(textPart)])],
            session: null,
            options,
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<TextContent>()).Text;
    }

    /// <summary>Sends a valid <c>speak</c> request with matching metadata and returns the parsed reply.</summary>
    public static async Task<SpeechEnvelope> SpeakAsync(AIAgent agent, string text, string key = "test-key-1")
    {
        string json = SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Request(key, text));
        AdditionalPropertiesDictionary metadata = new() { [SpeechEnvelope.OpMetadataKey] = SpeechEnvelope.SpeakOp, [SpeechEnvelope.VersionMetadataKey] = SpeechEnvelope.CurrentVersion };
        string reply = await SendAsync(agent, json, metadata).ConfigureAwait(false);
        Assert.True(SpeechEnvelopeCodec.TryParseReply(reply, out SpeechEnvelope? envelope), reply);
        return envelope;
    }

    /// <summary>True when the exception is the A2A client's refusal (any transport or protocol failure).</summary>
    public static bool IsRefused(Exception ex) => ex is A2AException or HttpRequestException;
}
