// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using A2A;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host;

/// <summary>What the director's calls to an agent in another host share: the key, the names of the failures and the telemetry.</summary>
internal static class AgentCalls
{
    /// <summary>The failure of a reply that does not parse, is not a valid A2A reply, fails validation or does not echo the idempotency key.</summary>
    public const string InvalidReply = "invalid_reply";

    /// <summary>Makes the idempotency key of a new call: the operation, the hash of the text and a random part.</summary>
    /// <param name="op">The operation.</param>
    /// <param name="text">The text of the request.</param>
    /// <returns>The key.</returns>
    public static string NewKey(string op, string text) =>
        $"{op}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}:{Guid.NewGuid():N}";

    /// <summary>Names an A2A error by its code; its message can hold text of the other side.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The name of the failure.</returns>
    public static string FailureOf(A2AException error) => "a2a_" + error.ErrorCode;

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
