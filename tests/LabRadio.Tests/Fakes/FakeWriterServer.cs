// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;

namespace LabRadio.Tests.Fakes;

/// <summary>What the fake writer agent does with one call.</summary>
internal enum WriterStepKind
{
    /// <summary>Reply with a text.</summary>
    Reply,

    /// <summary>Reply with a typed error.</summary>
    TypedError,

    /// <summary>Reply with a text under another idempotency key than the one sent.</summary>
    OtherKey,

    /// <summary>Answer HTTP with a given status, body and location in place of an A2A reply.</summary>
    Answer,

    /// <summary>Wait until the client gives up; never reply.</summary>
    Hang,

    /// <summary>Close the connection without a reply.</summary>
    Abort,

    /// <summary>Send status 200 and the start of a reply, then close the connection.</summary>
    Cut,
}

/// <summary>One scripted behaviour of the fake writer agent.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Text">The reply text, or the body of an <see cref="WriterStepKind.Answer"/> step.</param>
/// <param name="Source">Where the reply says its text came from.</param>
/// <param name="Recorded">Whether the reply says that its text is recorded.</param>
/// <param name="ErrorCode">The code of a typed error.</param>
/// <param name="StatusCode">The HTTP status of an <see cref="WriterStepKind.Answer"/> step.</param>
/// <param name="Location">The <c>Location</c> header of an <see cref="WriterStepKind.Answer"/> step, or null for none.</param>
/// <param name="OtherOp">Whether a reply or a typed error goes out under the operation that the request did not have.</param>
internal sealed record WriterStep(
    WriterStepKind Kind,
    string Text = "",
    WriteSource Source = WriteSource.Model,
    bool Recorded = true,
    WriteErrorCode ErrorCode = WriteErrorCode.ModelError,
    int StatusCode = StatusCodes.Status200OK,
    Uri? Location = null,
    bool OtherOp = false)
{
    /// <summary>Gets a step that closes the connection.</summary>
    public static WriterStep Abort { get; } = new(WriterStepKind.Abort);

    /// <summary>Gets a step that closes the connection in the middle of the reply.</summary>
    public static WriterStep Cut { get; } = new(WriterStepKind.Cut);

    /// <summary>Gets a step that never answers.</summary>
    public static WriterStep Hang { get; } = new(WriterStepKind.Hang);

    /// <summary>Gets a step that replies under another idempotency key.</summary>
    public static WriterStep OtherKey { get; } = new(WriterStepKind.OtherKey, "A text for another call.");

    /// <summary>A reply with a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="source">Where the text came from.</param>
    /// <param name="recorded">Whether the text is recorded.</param>
    /// <returns>The step.</returns>
    public static WriterStep Reply(string text, WriteSource source = WriteSource.Model, bool recorded = true) =>
        new(WriterStepKind.Reply, text, source, recorded);

    /// <summary>A typed error.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The step.</returns>
    public static WriterStep TypedError(WriteErrorCode code) => new(WriterStepKind.TypedError, ErrorCode: code);

    /// <summary>An HTTP answer that is not an A2A reply.</summary>
    /// <param name="statusCode">The status.</param>
    /// <param name="body">The body.</param>
    /// <param name="location">The redirect target, or null.</param>
    /// <returns>The step.</returns>
    public static WriterStep Answer(int statusCode, string body = "", Uri? location = null) =>
        new(WriterStepKind.Answer, body, StatusCode: statusCode, Location: location);
}

/// <summary>A request as the fake agent saw it.</summary>
/// <param name="IdempotencyKey">The key of the envelope.</param>
/// <param name="Title">The title.</param>
/// <param name="AllowRecorded">Whether a recorded reply may answer.</param>
/// <param name="MetadataOp">The <c>op</c> run option.</param>
/// <param name="MetadataVersion">The <c>version</c> run option.</param>
internal sealed record WriterRequest(string? IdempotencyKey, string Title, bool AllowRecorded, string? MetadataOp, string? MetadataVersion);

/// <summary>
/// A writer host in a real loopback server: an <see cref="AIAgent"/> behind <c>MapA2AHttpJson</c> and the health route, both behind the
/// control token, with scripted behaviours. Its script and request members have the names of <see cref="FakeModelServer"/>, so that a
/// rig can use either server.
/// </summary>
internal sealed class FakeWriterServer : IDisposable
{
    /// <summary>The prompt hash of every reply.</summary>
    public const string PromptSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>The model file name of a reply, unless a test changes it.</summary>
    public const string ModelFile = "fake-model.gguf";

    /// <summary>The model file name of a reply of the writer host that only translates.</summary>
    public const string TranslatorModelFile = "fake-translator.gguf";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<WriterStep> _script = new();
    private readonly ConcurrentQueue<int> _healthScript = new();
    private readonly ConcurrentQueue<WriterRequest> _requests = new();
    private readonly ConcurrentQueue<string> _healthRequests = new();
    private readonly SemaphoreSlim _requestSignal = new(0);

    private FakeWriterServer(WebApplication app, Uri baseUrl)
    {
        this._app = app;
        this.BaseUrl = baseUrl;
    }

    /// <summary>Gets the base URL, with a trailing slash.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets the requests with an operation of this host that passed the control token check, in arrival order.</summary>
    public IReadOnlyList<WriterRequest> Requests => [.. this._requests];

    /// <summary>Gets the paths of the health requests that passed the control token check, in arrival order.</summary>
    public IReadOnlyList<string> HealthRequests => [.. this._healthRequests];

    /// <summary>Gets or sets the operations of this host; a request with another one is refused.</summary>
    public IReadOnlyCollection<string> Ops { get; set; } = [WriteEnvelope.WriteOp, WriteEnvelope.TranslateOp];

    /// <summary>Gets or sets the model file name of every reply.</summary>
    public string ReplyModelFile { get; set; } = ModelFile;

    /// <summary>Gets or sets a value indicating whether the health route never answers until the client gives up.</summary>
    public bool HealthHangs { get; set; }

    /// <summary>Gets or sets a value indicating whether the health route closes the connection in the middle of its answer.</summary>
    public bool HealthCuts { get; set; }

    /// <summary>Gets or sets the body of every health answer; a ready model server by default.</summary>
    public string HealthBody { get; set; } = """{"model_server":"ready"}""";

    /// <summary>Gets or sets the <c>Location</c> header of every health answer; null for none.</summary>
    public Uri? HealthLocation { get; set; }

    /// <summary>Starts a server on a free loopback port.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The started server.</returns>
    public static async Task<FakeWriterServer> StartAsync(CancellationToken cancellationToken)
    {
        FakeWriterAgentHolder holder = new();
        HttpContextAccessor accessor = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [HostSettings.ControlTokenKey] = HostTestConfig.ControlToken });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IHttpContextAccessor>(accessor);
        builder.Services.AddControlTokenAuthentication();
        AIAgent agent = new FakeWriterAgent(holder, accessor);
        builder.AddA2AServer(agent);

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapA2AHttpJson(agent, WriteEnvelope.AgentPath).RequireAuthorization();
        app.MapGet(WriterHealthReply.Route, (HttpContext context) => holder.Server!.HealthAsync(context)).RequireAuthorization();

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        FakeWriterServer server = new(app, new Uri(address.TrimEnd('/') + "/"));
        holder.Server = server;
        return server;
    }

    /// <summary>Starts a server that only translates, with a model of its own.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The started server.</returns>
    public static async Task<FakeWriterServer> StartTranslatorAsync(CancellationToken cancellationToken)
    {
        FakeWriterServer server = await StartAsync(cancellationToken).ConfigureAwait(false);
        server.Ops = [WriteEnvelope.TranslateOp];
        server.ReplyModelFile = TranslatorModelFile;
        return server;
    }

    /// <summary>Queues behaviours, one per recorded request; an empty queue answers <see cref="FakeModelServer.DefaultReply"/>.</summary>
    /// <param name="steps">The behaviours.</param>
    public void Script(params WriterStep[] steps)
    {
        foreach (WriterStep step in steps)
        {
            this._script.Enqueue(step);
        }
    }

    /// <summary>
    /// Queues what the model does with each recorded request, as the writer host then answers: a reply with reasoning, an error
    /// status and an answer that is no reply are typed errors; a model that hangs or closes the connection is a writer host that does so.
    /// </summary>
    /// <param name="steps">The behaviours of the model.</param>
    public void Script(params ModelStep[] steps) => this.Script([.. steps.Select(step => step.Kind switch
    {
        ModelStepKind.Reply when step.Reasoning is not null => WriterStep.TypedError(WriteErrorCode.Reasoning),
        ModelStepKind.Reply => WriterStep.Reply(step.Text),
        ModelStepKind.Status => WriterStep.TypedError(WriteErrorCode.ModelError),
        ModelStepKind.Raw => WriterStep.TypedError(WriteErrorCode.ModelError),
        ModelStepKind.Hang => WriterStep.Hang,
        ModelStepKind.Cut => WriterStep.Cut,
        _ => WriterStep.Abort,
    })]);

    /// <summary>Queues health statuses, one per request; an empty queue answers 200.</summary>
    /// <param name="statuses">The statuses.</param>
    public void ScriptHealth(params int[] statuses)
    {
        foreach (int status in statuses)
        {
            this._healthScript.Enqueue(status);
        }
    }

    /// <summary>Waits until the given number of recorded requests has arrived.</summary>
    /// <param name="count">The number of requests.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the requests have arrived.</returns>
    public async Task WaitForRequestsAsync(int count, CancellationToken cancellationToken)
    {
        while (this._requests.Count < count)
        {
            await this._requestSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this._requestSignal.Dispose();
    }

    private async Task HealthAsync(HttpContext context)
    {
        this._healthRequests.Enqueue(context.Request.Path);
        if (this.HealthHangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
        }

        if (this.HealthCuts)
        {
            await CutAsync(context, """{"model_server":""", context.RequestAborted).ConfigureAwait(false);
            return;
        }

        int status = this._healthScript.TryDequeue(out int next) ? next : StatusCodes.Status200OK;
        await AnswerAsync(context.Response, status, this.HealthBody, this.HealthLocation, context.RequestAborted).ConfigureAwait(false);
    }

    private static Task AnswerAsync(HttpResponse response, int status, string body, Uri? location, CancellationToken cancellationToken)
    {
        response.StatusCode = status;
        response.ContentType = "application/json";
        if (location is not null)
        {
            response.Headers.Location = location.ToString();
        }

        return response.WriteAsync(body, cancellationToken);
    }

    /// <summary>
    /// Sends status 200 and the start of a longer body, then ends the response, so the server closes the connection after the sent part (<c>Connection: close</c>).
    /// <see cref="HttpContext.Abort"/> is not used: it resets the connection, and the client can then lose the status and the headers too.
    /// </summary>
    private static async Task CutAsync(HttpContext context, string start, CancellationToken cancellationToken)
    {
        context.Response.ContentLength = 1000;
        context.Response.Headers.Connection = "close";
        await AnswerAsync(context.Response, StatusCodes.Status200OK, start, null, cancellationToken).ConfigureAwait(false);
        await context.Response.CompleteAsync().ConfigureAwait(false);
    }

    private WriterStep NextStep() => this._script.TryDequeue(out WriterStep? step) ? step : WriterStep.Reply(FakeModelServer.DefaultReply);

    private void Record(WriterRequest request)
    {
        this._requests.Enqueue(request);
        this._requestSignal.Release();
    }

    private sealed class FakeWriterAgentHolder
    {
        public FakeWriterServer? Server { get; set; }
    }

    private sealed class FakeWriterAgent(FakeWriterAgentHolder holder, IHttpContextAccessor accessor) : AIAgent
    {
        public override string? Name => WriteEnvelope.AgentName;

        protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default) => new(new EmptySession());

        protected override ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default)
            => new(JsonSerializer.SerializeToElement(new Dictionary<string, string>(), jsonSerializerOptions));

        protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default)
            => new(new EmptySession());

        protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default)
        {
            string reply = await this.HandleAsync(messages, options, cancellationToken).ConfigureAwait(false);
            return new AgentResponse(new ChatMessage(ChatRole.Assistant, [new TextContent(reply)]) { MessageId = Guid.NewGuid().ToString("N") })
            {
                AgentId = this.Id,
                ResponseId = Guid.NewGuid().ToString("N"),
            };
        }

        protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
            IEnumerable<ChatMessage> messages,
            AgentSession? session = null,
            AgentRunOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            string reply = await this.HandleAsync(messages, options, cancellationToken).ConfigureAwait(false);
            yield return new AgentResponseUpdate(ChatRole.Assistant, [new TextContent(reply)])
            {
                AgentId = this.Id,
                ResponseId = Guid.NewGuid().ToString("N"),
                MessageId = Guid.NewGuid().ToString("N"),
            };
        }

        private static string? Metadata(AgentRunOptions? options, string key)
        {
            if (options?.AdditionalProperties is null || !options.AdditionalProperties.TryGetValue(key, out object? raw) || raw is null)
            {
                return null;
            }

            return raw is JsonElement { ValueKind: JsonValueKind.String } element ? element.GetString() : raw is JsonElement other ? other.GetRawText() : raw.ToString();
        }

        private async Task<string> HandleAsync(IEnumerable<ChatMessage> messages, AgentRunOptions? options, CancellationToken cancellationToken)
        {
            FakeWriterServer server = holder.Server!;
            string json = messages.SelectMany(m => m.Contents).OfType<TextContent>().First().Text;
            if (!WriteEnvelopeCodec.TryParseRequest(json, server.Ops, out WriteEnvelope? request, out WriteEnvelope? errorReply))
            {
                return WriteEnvelopeCodec.Serialize(errorReply);
            }

            server.Record(new WriterRequest(
                request.IdempotencyKey,
                request.Payload!.Title,
                request.Payload.AllowRecorded,
                Metadata(options, SpeechEnvelope.OpMetadataKey),
                Metadata(options, SpeechEnvelope.VersionMetadataKey)));

            WriterStep step = server.NextStep();
            string? key = request.IdempotencyKey;
            string op = !step.OtherOp ? request.Op : request.Op == WriteEnvelope.WriteOp ? WriteEnvelope.TranslateOp : WriteEnvelope.WriteOp;
            switch (step.Kind)
            {
                case WriterStepKind.TypedError:
                    return WriteEnvelopeCodec.Serialize(WriteEnvelope.Failure(op, key, step.ErrorCode));
                case WriterStepKind.OtherKey:
                    key += "0";
                    break;
                case WriterStepKind.Answer:
                    // The response is complete before the A2A server writes its own reply, so the client reads only this answer.
                    HttpResponse response = accessor.HttpContext!.Response;
                    await AnswerAsync(response, step.StatusCode, step.Text, step.Location, cancellationToken).ConfigureAwait(false);
                    await response.CompleteAsync().ConfigureAwait(false);
                    break;
                case WriterStepKind.Hang:
                    await this.WaitUntilAbortedAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case WriterStepKind.Cut:
                    await CutAsync(accessor.HttpContext!, """{"message":{"role":"ROLE_AGENT","parts":[{"text":"{\"op\":\"write\",""", cancellationToken).ConfigureAwait(false);
                    break;
                case WriterStepKind.Abort:
                    accessor.HttpContext?.Abort();
                    await this.WaitUntilAbortedAsync(cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    break;
            }

            return WriteEnvelopeCodec.Serialize(WriteEnvelope.Success(op, key, new WriteResult(step.Text, PromptSha256, server.ReplyModelFile, step.Source, step.Recorded)));
        }

        /// <summary>Waits until the request is aborted or the agent call is cancelled; ends with <see cref="OperationCanceledException"/>.</summary>
        private async Task WaitUntilAbortedAsync(CancellationToken cancellationToken)
        {
            using CancellationTokenSource aborted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, accessor.HttpContext?.RequestAborted ?? CancellationToken.None);
            await Task.Delay(Timeout.InfiniteTimeSpan, aborted.Token).ConfigureAwait(false);
        }

        private sealed class EmptySession : AgentSession;
    }
}
