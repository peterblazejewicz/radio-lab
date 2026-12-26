// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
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

/// <summary>What the fake speech agent does with one <c>speak</c> call.</summary>
internal enum SpeechStepKind
{
    /// <summary>Reply with a result and store the audio.</summary>
    Success,

    /// <summary>Reply with a typed error.</summary>
    TypedError,

    /// <summary>Throw, which the A2A server turns into an HTTP error.</summary>
    Crash,

    /// <summary>Wait until the client gives up; never reply.</summary>
    Hang,

    /// <summary>Close the connection without a reply.</summary>
    Abort,

    /// <summary>Reply with a result whose seconds are written as given, without the range check of a success reply.</summary>
    RawSeconds,

    /// <summary>Answer HTTP 200 with a body that is not JSON, so the A2A client cannot read the reply.</summary>
    NotJson,

    /// <summary>Answer HTTP 500 with an A2A error whose message repeats the text and the <c>Authorization</c> header of the request.</summary>
    EchoError,
}

/// <summary>One scripted behaviour of the fake speech agent.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="ErrorCode">The code of a typed error.</param>
/// <param name="Seconds">The seconds that a raw-seconds step writes in its reply.</param>
internal sealed record SpeechStep(SpeechStepKind Kind, SpeechErrorCode ErrorCode = SpeechErrorCode.SynthesisFailed, double Seconds = 0)
{
    public static SpeechStep Success { get; } = new(SpeechStepKind.Success);

    public static SpeechStep Crash { get; } = new(SpeechStepKind.Crash);

    public static SpeechStep Abort { get; } = new(SpeechStepKind.Abort);

    public static SpeechStep TypedError(SpeechErrorCode code) => new(SpeechStepKind.TypedError, code);

    public static SpeechStep Hang { get; } = new(SpeechStepKind.Hang);

    public static SpeechStep SuccessWithRawSeconds(double seconds) => new(SpeechStepKind.RawSeconds, Seconds: seconds);

    public static SpeechStep NotJson { get; } = new(SpeechStepKind.NotJson);

    public static SpeechStep EchoError { get; } = new(SpeechStepKind.EchoError);
}

/// <summary>What the fake <c>/audio/{id}</c> route sends.</summary>
public enum AudioBehaviour
{
    /// <summary>The stored WAV, status 200, matching <c>Content-Length</c>.</summary>
    Valid,

    /// <summary>A body whose RIFF chunk size does not match its length.</summary>
    RiffSizeMismatch,

    /// <summary>A body shorter than the declared <c>Content-Length</c>.</summary>
    Truncated,

    /// <summary>Status 500.</summary>
    ServerError,

    /// <summary>The headers and half the body, then nothing until the client gives up.</summary>
    Stall,
}

/// <summary>A <c>speak</c> request as the fake agent saw it.</summary>
/// <param name="IdempotencyKey">The key of the envelope.</param>
/// <param name="Text">The text to read.</param>
/// <param name="MetadataOp">The <c>op</c> run option.</param>
/// <param name="MetadataVersion">The <c>version</c> run option.</param>
/// <param name="TraceId">The trace id of the activity that served the call.</param>
internal sealed record SpeechCall(string? IdempotencyKey, string Text, string? MetadataOp, string? MetadataVersion, string? TraceId);

/// <summary>
/// A speech agent in a real loopback server (an <see cref="AIAgent"/> behind <c>MapA2AHttpJson</c>, plus the audio
/// route and the agent card route behind the control token), with scripted behaviours. A real listener is used so that trace context travels in headers.
/// </summary>
internal sealed class FakeSpeechServer : IDisposable
{
    /// <summary>The agent card route of the speech agent: the A2A well-known path under the agent path.</summary>
    public const string AgentCardPath = "/speech/.well-known/agent-card.json";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<SpeechStep> _script = new();
    private readonly ConcurrentQueue<SpeechCall> _calls = new();
    private readonly ConcurrentQueue<AudioBehaviour> _audioScript = new();
    private readonly ConcurrentDictionary<string, byte[]> _audio = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _callSignal = new(0);
    private readonly SemaphoreSlim _stallSignal = new(0);
    private int _audioRequests;
    private int _cardRequests;
    private int _redirects;

    private FakeSpeechServer(WebApplication app, Uri baseUrl)
    {
        this._app = app;
        this.BaseUrl = baseUrl;
    }

    /// <summary>Gets the base URL of the server, with a trailing slash.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets or sets what the audio route sends.</summary>
    public AudioBehaviour Audio { get; set; }

    /// <summary>Gets or sets the audio length that every successful <c>speak</c> reports.</summary>
    public double Seconds { get; set; } = 0.5;

    /// <summary>Gets the requests the agent has seen, in order.</summary>
    public IReadOnlyList<SpeechCall> Calls => [.. this._calls];

    /// <summary>Gets the number of audio requests that reached the route.</summary>
    public int AudioRequests => Volatile.Read(ref this._audioRequests);

    /// <summary>Gets or sets a value indicating whether the agent card route answers 503 instead of the card (speech host not ready).</summary>
    public bool CardFails { get; set; }

    /// <summary>Gets or sets a value indicating whether the agent card route holds the request until the caller aborts it.</summary>
    public bool CardHangs { get; set; }

    /// <summary>Gets the number of agent card requests that passed the control token check.</summary>
    public int CardRequests => Volatile.Read(ref this._cardRequests);

    /// <summary>Gets or sets the exact address (the request path is not kept) to which every route redirects with status 307, after the control token check; null for no redirect.</summary>
    public Uri? RedirectTo { get; set; }

    /// <summary>Gets the number of requests that were answered with a redirect.</summary>
    public int Redirects => Volatile.Read(ref this._redirects);

    /// <summary>Starts a server on an ephemeral loopback port.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The running server.</returns>
    public static async Task<FakeSpeechServer> StartAsync(CancellationToken cancellationToken)
    {
        FakeSpeechAgentHolder holder = new();
        HttpContextAccessor accessor = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [HostSettings.ControlTokenKey] = HostTestConfig.ControlToken });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IHttpContextAccessor>(accessor);
        builder.Services.AddControlTokenAuthentication();
        AIAgent agent = new FakeSpeechAgent(holder, accessor);
        builder.AddA2AServer(agent);

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use((context, next) => holder.Server!.RedirectAsync(context, next));
        app.MapA2AHttpJson(agent, SpeechEnvelope.AgentPath).RequireAuthorization();
        app.MapGet(SpeechEnvelope.AudioRoute, (string id, HttpContext context) => holder.Server!.ServeAudioAsync(id, context)).RequireAuthorization();
        app.MapGet(AgentCardPath, (CancellationToken requestAborted) => holder.Server!.ServeCardAsync(requestAborted)).RequireAuthorization();

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        FakeSpeechServer server = new(app, new Uri(address.TrimEnd('/') + "/"));
        holder.Server = server;
        return server;
    }

    /// <summary>
    /// Gives a base URL on which nothing listens (connection refused). Its port is outside the range from which the system gives a server
    /// its free port, so no other test server can take it.
    /// </summary>
    /// <returns>The URL.</returns>
    public static Uri ClosedPortUrl() => new("http://127.0.0.1:1/");

    /// <summary>Queues behaviours for the next calls; when the queue is empty a call succeeds.</summary>
    /// <param name="steps">The behaviours, one per call.</param>
    public void Script(params SpeechStep[] steps)
    {
        foreach (SpeechStep step in steps)
        {
            this._script.Enqueue(step);
        }
    }

    /// <summary>Queues audio behaviours for the next audio requests; when the queue is empty <see cref="Audio"/> applies.</summary>
    /// <param name="behaviours">The behaviours, one per request.</param>
    public void ScriptAudio(params AudioBehaviour[] behaviours)
    {
        foreach (AudioBehaviour behaviour in behaviours)
        {
            this._audioScript.Enqueue(behaviour);
        }
    }

    /// <summary>Stores audio for a text as a successful call would, without a call.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The audio id.</returns>
    public string Seed(string text) => this.Store(text, samples: 12000);

    /// <summary>Waits until the agent has received the given number of calls.</summary>
    /// <param name="count">The number of calls.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the calls arrived.</returns>
    public async Task WaitForCallsAsync(int count, CancellationToken cancellationToken)
    {
        while (this._calls.Count < count)
        {
            await this._callSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until the audio route has stalled once more.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when a stalled response has sent its first half.</returns>
    public Task WaitForStallAsync(CancellationToken cancellationToken) => this._stallSignal.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this._callSignal.Dispose();
        this._stallSignal.Dispose();
    }

    private Task RedirectAsync(HttpContext context, RequestDelegate next)
    {
        if (this.RedirectTo is not { } target)
        {
            return next(context);
        }

        Interlocked.Increment(ref this._redirects);
        context.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
        context.Response.Headers.Location = target.ToString();
        return Task.CompletedTask;
    }

    private async Task<IResult> ServeCardAsync(CancellationToken requestAborted)
    {
        Interlocked.Increment(ref this._cardRequests);
        if (this.CardHangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, requestAborted).ConfigureAwait(false);
        }

        return this.CardFails
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Json(new Dictionary<string, string> { ["name"] = SpeechEnvelope.AgentName, ["version"] = "1.0.0" });
    }

    private async Task ServeAudioAsync(string id, HttpContext context)
    {
        Interlocked.Increment(ref this._audioRequests);
        AudioBehaviour behaviour = this._audioScript.TryDequeue(out AudioBehaviour next) ? next : this.Audio;
        if (behaviour == AudioBehaviour.ServerError)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return;
        }

        if (!this._audio.TryGetValue(id, out byte[]? wav))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        byte[] body = wav;
        if (behaviour == AudioBehaviour.RiffSizeMismatch)
        {
            body = [.. wav];
            BitConverter.GetBytes(wav.Length - 8 + 4).CopyTo(body, 4);
        }

        context.Response.ContentType = "audio/wav";
        context.Response.ContentLength = body.Length;
        if (behaviour == AudioBehaviour.Truncated)
        {
            await context.Response.Body.WriteAsync(body.AsMemory(0, body.Length - 10), context.RequestAborted).ConfigureAwait(false);
            context.Abort();
            return;
        }

        if (behaviour == AudioBehaviour.Stall)
        {
            await context.Response.Body.WriteAsync(body.AsMemory(0, body.Length / 2), context.RequestAborted).ConfigureAwait(false);
            await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            this._stallSignal.Release();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The client gave up.
            }

            return;
        }

        await context.Response.Body.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
    }

    private SpeechStep NextStep() => this._script.TryDequeue(out SpeechStep? step) ? step : SpeechStep.Success;

    private void Record(SpeechCall call)
    {
        this._calls.Enqueue(call);
        this._callSignal.Release();
    }

    private string Store(string text, int samples)
    {
        string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        this._audio[id] = TestClips.Build(1, StoredWav.SampleRate, samples);
        return id;
    }

    private sealed class FakeSpeechAgentHolder
    {
        public FakeSpeechServer? Server { get; set; }
    }

    private sealed class FakeSpeechAgent(FakeSpeechAgentHolder holder, IHttpContextAccessor accessor) : AIAgent
    {
        public override string? Name => SpeechEnvelope.AgentName;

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
            FakeSpeechServer server = holder.Server!;
            string json = messages.SelectMany(m => m.Contents).OfType<TextContent>().First().Text;
            if (!SpeechEnvelopeCodec.TryParseRequest(json, out SpeechEnvelope? request, out SpeechEnvelope? errorReply))
            {
                return SpeechEnvelopeCodec.Serialize(errorReply);
            }

            server.Record(new SpeechCall(
                request.IdempotencyKey,
                request.Payload!.Text,
                Metadata(options, SpeechEnvelope.OpMetadataKey),
                Metadata(options, SpeechEnvelope.VersionMetadataKey),
                System.Diagnostics.Activity.Current?.TraceId.ToHexString()));

            SpeechStep step = server.NextStep();
            switch (step.Kind)
            {
                case SpeechStepKind.Crash:
                    throw new InvalidOperationException("Scripted failure of the fake speech agent.");
                case SpeechStepKind.Abort:
                    accessor.HttpContext?.Abort();
                    await this.WaitUntilAbortedAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case SpeechStepKind.TypedError:
                    return SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Failure(request.IdempotencyKey, step.ErrorCode, "scripted"));
                case SpeechStepKind.Hang:
                    await this.WaitUntilAbortedAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case SpeechStepKind.RawSeconds:
                    string rawId = server.Store(request.Payload.Text, samples: 12000);
                    return SpeechEnvelopeCodec.Serialize(new SpeechEnvelope(SpeechEnvelope.SpeakOp, SpeechEnvelope.CurrentVersion, request.IdempotencyKey, Result: new SpeakResult(rawId, step.Seconds)));
                case SpeechStepKind.NotJson:
                    await this.AnswerAsync(StatusCodes.Status200OK, "not json", cancellationToken).ConfigureAwait(false);
                    break;
                case SpeechStepKind.EchoError:
                    string echo = $"{request.Payload.Text} {accessor.HttpContext!.Request.Headers.Authorization}";
                    string body = JsonSerializer.Serialize(new { error = new { code = StatusCodes.Status500InternalServerError, message = echo } });
                    await this.AnswerAsync(StatusCodes.Status500InternalServerError, body, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    break;
            }

            string id = server.Store(request.Payload.Text, samples: 12000);
            return SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Success(request.IdempotencyKey, id, server.Seconds));
        }

        /// <summary>Completes the response before the A2A server writes its own reply, so the client reads only this body.</summary>
        private async Task AnswerAsync(int statusCode, string body, CancellationToken cancellationToken)
        {
            HttpResponse response = accessor.HttpContext!.Response;
            response.StatusCode = statusCode;
            response.ContentType = "application/json";
            await response.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await response.CompleteAsync().ConfigureAwait(false);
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
