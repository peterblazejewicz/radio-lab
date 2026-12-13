// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using A2A;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Speech;

/// <summary>How a speech call ended.</summary>
internal enum SpeechCallStatus
{
    /// <summary>The agent returned a result.</summary>
    Ok,

    /// <summary>The agent could not be reached or did not answer in time, after the one retry.</summary>
    Unavailable,

    /// <summary>The agent answered with a typed error, an HTTP error or an unreadable reply.</summary>
    Error,
}

/// <summary>The outcome of one <c>speak</c> call.</summary>
/// <param name="Status">How the call ended.</param>
/// <param name="Id">The audio id when <paramref name="Status"/> is <see cref="SpeechCallStatus.Ok"/>.</param>
/// <param name="Detail">The typed error code or the failure kind when the call failed; never a message or a path.</param>
/// <param name="Seconds">The length of the audio when <paramref name="Status"/> is <see cref="SpeechCallStatus.Ok"/>.</param>
internal sealed record SpeechCallResult(SpeechCallStatus Status, string? Id = null, string? Detail = null, double Seconds = 0);

/// <summary>Calls the speech agent over A2A (research.md R7): one retry for transport faults, a budget on the time provider.</summary>
internal sealed class SpeechClient
{
    /// <summary>The name of the HTTP client that carries the token and the call timeout.</summary>
    public const string HttpClientName = "speech-call";

    private readonly AIAgent _agent;
    private readonly DirectorSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<SpeechClient> _logger;

    /// <summary>Initializes a new instance of the <see cref="SpeechClient"/> class.</summary>
    /// <param name="http">The HTTP client; its timeout is the transport backstop and it sends the control token.</param>
    /// <param name="settings">The director settings.</param>
    /// <param name="time">The clock of the call budget.</param>
    /// <param name="logger">The logger.</param>
    public SpeechClient(HttpClient http, IOptions<DirectorSettings> settings, TimeProvider time, ILogger<SpeechClient> logger)
    {
        this._settings = settings.Value;
        this._time = time;
        this._logger = logger;

        // No card fetch: the interface URL comes from configuration (AGENTS.md 9.4).
        A2AAgent a2a = new(new A2AHttpJsonClient(new Uri(this._settings.SpeechBaseUrl, SpeechEnvelope.AgentPath), http));
        this._agent = a2a.AsBuilder().UseOpenTelemetry().Build();
    }

    /// <summary>Asks the speech agent to render a text.</summary>
    /// <param name="text">The text to read.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is not retried.</param>
    /// <returns>The outcome; transport faults and agent failures are results, not exceptions.</returns>
    public async Task<SpeechCallResult> SpeakAsync(string text, CancellationToken cancellationToken)
    {
        string key = BuildKey(text);
        ChatMessage message = new(ChatRole.User, SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Request(key, text)));
        AgentRunOptions options = new()
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [SpeechEnvelope.OpMetadataKey] = SpeechEnvelope.SpeakOp,
                [SpeechEnvelope.VersionMetadataKey] = SpeechEnvelope.CurrentVersion,
            },
        };

        using CancellationTokenSource budget = new(this._settings.CallBudget, this._time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                AgentSession session = await this._agent.CreateSessionAsync(linked.Token).ConfigureAwait(false);
                AgentResponse response = await this._agent.RunAsync(message, session, options, linked.Token).ConfigureAwait(false);
                return Interpret(response.Text, key);
            }
            catch (A2AException ex)
            {
                return new SpeechCallResult(SpeechCallStatus.Error, Detail: "a2a_" + ex.ErrorCode);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                if (attempt == 2 || budget.IsCancellationRequested)
                {
                    return new SpeechCallResult(SpeechCallStatus.Unavailable, Detail: ex.GetType().Name);
                }

                this._logger.LogWarning("Speech call attempt {Attempt} failed ({Failure}); retrying once with the same key.", attempt, ex.GetType().Name);
            }
        }
    }

    private static string BuildKey(string text)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return $"{SpeechEnvelope.SpeakOp}:{hash}:{Guid.NewGuid():N}";
    }

    private static SpeechCallResult Interpret(string json, string key)
    {
        if (!SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? reply) || reply.IdempotencyKey != key)
        {
            return new SpeechCallResult(SpeechCallStatus.Error, Detail: "invalid_reply");
        }

        return reply.Result is { } result
            ? new SpeechCallResult(SpeechCallStatus.Ok, Id: result.Id, Seconds: result.Seconds)
            : new SpeechCallResult(SpeechCallStatus.Error, Detail: JsonNamingPolicy.SnakeCaseLower.ConvertName(reply.Error!.Code.ToString()));
    }
}
