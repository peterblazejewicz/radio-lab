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
using ChatClient = OpenAI.Chat.ChatClient;

namespace LabRadio.Writer.Host.Agent;

/// <summary>
/// Writes the text of one title or translates it, one call at a time, with a <see cref="ChatClientAgent"/> over the model server or from
/// the replay corpus. The role gives the operations, their prompts and the route of the model server. There is no retry; one limit covers
/// the wait for an earlier call and the model call. The instance holds the lock, so a host has one instance.
/// </summary>
internal sealed class WriterService : IDisposable
{
    /// <summary>The name of the agent over the model, which its span shows beside that of the agent that the host serves.</summary>
    private const string ModelAgentName = "labradio.writer.model";

    /// <summary>The sampling seed of every request: the value the quality gates were measured with.</summary>
    private const long Seed = 42;

    /// <summary>The sampling temperature of every request: the value the quality gates were measured with.</summary>
    private const float Temperature = 0;

    private const string ApiPath = "v1";

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Dictionary<string, Operation> _operations;
    private readonly ModelSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<WriterService> _logger;

    /// <summary>Initializes a new instance of the <see cref="WriterService"/> class.</summary>
    /// <param name="http">The HTTP client of the model server; it has no timeout of its own.</param>
    /// <param name="prompts">The frozen prompts by operation.</param>
    /// <param name="encoder">The encoder of the first translation model, or null for a model with the chat route.</param>
    /// <param name="corpus">The replay corpus: written in <c>live</c> mode, read in <c>replay</c> mode and when a request allows it.</param>
    /// <param name="settings">The model settings.</param>
    /// <param name="time">The clock of the limit and of the record time.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public WriterService(HttpClient http, IReadOnlyDictionary<string, WriterPrompt> prompts, UnigramEncoder? encoder, ReplayCorpus corpus, IOptions<ModelSettings> settings, TimeProvider time, ILoggerFactory loggerFactory)
    {
        this._settings = settings.Value;
        this._time = time;
        this._logger = loggerFactory.CreateLogger<WriterService>();

        this._operations = prompts.ToDictionary(entry => entry.Key, entry => CreateOperation(entry.Value), StringComparer.Ordinal);

        Operation CreateOperation(WriterPrompt prompt)
        {
            if (this._settings.Mode == ModelSettings.ReplayMode)
            {
                AIAgent agent = CreateAgent(new ReplayChatClient(corpus, prompt.Hash, this._settings.File));
                return new Operation(prompt, agent, agent);
            }

            IChatClient model = encoder is null ? this.CreateChatRoute(http) : new CompletionChatClient(http, encoder, prompt.UserTemplate, this._settings);
            RecordingChatClient chat = new(new ModelFaultChatClient(model), corpus, prompt.Hash, this._settings.File, time, loggerFactory.CreateLogger<RecordingChatClient>());

            // The corpus sits outside the recording client, so a reply it gives is not recorded again.
            return new Operation(prompt, CreateAgent(chat), CreateAgent(new ReplayChatClient(corpus, prompt.Hash, this._settings.File, chat)));

            AIAgent CreateAgent(IChatClient client) =>
                new ChatClientAgent(client, instructions: prompt.Instructions, name: ModelAgentName, loggerFactory: loggerFactory)
                    .AsBuilder()
                    .UseLabRadioTelemetry()
                    .Build();
        }
    }

    /// <summary>Gets the operations of the host.</summary>
    public IReadOnlyCollection<string> Ops => this._operations.Keys;

    /// <summary>Writes the text of one title or translates it, after every earlier call has ended.</summary>
    /// <param name="op">The operation, one of <see cref="Ops"/>.</param>
    /// <param name="idempotencyKey">The key of the call, for the reply and the log; it does not find a record.</param>
    /// <param name="payload">The title, and whether a recorded reply may answer.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is the only exception that leaves this method.</param>
    /// <returns>The reply envelope: the result, or the typed error of the failure.</returns>
    public async Task<WriteEnvelope> WriteAsync(string op, string idempotencyKey, WritePayload payload, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(this._settings.CallTimeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        bool hasTurn = false;
        try
        {
            await this._turn.WaitAsync(bounded.Token).ConfigureAwait(false);
            hasTurn = true;
            return await this.CallAsync(op, idempotencyKey, payload, bounded.Token).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Whatever the call ended with: nobody waits for the reply.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception) when (limit.IsCancellationRequested)
        {
            string place = hasTurn ? "the model call" : "the wait for an earlier call";
            return this.Failure(op, idempotencyKey, WriteErrorCode.ModelTimeout, $"{ModelSettings.CallTimeoutKey} ended in {place}");
        }
        catch (ModelFaultException ex)
        {
            return this.Failure(op, idempotencyKey, ex.Code, ex.Cause);
        }
        catch (ReplayMissException ex)
        {
            return this.Failure(op, idempotencyKey, WriteErrorCode.ReplayMiss, "replay key " + ex.Key);
        }
        catch (Exception ex)
        {
            return this.Failure(op, idempotencyKey, WriteErrorCode.ModelError, ex.GetType().Name);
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

    /// <summary>The text of a translation, trimmed; empty when the answer was cut or holds reasoning, because half a sentence is no translation.</summary>
    private static string TranslationOf(AgentResponse response) =>
        response.FinishReason == ChatFinishReason.Stop && !ReasoningCheck.HasReasoning(response) ? response.Text.Trim() : string.Empty;

    private IChatClient CreateChatRoute(HttpClient http)
    {
        OpenAIClientOptions options = new()
        {
            Endpoint = new Uri(this._settings.BaseUrl, ApiPath),
            NetworkTimeout = Timeout.InfiniteTimeSpan,
            RetryPolicy = new ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(http),
        };
        return new ChatClient(this._settings.File, new ApiKeyCredential(this._settings.ApiKey), options).AsIChatClient();
    }

    private async Task<WriteEnvelope> CallAsync(string op, string idempotencyKey, WritePayload payload, CancellationToken cancellationToken)
    {
        Operation operation = this._operations[op];

        // The completion client puts the title into the template itself, so the corpus holds the title and not the marks of the turns.
        string userMessage = this._settings.Role == ModelSettings.TranslatorRole ? payload.Title : operation.Prompt.RenderUser(payload.Title);
        ChatClientAgentRunOptions options = new(new ChatOptions
        {
            Temperature = Temperature,
            Seed = Seed,
            MaxOutputTokens = this._settings.MaxOutputTokens,
        });

        // A null session makes a new session per call: no history.
        AIAgent agent = payload.AllowRecorded ? operation.CorpusFirstAgent : operation.Agent;
        AgentResponse response = await agent.RunAsync(userMessage, session: null, options, cancellationToken).ConfigureAwait(false);
        bool translation = op == WriteEnvelope.TranslateOp;
        if (!translation && ReasoningCheck.HasReasoning(response))
        {
            return this.Failure(op, idempotencyKey, WriteErrorCode.Reasoning, "reasoning in the reply");
        }

        (WriteSource source, bool recorded) = ReplyMarks.Read(response);
        if (this._logger.IsEnabled(LogLevel.Information))
        {
            this._logger.LogInformation(
                "Write call {IdempotencyKey} answered: source {Source}, recorded {Recorded}, replay key {ReplayKey}.",
                idempotencyKey,
                RecordJson.NameOf(source),
                recorded,
                ReplayCorpus.Key(operation.Prompt.Hash, userMessage, this._settings.File));
        }

        string text = translation ? TranslationOf(response) : response.Text;
        return WriteEnvelope.Success(op, idempotencyKey, new WriteResult(text, operation.Prompt.Hash, this._settings.File, source, recorded));
    }

    private WriteEnvelope Failure(string op, string idempotencyKey, WriteErrorCode code, string cause)
    {
        this._logger.LogWarning("Write call {IdempotencyKey} failed: {Code} ({Cause}).", idempotencyKey, RecordJson.NameOf(code), cause);
        return WriteEnvelope.Failure(op, idempotencyKey, code);
    }

    /// <summary>One operation of the host.</summary>
    /// <param name="Prompt">The frozen prompt.</param>
    /// <param name="Agent">The agent over the model, or over the corpus alone in <c>replay</c> mode.</param>
    /// <param name="CorpusFirstAgent">The agent of a call that a recorded reply may answer.</param>
    private sealed record Operation(WriterPrompt Prompt, AIAgent Agent, AIAgent CorpusFirstAgent);
}
