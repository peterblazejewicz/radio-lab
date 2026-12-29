// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace LabRadio.Tests.Fakes;

/// <summary>What the fake model server does with one model call.</summary>
internal enum ModelStepKind
{
    /// <summary>Answers with a reply.</summary>
    Reply,

    /// <summary>Answers with an HTTP error status.</summary>
    Status,

    /// <summary>Waits until the client gives up, then ends.</summary>
    Hang,

    /// <summary>Closes the connection with no response.</summary>
    Abort,

    /// <summary>Answers with a status and a body as given.</summary>
    Raw,

    /// <summary>Sends the start of a reply, then closes the connection.</summary>
    Cut,
}

/// <summary>One scripted answer of a model call.</summary>
/// <param name="Kind">The behaviour.</param>
/// <param name="Text">The reply text, or the whole body of a <see cref="ModelStepKind.Raw"/> step.</param>
/// <param name="Reasoning">The <c>reasoning_content</c> of the reply, or null for none.</param>
/// <param name="StatusCode">The HTTP status of a <see cref="ModelStepKind.Status"/> or <see cref="ModelStepKind.Raw"/> step.</param>
/// <param name="FinishReason">The finish reason of a chat reply.</param>
/// <param name="StopType">The stop type of a completion reply: <c>eos</c>, <c>word</c> or <c>limit</c>.</param>
internal sealed record ModelStep(ModelStepKind Kind, string Text = "", string? Reasoning = null, int StatusCode = 200, string FinishReason = "stop", string StopType = "eos")
{
    /// <summary>Gets a step that closes the connection.</summary>
    public static ModelStep Abort { get; } = new(ModelStepKind.Abort);

    /// <summary>Gets a step that closes the connection in the middle of the reply.</summary>
    public static ModelStep Cut { get; } = new(ModelStepKind.Cut);

    /// <summary>Gets a step that never answers.</summary>
    public static ModelStep Hang { get; } = new(ModelStepKind.Hang);

    /// <summary>A reply.</summary>
    /// <param name="text">The reply text.</param>
    /// <param name="reasoning">The reasoning content, or null.</param>
    /// <returns>The step.</returns>
    public static ModelStep Reply(string text, string? reasoning = null) => new(ModelStepKind.Reply, text, reasoning);

    /// <summary>An HTTP error status.</summary>
    /// <param name="statusCode">The status.</param>
    /// <returns>The step.</returns>
    public static ModelStep Status(int statusCode) => new(ModelStepKind.Status, StatusCode: statusCode);

    /// <summary>A status with a body as given, for example an error text or a reply that does not parse.</summary>
    /// <param name="statusCode">The status.</param>
    /// <param name="body">The body.</param>
    /// <returns>The step.</returns>
    public static ModelStep Raw(int statusCode, string body) => new(ModelStepKind.Raw, body, StatusCode: statusCode);
}

/// <summary>One request that reached the fake model server.</summary>
/// <param name="Path">The request path.</param>
/// <param name="Body">The request body.</param>
/// <param name="Authorization">The <c>Authorization</c> header, or null.</param>
internal sealed record ModelRequest(string Path, string Body, string? Authorization);

/// <summary>
/// A model server on loopback Kestrel in the form of llama-server: the OpenAI-compatible <c>/v1/chat/completions</c> and the native
/// <c>/completion</c>, which share one script of replies, delays, aborts and HTTP statuses, <c>/v1/models</c> with one model, and
/// <c>/health</c> with scripted statuses; it records every request.
/// </summary>
internal sealed class FakeModelServer : IDisposable
{
    /// <summary>The reply text when the script is empty.</summary>
    public const string DefaultReply = "A default reply.";

    /// <summary>The name of the one model that the server reports.</summary>
    public const string ModelName = "fake-model";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<ModelStep> _script = new();
    private readonly ConcurrentQueue<int> _healthScript = new();
    private readonly ConcurrentQueue<ModelRequest> _requests = new();
    private readonly ConcurrentQueue<ModelRequest> _healthRequests = new();
    private readonly ConcurrentQueue<ModelRequest> _modelListRequests = new();
    private readonly SemaphoreSlim _callSignal = new(0);

    private FakeModelServer(WebApplication app, Uri baseUrl)
    {
        this._app = app;
        this.BaseUrl = baseUrl;
    }

    /// <summary>Gets the base URL, with a trailing slash.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets the model calls, of both routes, in arrival order.</summary>
    public IReadOnlyList<ModelRequest> Requests => [.. this._requests];

    /// <summary>Gets the health requests in arrival order.</summary>
    public IReadOnlyList<ModelRequest> HealthRequests => [.. this._healthRequests];

    /// <summary>Gets the requests for the list of models in arrival order.</summary>
    public IReadOnlyList<ModelRequest> ModelListRequests => [.. this._modelListRequests];

    /// <summary>Gets or sets a value indicating whether the health route never answers until the client gives up.</summary>
    public bool HealthHangs { get; set; }

    /// <summary>Gets or sets another server, to which every request is redirected with status 307, or null for none.</summary>
    public Uri? RedirectTo { get; set; }

    /// <summary>Starts a server on a free loopback port.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The started server.</returns>
    public static async Task<FakeModelServer> StartAsync(CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        FakeModelServer? server = null;
        app.MapPost("/v1/chat/completions", (HttpContext context) => server!.AnswerAsync(context, ChatBody));
        app.MapPost("/completion", (HttpContext context) => server!.AnswerAsync(context, CompletionBody));
        app.MapGet("/v1/models", (HttpContext context) => server!.ModelListAsync(context));
        app.MapGet("/health", (HttpContext context) => server!.HealthAsync(context));
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        string address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        server = new FakeModelServer(app, new Uri(address.TrimEnd('/') + "/"));
        return server;
    }

    /// <summary>Queues behaviours, one per model call; an empty queue answers <see cref="DefaultReply"/>.</summary>
    /// <param name="steps">The behaviours.</param>
    public void Script(params ModelStep[] steps)
    {
        foreach (ModelStep step in steps)
        {
            this._script.Enqueue(step);
        }
    }

    /// <summary>Queues health statuses, one per request; an empty queue answers 200.</summary>
    /// <param name="statuses">The statuses.</param>
    public void ScriptHealth(params int[] statuses)
    {
        foreach (int status in statuses)
        {
            this._healthScript.Enqueue(status);
        }
    }

    /// <summary>Waits until the given number of model calls has arrived.</summary>
    /// <param name="count">The number of requests.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the requests have arrived.</returns>
    public async Task WaitForRequestsAsync(int count, CancellationToken cancellationToken)
    {
        while (this._requests.Count < count)
        {
            await this._callSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this._callSignal.Dispose();
    }

    private static string ChatBody(ModelStep step)
    {
        Dictionary<string, object?> message = new() { ["role"] = "assistant", ["content"] = step.Text };
        if (step.Reasoning is not null)
        {
            message["reasoning_content"] = step.Reasoning;
        }

        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl-fake",
            ["object"] = "chat.completion",
            ["created"] = 1_765_000_000,
            ["model"] = ModelName,
            ["choices"] = new object[] { new Dictionary<string, object?> { ["index"] = 0, ["message"] = message, ["finish_reason"] = step.FinishReason } },
            ["usage"] = new Dictionary<string, int> { ["prompt_tokens"] = 10, ["completion_tokens"] = 5, ["total_tokens"] = 15 },
        });
    }

    private static string CompletionBody(ModelStep step) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["index"] = 0,
        ["content"] = step.Text,
        ["id_slot"] = 0,
        ["stop"] = true,
        ["model"] = ModelName,
        ["tokens_predicted"] = 5,
        ["tokens_evaluated"] = 10,
        ["truncated"] = false,
        ["stop_type"] = step.StopType,
        ["stopping_word"] = string.Empty,
    });

    private async Task AnswerAsync(HttpContext context, Func<ModelStep, string> replyBody)
    {
        using StreamReader reader = new(context.Request.Body);
        string body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
        this._requests.Enqueue(new ModelRequest(context.Request.Path, body, context.Request.Headers.Authorization.FirstOrDefault()));
        this._callSignal.Release();
        if (this.Redirects(context))
        {
            return;
        }

        ModelStep step = this._script.TryDequeue(out ModelStep? next) ? next : ModelStep.Reply(DefaultReply);
        switch (step.Kind)
        {
            case ModelStepKind.Status:
                context.Response.StatusCode = step.StatusCode;
                return;
            case ModelStepKind.Abort:
                context.Features.GetRequiredFeature<IHttpRequestLifetimeFeature>().Abort();
                return;
            case ModelStepKind.Hang:
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The client gave up.
                }

                return;
            case ModelStepKind.Raw:
                context.Response.StatusCode = step.StatusCode;
                await context.Response.WriteAsync(step.Text, context.RequestAborted).ConfigureAwait(false);
                return;
            case ModelStepKind.Cut:
                // An abort would reset the connection, and the client could then lose the status and the headers too.
                context.Response.ContentLength = 1000;
                context.Response.Headers.Connection = "close";
                await context.Response.WriteAsync("{", context.RequestAborted).ConfigureAwait(false);
                await context.Response.CompleteAsync().ConfigureAwait(false);
                return;
        }

        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(replyBody(step), context.RequestAborted).ConfigureAwait(false);
    }

    private bool Redirects(HttpContext context)
    {
        if (this.RedirectTo is null)
        {
            return false;
        }

        context.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
        context.Response.Headers.Location = new Uri(this.RedirectTo, context.Request.Path).ToString();
        return true;
    }

    private async Task ModelListAsync(HttpContext context)
    {
        this._modelListRequests.Enqueue(new ModelRequest(context.Request.Path, string.Empty, context.Request.Headers.Authorization.FirstOrDefault()));
        if (this.Redirects(context))
        {
            return;
        }

        await context.Response.WriteAsJsonAsync(
            new Dictionary<string, object> { ["object"] = "list", ["data"] = new object[] { new Dictionary<string, string> { ["id"] = ModelName, ["object"] = "model" } } },
            context.RequestAborted).ConfigureAwait(false);
    }

    private async Task HealthAsync(HttpContext context)
    {
        this._healthRequests.Enqueue(new ModelRequest(context.Request.Path, string.Empty, context.Request.Headers.Authorization.FirstOrDefault()));
        if (this.HealthHangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
        }

        if (this.Redirects(context))
        {
            return;
        }

        context.Response.StatusCode = this._healthScript.TryDequeue(out int next) ? next : (int)HttpStatusCode.OK;
    }
}
