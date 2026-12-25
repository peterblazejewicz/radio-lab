// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ClientModel;
using System.ClientModel.Primitives;
using LabRadio.Director.Host.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace LabRadio.Director.Host.Writer;

/// <summary>How a writer call ended.</summary>
internal enum WriterReplyStatus
{
    /// <summary>A reply that goes to the gate.</summary>
    Ok,

    /// <summary>No usable reply; the item drops with no gate result.</summary>
    WriterError,
}

/// <summary>The kind of a writer error.</summary>
internal enum WriterError
{
    /// <summary>The call or the item budget timed out.</summary>
    Timeout,

    /// <summary>No HTTP response (refused or reset connection).</summary>
    Transport,

    /// <summary>The server answered with an HTTP error status.</summary>
    HttpStatus,

    /// <summary>The reply held reasoning content or a thinking marker.</summary>
    Reasoning,

    /// <summary>Replay mode had no record for the input.</summary>
    ReplayMiss,
}

/// <summary>The outcome of one writer call.</summary>
/// <param name="Status">Ok or writer error.</param>
/// <param name="Text">The reply text when <paramref name="Status"/> is ok.</param>
/// <param name="Error">The error kind when <paramref name="Status"/> is a writer error.</param>
/// <param name="FinishReason">The finish reason the server returned, when it answered.</param>
internal sealed record WriterReply(WriterReplyStatus Status, string? Text, WriterError? Error, string? FinishReason)
{
    /// <summary>A writer error.</summary>
    /// <param name="error">The error kind.</param>
    /// <param name="finishReason">The finish reason, when the server answered.</param>
    /// <returns>The reply.</returns>
    public static WriterReply Failed(WriterError error, string? finishReason = null) => new(WriterReplyStatus.WriterError, null, error, finishReason);
}

/// <summary>
/// The writer: a <see cref="ChatClientAgent"/> over the OpenAI-compatible model server.
/// No SDK retries and no SDK or transport timeout; each call ends at <c>Writer:CallTimeout</c> on the time provider; one project retry
/// after <c>Writer:RetryDelay</c> on a timeout or a failure with no HTTP response; every attempt inside <c>Writer:ItemBudget</c>.
/// The chat client is chosen by <c>Writer:Mode</c>: <c>live</c> records each answered call through <see
/// cref="RecordingChatClient"/> over the adapter, and in a resumed run answers a recorded call from the corpus first;
/// <c>replay</c> answers from the corpus through <see cref="ReplayChatClient"/> and builds no adapter.
/// </summary>
internal sealed class WriterAgent
{
    /// <summary>The name of the HTTP client of the writer and the health wait; it has no timeout of its own.</summary>
    public const string HttpClientName = "writer";

    /// <summary>The agent name.</summary>
    public const string AgentName = "labradio.writer";

    /// <summary>The sampling seed of every request: the value the writer quality gate was measured with.</summary>
    public const long Seed = 42;

    /// <summary>The sampling temperature of every request: the value the writer quality gate was measured with.</summary>
    public const float Temperature = 0;

    private const string ApiPath = "v1";
    private const int Attempts = 2;

    private readonly AIAgent _agent;
    private readonly AIAgent _resumedAgent;
    private readonly string _promptHash;
    private readonly WriterSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<WriterAgent> _logger;

    /// <summary>Initializes a new instance of the <see cref="WriterAgent"/> class.</summary>
    /// <param name="http">The writer HTTP client.</param>
    /// <param name="prompt">The frozen prompt.</param>
    /// <param name="corpus">The replay corpus: recorded in <c>live</c> mode, read in <c>replay</c> mode and in a resumed run.</param>
    /// <param name="settings">The writer settings.</param>
    /// <param name="time">The clock of the call timeout, the item budget, the retry delay and the record time.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public WriterAgent(HttpClient http, WriterPrompt prompt, ReplayCorpus corpus, IOptions<WriterSettings> settings, TimeProvider time, ILoggerFactory loggerFactory)
    {
        this._settings = settings.Value;
        this._promptHash = prompt.Hash;
        this._time = time;
        this._logger = loggerFactory.CreateLogger<WriterAgent>();

        IChatClient chat;
        IChatClient resumedChat;
        if (this._settings.Mode == WriterSettings.ReplayMode)
        {
            chat = new ReplayChatClient(corpus, this._promptHash, this._settings.ModelFile);
            resumedChat = chat;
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
            IChatClient adapter = new ChatClient(this._settings.ModelFile, new ApiKeyCredential(this._settings.ApiKey), options).AsIChatClient();
            chat = new RecordingChatClient(adapter, corpus, this._promptHash, this._settings.ModelFile, time);

            // The corpus sits outside the recording client, so a reply it gives is not recorded again.
            resumedChat = new ReplayChatClient(corpus, this._promptHash, this._settings.ModelFile, chat);
        }

        this._agent = BuildAgent(chat);
        this._resumedAgent = BuildAgent(resumedChat);

        AIAgent BuildAgent(IChatClient client) =>
            new ChatClientAgent(client, instructions: prompt.Instructions, name: AgentName, loggerFactory: loggerFactory)
                .AsBuilder()
                .UseLabRadioTelemetry()
                .Build();
    }

    /// <summary>Writes the brief text of one item, in a new session.</summary>
    /// <param name="input">The writer input.</param>
    /// <param name="resumed">
    /// Whether the run takes up a preparation that an earlier process began: in <c>live</c> mode a request with a record is then
    /// answered from the corpus and not sent. It changes nothing in <c>replay</c> mode.
    /// </param>
    /// <param name="cancellationToken">The caller's token (the news budget); its cancellation propagates.</param>
    /// <returns>The reply; timeouts, transport faults, HTTP errors and reasoning replies are results, not exceptions.</returns>
    /// <exception cref="ReplayMissException">In <c>replay</c> mode, the corpus has no record for the input; it is never retried.</exception>
    /// <remarks>In <c>live</c> mode a corpus write that fails propagates, so the news executor ends with <c>executor_failed</c>.</remarks>
    public async Task<WriterReply> WriteAsync(WriterInput input, bool resumed, CancellationToken cancellationToken)
    {
        // The replay key is the call's idempotency key: every attempt reuses it; it is logged, never sent.
        string key = ReplayCorpus.Key(this._promptHash, input.UserMessage, this._settings.ModelFile);
        using CancellationTokenSource itemBudget = new(this._settings.ItemBudget, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, itemBudget.Token);
        WriterError error = WriterError.Timeout;
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    await Task.Delay(this._settings.RetryDelay, this._time, bounded.Token).ConfigureAwait(false);
                }

                if (this._logger.IsEnabled(LogLevel.Information))
                {
                    this._logger.LogInformation("Writer call attempt {Attempt} for item {ItemId}, replay key {ReplayKey}.", attempt, input.ItemId, key);
                }

                return await this.CallAsync(resumed ? this._resumedAgent : this._agent, input, bounded.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (itemBudget.IsCancellationRequested)
            {
                this._logger.LogWarning("Writer call for item {ItemId} ended at {Key}.", input.ItemId, WriterSettings.ItemBudgetKey);
                return WriterReply.Failed(WriterError.Timeout);
            }
            catch (OperationCanceledException)
            {
                error = WriterError.Timeout;
            }
            catch (ClientResultException ex) when (ex.Status == 0)
            {
                error = WriterError.Transport;
            }
            catch (HttpRequestException)
            {
                error = WriterError.Transport;
            }
            catch (ClientResultException ex)
            {
                this._logger.LogWarning("Writer call for item {ItemId} failed with HTTP status {Status}.", input.ItemId, ex.Status);
                return WriterReply.Failed(WriterError.HttpStatus);
            }

            this._logger.LogWarning("Writer call attempt {Attempt} for item {ItemId} failed ({Error}).", attempt, input.ItemId, error);
        }

        return WriterReply.Failed(error);
    }

    private async Task<WriterReply> CallAsync(AIAgent agent, WriterInput input, CancellationToken cancellationToken)
    {
        ChatClientAgentRunOptions options = new(new ChatOptions
        {
            Temperature = Temperature,
            Seed = Seed,
            MaxOutputTokens = this._settings.MaxOutputTokens,
        });

        using CancellationTokenSource callTimeout = new(this._settings.CallTimeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, callTimeout.Token);

        // A null session makes a new session per item: no history.
        AgentResponse response = await agent.RunAsync(input.UserMessage, session: null, options, bounded.Token).ConfigureAwait(false);
        string? finishReason = response.FinishReason?.Value;
        if (ReasoningCheck.HasReasoning(response))
        {
            this._logger.LogWarning("Writer reply for item {ItemId} rejected: reasoning in the reply.", input.ItemId);
            return WriterReply.Failed(WriterError.Reasoning, finishReason);
        }

        return new WriterReply(WriterReplyStatus.Ok, response.Text, null, finishReason);
    }
}
