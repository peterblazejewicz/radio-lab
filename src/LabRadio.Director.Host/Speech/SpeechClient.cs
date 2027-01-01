// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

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
/// <param name="ErrorCode">The code of a typed error of the agent; null for every other outcome.</param>
internal sealed record SpeechCallResult(SpeechCallStatus Status, string? Id = null, string? Detail = null, double Seconds = 0, SpeechErrorCode? ErrorCode = null);

/// <summary>
/// Calls the speech agent over A2A, one text at a time over all clients of the host: one retry for transport faults and timeouts; the call
/// timeout and the budget run on the time provider.
/// </summary>
internal sealed class SpeechClient
{
    /// <summary>The name of the HTTP client that carries the token; it has no timeout of its own.</summary>
    public const string HttpClientName = "speech-call";

    /// <summary>The failure detail of a reply whose seconds are above the segment limit.</summary>
    private const string InvalidSecondsDetail = "invalid_seconds";

    private readonly AIAgent _agent;
    private readonly DirectorSettings _settings;
    private readonly TimeProvider _time;
    private readonly CallLocks _locks;
    private readonly ILogger<SpeechClient> _logger;

    /// <summary>Initializes a new instance of the <see cref="SpeechClient"/> class.</summary>
    /// <param name="http">The HTTP client; it sends the control token.</param>
    /// <param name="settings">The director settings.</param>
    /// <param name="time">The clock of the call timeout and the call budget.</param>
    /// <param name="locks">The locks that every client of the host shares.</param>
    /// <param name="logger">The logger.</param>
    public SpeechClient(HttpClient http, IOptions<DirectorSettings> settings, TimeProvider time, CallLocks locks, ILogger<SpeechClient> logger)
    {
        this._settings = settings.Value;
        this._time = time;
        this._locks = locks;
        this._logger = logger;

        // No card fetch: the interface URL comes from configuration.
        A2AAgent a2a = new(new A2AHttpJsonClient(new Uri(this._settings.SpeechBaseUrl, SpeechEnvelope.AgentPath), http));
        this._agent = a2a.WithCallTelemetry();
    }

    /// <summary>Asks the speech agent to render a text, after every earlier text has ended; the call budget starts after that wait.</summary>
    /// <param name="text">The text to read.</param>
    /// <param name="cancellationToken">The caller's token, which also ends the wait; its cancellation is not retried.</param>
    /// <returns>The outcome; while the caller's token is not cancelled, transport faults and agent failures are results, not exceptions.</returns>
    public async Task<SpeechCallResult> SpeakAsync(string text, CancellationToken cancellationToken)
    {
        await this._locks.Speech.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.SpeakInTurnAsync(text, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._locks.Speech.Release();
        }
    }

    private async Task<SpeechCallResult> SpeakInTurnAsync(string text, CancellationToken cancellationToken)
    {
        string key = AgentCalls.NewKey(SpeechEnvelope.SpeakOp, text);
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
                using CancellationTokenSource callTimeout = new(this._settings.CallTimeout, this._time);
                using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, callTimeout.Token);
                AgentSession session = await this._agent.CreateSessionAsync(bounded.Token).ConfigureAwait(false);
                AgentResponse response = await this._agent.RunAsync(message, session, options, bounded.Token).ConfigureAwait(false);
                return this.Interpret(response.Text, key);
            }
            catch (A2AException ex)
            {
                string detail = AgentCalls.FailureOf(ex);
                this._logger.LogError("Speech call failed ({Failure}); counted as a failed speak.", detail);
                return new SpeechCallResult(SpeechCallStatus.Error, Detail: detail);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
            {
                if (attempt == 2 || budget.IsCancellationRequested)
                {
                    return new SpeechCallResult(SpeechCallStatus.Unavailable, Detail: ex.GetType().Name);
                }

                this._logger.LogWarning("Speech call attempt {Attempt} failed ({Failure}); retrying once with the same key.", attempt, ex.GetType().Name);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // A reply that does not parse or is not a valid A2A reply is not retried; any other fault keeps its type name, so a
                // director bug stays visible in the log and the segment reason.
                string detail = ex is JsonException or NotSupportedException or InvalidOperationException ? AgentCalls.InvalidReply : ex.GetType().Name;
                this._logger.LogError("Speech call failed ({Failure}); counted as a failed speak.", ex.GetType().Name);
                return new SpeechCallResult(SpeechCallStatus.Error, Detail: detail);
            }
        }
    }

    private SpeechCallResult Interpret(string json, string key)
    {
        if (!SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? reply) || reply.IdempotencyKey != key)
        {
            return new SpeechCallResult(SpeechCallStatus.Error, Detail: AgentCalls.InvalidReply);
        }

        if (reply.Result is not { } result)
        {
            return new SpeechCallResult(SpeechCallStatus.Error, Detail: RecordJson.NameOf(reply.Error!.Code), ErrorCode: reply.Error.Code);
        }

        // Every speak use passes here, so audio longer than the limit is neither downloaded nor indexed.
        if (!this._settings.AllowsSegment(result.Seconds))
        {
            this._logger.LogWarning("Speech reply of {Seconds} s is outside (0 s, {Key}]; counted as a failed speak.", result.Seconds, DirectorSettings.SegmentLimitKey);
            return new SpeechCallResult(SpeechCallStatus.Error, Detail: InvalidSecondsDetail);
        }

        return new SpeechCallResult(SpeechCallStatus.Ok, Id: result.Id, Seconds: result.Seconds);
    }
}
