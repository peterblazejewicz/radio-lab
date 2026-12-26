// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using A2A;
using LabRadio.Contracts;

namespace LabRadio.Writer.Host.Agent;

/// <summary>The agent card of the writer agent.</summary>
internal static class WriterCard
{
    private const string AgentVersion = "1.0.0";
    private const string TextMode = "text/plain";

    /// <summary>Creates the card: one HTTP+JSON interface, one skill, no streaming and no push notifications.</summary>
    /// <param name="publicBaseUrl">The configured base URL under which other hosts reach this one.</param>
    /// <returns>The card.</returns>
    public static AgentCard Create(Uri publicBaseUrl) => new()
    {
        Name = WriteEnvelope.AgentName,
        Description = "Restates the title of a news item as one or two spoken sentences.",
        Version = AgentVersion,
        SupportedInterfaces =
        [
            new AgentInterface
            {
                Url = new Uri(publicBaseUrl, WriteEnvelope.AgentPath).ToString(),
                ProtocolBinding = ProtocolBindingNames.HttpJson,
            },
        ],
        Capabilities = new AgentCapabilities { Streaming = false, PushNotifications = false },
        Skills =
        [
            new AgentSkill
            {
                Id = WriteEnvelope.WriteOp,
                Name = WriteEnvelope.WriteOp,
                Description = "Writes the text of one news title; the request and the reply are JSON envelopes in one text part.",
                Tags = ["news"],
            },
        ],
        DefaultInputModes = [TextMode],
        DefaultOutputModes = [TextMode],
    };
}
