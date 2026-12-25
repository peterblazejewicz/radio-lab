// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ClientModel;
using System.ClientModel.Primitives;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Writer.Host.Configuration;
using LabRadio.Writer.Host.Model;
using LabRadio.Writer.Host.Replay;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace LabRadio.Writer.Host.Agent;

/// <summary>
/// Writes the text of one title at a time, with a <see cref="ChatClientAgent"/> over the OpenAI-compatible model server or from the
/// replay corpus. There is no retry; one limit covers the wait for an earlier call and the model call. The instance holds the lock, so
/// a host has one instance.
/// </summary>
internal sealed class WriterService : IDisposable
{
    /// <summary>The name of the agent over the model, which its span shows beside that of the agent that the host serves.</summary>
    private const string ModelAgentName = "labradio.writer.model";

    /// <summary>The sampling seed of every request: the value the writer quality gate was measured with.</summary>
    private const long Seed = 42;

    /// <summary>The sampling temperature of every request: the value the writer quality gate was measured with.</summary>
    private const float Temperature = 0;

    private const string ApiPath = "v1";

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly AIAgent _agent;
    private readonly AIAgent _corpusFirstAgent;
    private readonly WriterPrompt _prompt;
    private readonly ModelSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<WriterService> _logger;

    /// <summary>Initializes a new instance of the <see cref="WriterService"/> class.</summary>
    /// <param name="http">The HTTP client of the model server; it has no timeout of its own.</param>
    /// <param name="prompt">The frozen prompt.</param>
    /// <param name="corpus">The replay corpus: written in <c>live</c> mode, read in <c>replay</c> mode and when a request allows it.</param>
    /// <param name="settings">The model settings.</param>
    /// <param name="time">The clock of the limit and of the record time.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public WriterService(HttpClient http, WriterPrompt prompt, ReplayCorpus corpus, IOptions<ModelSettings> settings, TimeProvider time, ILoggerFactory loggerFactory)
    {
        this._settings = settings.Value;
        this._prompt = prompt;
        this._time = time;
        this._logger = loggerFactory.CreateLogger<WriterService>();

        IChatClient chat;
        IChatClient corpusFirst;
        if (this._settings.Mode == ModelSettings.ReplayMode)
        {
            chat = new ReplayChatClient(corpus, prompt.Hash, this._settings.File);
            corpusFirst = chat;
        }
        else
        {
            OpenAIClientOptions options = new()
            {
                Endpoint = new Uri(this._settings.BaseUrl, ApiPath),
                NetworkTimeout = Timeout.InfiniteTimeSpan,
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http),
            };
            IChatClient adapter = new ChatClient(this._settings.File, new ApiKeyCredential(this._settings.ApiKey), options).AsIChatClient();
            chat = new RecordingChatClient(new ModelFaultChatClient(adapter), corpus, prompt.Hash, this._settings.File, time, loggerFactory.CreateLogger<RecordingChatClient>());

            // The corpus sits outside the recording client, so a reply it gives is not recorded again.
            corpusFirst = new ReplayChatClient(corpus, prompt.Hash, this._settings.File, chat);
        }

        this._agent = BuildAgent(chat);
        this._corpusFirstAgent = BuildAgent(corpusFirst);

        AIAgent BuildAgent(IChatClient client) =>
            new ChatClientAgent(client, instructions: prompt.Instructions, name: ModelAgentName, loggerFactory: loggerFactory)
                .AsBuilder()
                .UseLabRadioTelemetry()
                .Build();
    }

    /// <summary>Writes the text of one title, after every earlier call has ended.</summary>
    /// <param name="idempotencyKey">The key of the call, for the reply and the log; it does not find a record.</param>
    /// <param name="payload">The title, and whether a recorded reply may answer.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is the only exception that leaves this method.</param>
    /// <returns>The reply envelope: the result, or the typed error of the failure.</returns>
    public async Task<WriteEnvelope> WriteAsync(string idempotencyKey, WritePayload payload, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._settings.CallTimeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        bool hasTurn = false;
        try
        {
            await this._turn.WaitAsync(bounded.Token).ConfigureAwait(false);
            hasTurn = true;
            return await this.CallAsync(idempotencyKey, payload, bounded.Token).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Whatever the call ended with: nobody waits for the reply.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception) when (limit.IsCancellationRequested)
        {
            string place = hasTurn ? "the model call" : "the wait for an earlier call";
            return this.Failure(idempotencyKey, WriteErrorCode.ModelTimeout, $"{ModelSettings.CallTimeoutKey} ended in {place}");
        }
        catch (ModelFaultException ex)
        {
            WriteErrorCode code = ex.Kind switch
            {
                ModelFaultKind.Unreachable => WriteErrorCode.ModelUnreachable,
                ModelFaultKind.Timeout => WriteErrorCode.ModelTimeout,
                _ => WriteErrorCode.ModelError,
            };
            return this.Failure(idempotencyKey, code, ex.Cause);
        }
        catch (ReplayMissException ex)
        {
            return this.Failure(idempotencyKey, WriteErrorCode.ReplayMiss, "replay key " + ex.Key);
        }
        catch (Exception ex)
        {
            return this.Failure(idempotencyKey, WriteErrorCode.ModelError, ex.GetType().Name);
        }
        finally
        {
            if (hasTurn)
            {
                this._turn.Release();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._turn.Dispose();

    private async Task<WriteEnvelope> CallAsync(string idempotencyKey, WritePayload payload, CancellationToken cancellationToken)
    {
        WriterInput input = WriterInput.Build(payload.Title, this._prompt);
        ChatClientAgentRunOptions options = new(new ChatOptions
        {
            Temperature = Temperature,
            Seed = Seed,
            MaxOutputTokens = this._settings.MaxOutputTokens,
        });

        // A null session makes a new session per call: no history.
        AIAgent agent = payload.AllowRecorded ? this._corpusFirstAgent : this._agent;
        AgentResponse response = await agent.RunAsync(input.UserMessage, session: null, options, cancellationToken).ConfigureAwait(false);
        if (ReasoningCheck.HasReasoning(response))
        {
            return this.Failure(idempotencyKey, WriteErrorCode.Reasoning, "reasoning in the reply");
        }

        (WriteSource source, bool recorded) = ReplyMarks.Read(response);
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation(
                "Write call {IdempotencyKey} answered: source {Source}, recorded {Recorded}, replay key {ReplayKey}.",
                idempotencyKey,
                RecordJson.NameOf(source),
                recorded,
                ReplayCorpus.Key(this._prompt.Hash, input.UserMessage, this._settings.File));
        }

        return WriteEnvelope.Success(idempotencyKey, new WriteResult(response.Text, this._prompt.Hash, this._settings.File, source, recorded));
    }

    private WriteEnvelope Failure(string idempotencyKey, WriteErrorCode code, string cause)
    {
        this._logger.LogWarning("Write call {IdempotencyKey} failed: {Code} ({Cause}).", idempotencyKey, RecordJson.NameOf(code), cause);
        return WriteEnvelope.Failure(idempotencyKey, code);
    }
}
