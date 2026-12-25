// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using A2A;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host;

/// <summary>Telemetry of the director's calls to an agent in another host.</summary>
internal static class AgentCallTelemetryExtensions
{
    /// <summary>
    /// Adds the agent telemetry to a remote agent. The span of a failed call holds a fixed message: the message of an A2A error can hold
    /// the body that the other side sent, and the telemetry writes the message of the exception into the span. So the message is
    /// replaced below the telemetry.
    /// </summary>
    /// <param name="agent">The remote agent.</param>
    /// <returns>The agent with telemetry.</returns>
    public static AIAgent WithCallTelemetry(this A2AAgent agent) =>
        agent.AsBuilder().UseLabRadioTelemetry().Use(RunWithoutRemoteMessageAsync, runStreamingFunc: null).Build();

    private static async Task<AgentResponse> RunWithoutRemoteMessageAsync(IEnumerable<ChatMessage> messages, AgentSession? session, AgentRunOptions? options, AIAgent agent, CancellationToken cancellationToken)
    {
        try
        {
            return await agent.RunAsync(messages, session, options, cancellationToken).ConfigureAwait(false);
        }
        catch (A2AException ex)
        {
            throw new A2AException("The host of the agent answered with an A2A error.", ex.ErrorCode);
        }
    }
}
