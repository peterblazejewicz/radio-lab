// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using A2A;
using LabRadio.Contracts;
using LabRadio.Speech.Host.Agent;

namespace LabRadio.Speech.Host.Hosting;

/// <summary>Builds the hand-made agent card of contracts/a2a-speak.md "Agent card" from configuration.</summary>
internal static class AgentCardFactory
{
    /// <summary>Creates the card; the one interface is HTTP+JSON at the public base URL plus <see cref="SpeechEnvelope.AgentPath"/>.</summary>
    /// <param name="publicBaseUrl">The configured public base URL.</param>
    public static AgentCard Create(Uri publicBaseUrl) => new()
    {
        Name = SpeechAgent.AgentName,
        Description = "Speech agent of Lab Radio: renders English text with a synthetic voice and returns an audio id.",
        Version = "0.1.0",
        SupportedInterfaces =
        [
            new AgentInterface
            {
                Url = publicBaseUrl.ToString().TrimEnd('/') + SpeechEnvelope.AgentPath,
                ProtocolBinding = ProtocolBindingNames.HttpJson,
                ProtocolVersion = "1.0",
            },
        ],
        Capabilities = new AgentCapabilities { Streaming = false, PushNotifications = false },
        Skills =
        [
            new AgentSkill
            {
                Id = "speak",
                Name = "speak",
                Description = "Renders English text to stored audio; the reply holds the audio id and its duration.",
                Tags = ["tts", "english"],
            },
        ],
        DefaultInputModes = ["text/plain"],
        DefaultOutputModes = ["text/plain"],
    };
}
