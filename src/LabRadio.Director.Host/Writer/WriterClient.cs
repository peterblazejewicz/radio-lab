// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using A2A;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Writer;

/// <summary>The outcome of one item.</summary>
/// <param name="Text">The text, which can be empty; null when the item has none.</param>
/// <param name="Failure">The typed error code or the failure kind when there is no text; never a message, an address or a text.</param>
internal sealed record WriterCallResult(string? Text, string? Failure);

/// <summary>
/// Calls the writer agent over A2A: one retry after <c>Writer:RetryDelay</c> when the writer host or its model server gave no answer;
/// the call timeout, the retry delay and the item budget run on the time provider.
/// </summary>
internal sealed class WriterClient
{
    /// <summary>The name of the HTTP client of the calls and the health checks; it carries the token and has no timeout of its own.</summary>
    public const string HttpClientName = "writer";

    /// <summary>The failure of a reply that does not parse, is not a valid A2A reply, fails validation or does not echo the idempotency key.</summary>
    private const string InvalidReplyFailure = "invalid_reply";

    private const int Attempts = 2;

    private readonly AIAgent _agent;
    private readonly WriterClientSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<WriterClient> _logger;

    /// <summary>Initializes a new instance of the <see cref="WriterClient"/> class.</summary>
    /// <param name="http">The HTTP client; it sends the control token and follows no redirect.</param>
    /// <param name="settings">The settings of the calls.</param>
    /// <param name="time">The clock of the call timeout, the retry delay and the item budget.</param>
    /// <param name="logger">The logger.</param>
    public WriterClient(HttpClient http, IOptions<WriterClientSettings> settings, TimeProvider time, ILogger<WriterClient> logger)
    {
        this._settings = settings.Value;
        this._time = time;
        this._logger = logger;

        // No card fetch: the interface URL comes from configuration.
        A2AAgent a2a = new(new A2AHttpJsonClient(new Uri(this._settings.BaseUrl, WriteEnvelope.AgentPath), http));
        this._agent = a2a.AsBuilder().UseLabRadioTelemetry().Use(RunWithoutRemoteMessageAsync, runStreamingFunc: null).Build();
    }

    /// <summary>Asks the writer agent for the text of one item.</summary>
    /// <param name="itemId">The item id, for the log only.</param>
    /// <param name="title">The title.</param>
    /// <param name="resumed">Whether the run takes up an interrupted preparation: a recorded reply may then answer the first call too.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation propagates and is not retried.</param>
    /// <returns>The outcome; every fault of the call but the caller's cancellation is a result, not an exception.</returns>
    public async Task<WriterCallResult> WriteAsync(string itemId, string title, bool resumed, CancellationToken cancellationToken)
    {
        string key = BuildKey(title);
        using CancellationTokenSource itemBudget = new(this._settings.ItemBudget, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, itemBudget.Token);
        for (int attempt = 1; ; attempt++)
        {
            string failure;
            bool noAnswer = false;
            try
            {
                if (attempt > 1)
                {
                    await Task.Delay(this._settings.RetryDelay, this._time, bounded.Token).ConfigureAwait(false);
                }

                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Writer call attempt {Attempt} for item {ItemId}, key {IdempotencyKey}.", attempt, itemId, key);
                }

                // The reply to the first call can be lost after the writer host recorded it, so the retry may be answered from the record.
                WriteEnvelope? reply = await this.CallAsync(WriteEnvelope.Request(key, title, allowRecorded: resumed || attempt > 1), bounded.Token).ConfigureAwait(false);
                if (reply?.Result is { } result)
                {
                    if (this._logger.IsEnabled(LogLevel.Information))
                    {
                        this._logger.LogInformation(
                            "Item {ItemId} written: prompt {PromptSha256}, model file {ModelFile}, source {Source}, recorded {Recorded}.",
                            itemId,
                            result.PromptSha256,
                            result.ModelFile,
                            RecordJson.NameOf(result.Source),
                            result.Recorded);
                    }

                    return new WriterCallResult(result.Text, null);
                }

                failure = reply?.Error is { } error ? RecordJson.NameOf(error.Code) : InvalidReplyFailure;
                noAnswer = reply?.Error?.Code is WriteErrorCode.ModelUnreachable or WriteErrorCode.ModelTimeout;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (itemBudget.IsCancellationRequested)
            {
                this._logger.LogWarning("Writer call for item {ItemId} ended at {Key}.", itemId, WriterClientSettings.ItemBudgetKey);
                return new WriterCallResult(null, ex.GetType().Name);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                failure = ex.GetType().Name;
                noAnswer = true;
            }
            catch (A2AException ex)
            {
                failure = "a2a_" + ex.ErrorCode;
            }
            catch (Exception ex)
            {
                // A reply that is not a valid A2A reply; any other fault keeps its type name, so a director bug stays visible in the log.
                failure = ex is JsonException or NotSupportedException or InvalidOperationException ? InvalidReplyFailure : ex.GetType().Name;
            }

            this._logger.LogWarning("Writer call attempt {Attempt} for item {ItemId} failed ({Failure}).", attempt, itemId, failure);
            if (!noAnswer || attempt == Attempts)
            {
                return new WriterCallResult(null, failure);
            }
        }
    }

    /// <summary>
    /// Runs the call and keeps only the code of an A2A error: its message can hold the body that the other side sent, and the telemetry
    /// writes the message of a failed call into the span.
    /// </summary>
    private static async Task<AgentResponse> RunWithoutRemoteMessageAsync(IEnumerable<ChatMessage> messages, AgentSession? session, AgentRunOptions? options, AIAgent agent, CancellationToken cancellationToken)
    {
        try
        {
            return await agent.RunAsync(messages, session, options, cancellationToken).ConfigureAwait(false);
        }
        catch (A2AException ex)
        {
            throw new A2AException("The writer host answered with an A2A error.", ex.ErrorCode);
        }
    }

    private static string BuildKey(string title)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(title)));
        return $"{WriteEnvelope.WriteOp}:{hash}:{Guid.NewGuid():N}";
    }

    /// <summary>Sends one call, which ends at the call timeout.</summary>
    /// <returns>The reply; null when it is not a valid one or answers another key.</returns>
    private async Task<WriteEnvelope?> CallAsync(WriteEnvelope request, CancellationToken cancellationToken)
    {
        ChatMessage message = new(ChatRole.User, WriteEnvelopeCodec.Serialize(request));
        AgentRunOptions options = new()
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [SpeechEnvelope.OpMetadataKey] = request.Op,
                [SpeechEnvelope.VersionMetadataKey] = request.Version,
            },
        };

        using CancellationTokenSource callTimeout = new(this._settings.CallTimeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, callTimeout.Token);
        AgentSession session = await this._agent.CreateSessionAsync(bounded.Token).ConfigureAwait(false);
        AgentResponse response = await this._agent.RunAsync(message, session, options, bounded.Token).ConfigureAwait(false);
        return WriteEnvelopeCodec.TryParseReply(response.Text, out WriteEnvelope? reply) && reply.IdempotencyKey == request.IdempotencyKey ? reply : null;
    }
}
