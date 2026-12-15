// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace LabRadio.Tests.Fakes;

/// <summary>What the fake model server does with one chat request.</summary>
internal enum ModelStepKind
{
    /// <summary>Answers with a reply.</summary>
    Reply,

    /// <summary>Answers with an HTTP error status.</summary>
    Status,

    /// <summary>Waits until the client gives up, then ends.</summary>
    Hang,

    /// <summary>Waits, then answers with a reply.</summary>
    Delay,

    /// <summary>Closes the connection with no response.</summary>
    Abort,
}

/// <summary>One scripted chat answer.</summary>
/// <param name="Kind">The behaviour.</param>
/// <param name="Text">The reply text.</param>
/// <param name="Reasoning">The <c>reasoning_content</c> of the reply, or null for none.</param>
/// <param name="StatusCode">The HTTP status of a <see cref="ModelStepKind.Status"/> step.</param>
/// <param name="Wait">The wait of a <see cref="ModelStepKind.Delay"/> step.</param>
/// <param name="FinishReason">The finish reason of the reply.</param>
internal sealed record ModelStep(ModelStepKind Kind, string Text = "", string? Reasoning = null, int StatusCode = 200, TimeSpan Wait = default, string FinishReason = "stop")
{
    /// <summary>Gets a step that closes the connection.</summary>
    public static ModelStep Abort { get; } = new(ModelStepKind.Abort);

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

    /// <summary>A reply after a wait in real time.</summary>
    /// <param name="wait">The wait.</param>
    /// <param name="text">The reply text.</param>
    /// <returns>The step.</returns>
    public static ModelStep DelayThenReply(TimeSpan wait, string text) => new(ModelStepKind.Delay, text, Wait: wait);
}

/// <summary>One request that reached the fake model server.</summary>
/// <param name="Path">The request path.</param>
/// <param name="Body">The request body.</param>
/// <param name="Authorization">The <c>Authorization</c> header, or null.</param>
internal sealed record ModelRequest(string Path, string Body, string? Authorization);

/// <summary>
/// An OpenAI-compatible model server on loopback Kestrel (research.md R30): <c>/v1/chat/completions</c> with scripted replies,
/// <c>reasoning_content</c>, delays, aborts and HTTP statuses, and <c>/health</c> with scripted statuses; it records every request.
/// </summary>
internal sealed class FakeModelServer : IDisposable
{
    /// <summary>The reply text when the chat script is empty.</summary>
    public const string DefaultReply = "A default reply.";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<ModelStep> _script = new();
    private readonly ConcurrentQueue<int> _healthScript = new();
    private readonly ConcurrentQueue<ModelRequest> _requests = new();
    private readonly ConcurrentQueue<ModelRequest> _healthRequests = new();
    private readonly SemaphoreSlim _chatSignal = new(0);

    private FakeModelServer(WebApplication app, Uri baseUrl)
    {
        this._app = app;
        this.BaseUrl = baseUrl;
    }

    /// <summary>Gets the base URL, with a trailing slash.</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets the chat requests in arrival order.</summary>
    public IReadOnlyList<ModelRequest> Requests => [.. this._requests];

    /// <summary>Gets the health requests in arrival order.</summary>
    public IReadOnlyList<ModelRequest> HealthRequests => [.. this._healthRequests];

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
        app.MapPost("/v1/chat/completions", (HttpContext context) => server!.ChatAsync(context));
        app.MapGet("/health", (HttpContext context) => server!.Health(context));
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        string address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        server = new FakeModelServer(app, new Uri(address.TrimEnd('/') + "/"));
        return server;
    }

    /// <summary>Queues chat behaviours, one per request; an empty queue answers <see cref="DefaultReply"/>.</summary>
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

    /// <summary>Waits until the given number of chat requests has arrived.</summary>
    /// <param name="count">The number of requests.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the requests have arrived.</returns>
    public async Task WaitForRequestsAsync(int count, CancellationToken cancellationToken)
    {
        while (this._requests.Count < count)
        {
            await this._chatSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this._chatSignal.Dispose();
    }

    private static string ReplyBody(ModelStep step)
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
            ["model"] = "fake-model",
            ["choices"] = new object[] { new Dictionary<string, object?> { ["index"] = 0, ["message"] = message, ["finish_reason"] = step.FinishReason } },
            ["usage"] = new Dictionary<string, int> { ["prompt_tokens"] = 10, ["completion_tokens"] = 5, ["total_tokens"] = 15 },
        });
    }

    private async Task ChatAsync(HttpContext context)
    {
        using StreamReader reader = new(context.Request.Body);
        string body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
        this._requests.Enqueue(new ModelRequest(context.Request.Path, body, context.Request.Headers.Authorization.FirstOrDefault()));
        this._chatSignal.Release();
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
            case ModelStepKind.Delay:
                try
                {
                    await Task.Delay(step.Wait, context.RequestAborted).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                break;
        }

        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(ReplyBody(step), context.RequestAborted).ConfigureAwait(false);
    }

    private IResult Health(HttpContext context)
    {
        this._healthRequests.Enqueue(new ModelRequest(context.Request.Path, string.Empty, context.Request.Headers.Authorization.FirstOrDefault()));
        int status = this._healthScript.TryDequeue(out int next) ? next : (int)HttpStatusCode.OK;
        return Results.StatusCode(status);
    }
}
