// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using A2A;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Writer;

/// <summary>The outcome of one item.</summary>
/// <param name="Text">The text, which can be empty; null when the item has none.</param>
/// <param name="Failure">The typed error code or the failure kind when there is no text; never a message, an address or a text.</param>
internal sealed record WriterCallResult(string? Text, string? Failure);

/// <summary>The outcome of the two translations of one headline.</summary>
/// <param name="First">The text of the translator, which can be empty; null on a failure.</param>
/// <param name="Second">The text of the writer host, empty when it was not asked because the first one is blank; null on a failure.</param>
/// <param name="Failure">The typed error code or the failure kind when a text is missing; never a message, an address or a text.</param>
internal sealed record TranslationCallResult(string? First, string? Second, string? Failure);

/// <summary>
/// Calls the writer agent over A2A, in the writer host and, for a Japanese headline, also in the translator: one retry after <c>Writer:RetryDelay</c> when the writer host or its model server gave no answer;
/// the call timeout, the retry delay and the item budget run on the time provider. Over all clients of the director each of the two hosts
/// has one title at a time, and a call to one does not wait for the other.
/// </summary>
internal sealed class WriterClient
{
    /// <summary>The name of the HTTP client of the calls and the health checks; it carries the token and has no timeout of its own.</summary>
    public const string HttpClientName = "writer";

    /// <summary>The failure of two translations by one model, which cannot check each other.</summary>
    private const string SameModelFile = "same_model_file";

    private const int Attempts = 2;

    private readonly AIAgent _writer;
    private readonly AIAgent? _translator;
    private readonly WriterClientSettings _settings;
    private readonly TimeProvider _time;
    private readonly CallLocks _locks;
    private readonly ILogger<WriterClient> _logger;

    /// <summary>Initializes a new instance of the <see cref="WriterClient"/> class.</summary>
    /// <param name="http">The HTTP client; it sends the control token and follows no redirect.</param>
    /// <param name="settings">The settings of the calls.</param>
    /// <param name="time">The clock of the call timeout, the retry delay and the item budget.</param>
    /// <param name="locks">The locks that every client of the director shares.</param>
    /// <param name="logger">The logger.</param>
    public WriterClient(HttpClient http, IOptions<WriterClientSettings> settings, TimeProvider time, CallLocks locks, ILogger<WriterClient> logger)
    {
        this._settings = settings.Value;
        this._time = time;
        this._locks = locks;
        this._logger = logger;

        this._writer = AgentAt(this._settings.BaseUrl);
        this._translator = this._settings.TranslatorBaseUrl is { } translator ? AgentAt(translator) : null;

        // No card fetch: the interface URL comes from configuration.
        AIAgent AgentAt(Uri baseUrl) => new A2AAgent(new A2AHttpJsonClient(new Uri(baseUrl, WriteEnvelope.AgentPath), http)).WithCallTelemetry();
    }

    /// <summary>Asks the writer agent for the text of one item.</summary>
    /// <param name="itemId">The item id, for the log only.</param>
    /// <param name="title">The title.</param>
    /// <param name="resumed">Whether the run takes up an interrupted preparation: a recorded reply may then answer the first call too.</param>
    /// <param name="newsroom">The reports of the work for the block.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation propagates and is not retried.</param>
    /// <returns>The outcome; every fault of the call but the caller's cancellation is a result, not an exception.</returns>
    public async Task<WriterCallResult> WriteAsync(string itemId, string title, bool resumed, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        (WriteResult? result, string? failure) = await this.AskAsync(newsroom, PersonaId.NewsWriting, this._writer, this._locks.Writing, WriteEnvelope.WriteOp, itemId, title, resumed, cancellationToken).ConfigureAwait(false);
        return new WriterCallResult(result?.Text, failure);
    }

    /// <summary>
    /// Asks the translator for the English text of a Japanese headline and then the writer host, one call at a time, each within the limits
    /// of <see cref="WriteAsync"/>. The writer host is not asked when the translator gave no text, because the headline needs both.
    /// </summary>
    /// <param name="itemId">The item id, for the log only.</param>
    /// <param name="title">The headline.</param>
    /// <param name="resumed">Whether the run takes up an interrupted preparation: a recorded reply may then answer the first call too.</param>
    /// <param name="newsroom">The reports of the work for the block.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation propagates and is not retried.</param>
    /// <returns>The outcome; every fault of a call but the caller's cancellation is a result, not an exception.</returns>
    public async Task<TranslationCallResult> TranslateAsync(string itemId, string title, bool resumed, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        // A headline comes only from the feed that needs the address of the translator, so the agent is there.
        (WriteResult? first, string? failure) = await this.AskAsync(newsroom, PersonaId.Translation, this._translator!, this._locks.Translation, WriteEnvelope.TranslateOp, itemId, title, resumed, cancellationToken).ConfigureAwait(false);
        if (first is null)
        {
            return new TranslationCallResult(null, null, failure);
        }

        if (string.IsNullOrWhiteSpace(first.Text))
        {
            return new TranslationCallResult(first.Text, string.Empty, null);
        }

        (WriteResult? second, failure) = await this.AskAsync(newsroom, PersonaId.Translation, this._writer, this._locks.Writing, WriteEnvelope.TranslateOp, itemId, title, resumed, cancellationToken).ConfigureAwait(false);
        if (second?.ModelFile == first.ModelFile)
        {
            failure = SameModelFile;
        }

        return failure is null ? new TranslationCallResult(first.Text, second!.Text, null) : new TranslationCallResult(null, null, failure);
    }

    /// <summary>
    /// Asks one agent for the text of one title, after every earlier title of its host has ended. That is one piece of work of the persona,
    /// the wait included: it fails without a text, and a blank text, which the checks drop, is none that it passes on.
    /// </summary>
    /// <returns>The result, or the failure when there is none.</returns>
    private async Task<(WriteResult? Result, string? Failure)> AskAsync(NewsroomReports newsroom, PersonaId persona, AIAgent agent, SemaphoreSlim turn, string op, string itemId, string title, bool resumed, CancellationToken cancellationToken)
    {
        using PersonaWork work = newsroom.Begin(persona);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.AskInTurnAsync(work, agent, op, itemId, title, resumed, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Asks one agent for the text of one title, with the one retry, within the item budget, which starts here.</summary>
    /// <returns>The result, or the failure when there is none.</returns>
    private async Task<(WriteResult? Result, string? Failure)> AskInTurnAsync(PersonaWork work, AIAgent agent, string op, string itemId, string title, bool resumed, CancellationToken cancellationToken)
    {
        string key = AgentCalls.NewKey(op, title);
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
                WriteEnvelope? reply = await this.CallAsync(agent, WriteEnvelope.Request(op, key, title, allowRecorded: resumed || attempt > 1), bounded.Token).ConfigureAwait(false);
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

                    work.Add(string.IsNullOrWhiteSpace(result.Text) ? 0 : 1);
                    work.Done();
                    return (result, null);
                }

                failure = reply?.Error is { } error ? RecordJson.NameOf(error.Code) : AgentCalls.InvalidReply;
                noAnswer = reply?.Error?.Code is WriteErrorCode.ModelUnreachable or WriteErrorCode.ModelTimeout;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (itemBudget.IsCancellationRequested)
            {
                this._logger.LogWarning("Writer call for item {ItemId} ended at {Key}.", itemId, WriterClientSettings.ItemBudgetKey);
                return (null, ex.GetType().Name);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                failure = ex.GetType().Name;
                noAnswer = true;
            }
            catch (A2AException ex)
            {
                failure = AgentCalls.FailureOf(ex);
            }
            catch (Exception ex)
            {
                // A reply that is not a valid A2A reply; any other fault keeps its type name, so a director bug stays visible in the log.
                failure = ex is JsonException or NotSupportedException or InvalidOperationException ? AgentCalls.InvalidReply : ex.GetType().Name;
            }

            this._logger.LogWarning("Writer call attempt {Attempt} for item {ItemId} failed ({Failure}).", attempt, itemId, failure);
            if (!noAnswer || attempt == Attempts)
            {
                return (null, failure);
            }
        }
    }

    /// <summary>Sends one call, which ends at the call timeout.</summary>
    /// <returns>The reply; null when it is not a valid one or answers another key or operation.</returns>
    private async Task<WriteEnvelope?> CallAsync(AIAgent agent, WriteEnvelope request, CancellationToken cancellationToken)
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
        AgentSession session = await agent.CreateSessionAsync(bounded.Token).ConfigureAwait(false);
        AgentResponse response = await agent.RunAsync(message, session, options, bounded.Token).ConfigureAwait(false);
        return WriteEnvelopeCodec.TryParseReply(response.Text, out WriteEnvelope? reply) && reply.IdempotencyKey == request.IdempotencyKey && Answers(reply, request.Op) ? reply : null;
    }

    /// <summary>Whether a reply is under the operation of the request; a host that does not have the operation says so under <c>write</c>.</summary>
    private static bool Answers(WriteEnvelope reply, string op) =>
        reply.Op == op || reply is { Op: WriteEnvelope.WriteOp, Error.Code: WriteErrorCode.UnsupportedOp };
}
