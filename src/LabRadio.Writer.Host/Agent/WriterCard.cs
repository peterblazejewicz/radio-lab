// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using A2A;
using LabRadio.Contracts;
using LabRadio.Shared.Personas;

namespace LabRadio.Writer.Host.Agent;

/// <summary>The agent card of the writer agent.</summary>
internal static class WriterCard
{
    private const string AgentVersion = "1.0.0";
    private const string TextMode = "text/plain";

    /// <summary>Creates the card: one HTTP+JSON interface, the callable skills of the host, no streaming and no push notifications.</summary>
    /// <param name="publicBaseUrl">The configured base URL under which other hosts reach this one.</param>
    /// <param name="skills">The callable skills of the persona cards of the host.</param>
    /// <returns>The card.</returns>
    public static AgentCard Create(Uri publicBaseUrl, IEnumerable<PersonaSkill> skills) => new()
    {
        Name = WriteEnvelope.AgentName,
        Description = "Restates the title of a news item as one or two spoken sentences, or translates a Japanese one into English.",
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
            .. skills.Select(skill => new AgentSkill
            {
                Id = skill.Name,
                Name = skill.Name,
                Description = skill.Description,
                Tags = ["news"],
            }),
        ],
        DefaultInputModes = [TextMode],
        DefaultOutputModes = [TextMode],
    };
}
