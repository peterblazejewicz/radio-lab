// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Agents.AI;

namespace LabRadio.ServiceDefaults.Telemetry;

/// <summary>Telemetry of an agent without the text that it reads or writes.</summary>
public static class AgentTelemetryExtensions
{
    /// <summary>
    /// Adds the library's agent telemetry with the capture of text turned off in code, for the span of the agent and that of its chat
    /// call. This wins over <c>OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT</c>, which would otherwise turn the capture on.
    /// </summary>
    /// <param name="builder">The agent builder.</param>
    /// <returns>The builder.</returns>
    public static AIAgentBuilder UseLabRadioTelemetry(this AIAgentBuilder builder) =>
        builder.UseOpenTelemetry(configure: agent => agent.EnableSensitiveData = false);
}
