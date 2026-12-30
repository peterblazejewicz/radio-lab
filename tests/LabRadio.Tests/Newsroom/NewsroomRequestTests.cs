// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using LabRadio.Director.Host;
using LabRadio.Tests.Display;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// Tests for what a client sends with a request for the newsroom stream: it changes nothing, a body that is no input of a run is refused,
/// and no text of it and no token stays in the radio. Every text of a client holds one mark, which the searches look for.
/// </summary>
public sealed class NewsroomRequestTests : IDisposable
{
    private const string StreamRoute = "/newsroom";
    private const string Mark = "marked-client-text";
    private const string WrongToken = "wrong-token-wrong-token-wrong-token-0";
    private const string AspNetCoreSource = "Microsoft.AspNetCore";
    private const int MaxBodyBytes = 16384;

    /// <summary>A body with every part that the protocol has for a client, each with a marked text.</summary>
    private const string FullBody = """
        {
          "threadId":"marked-client-text-thread","runId":"marked-client-text-run","parentRunId":"marked-client-text-parent",
          "state":{"personas":[{"id":"feed_intake","name":"marked-client-text","state":"failed","started_at":null,"count":7}]},
          "messages":[
            {"id":"m1","role":"user","content":"marked-client-text"},
            {"id":"m2","role":"assistant","content":"marked-client-text","toolCalls":[{"id":"c1","type":"function","function":{"name":"marked-client-text","arguments":"{}"}}]},
            {"id":"m3","role":"tool","toolCallId":"c1","content":"marked-client-text"}],
          "tools":[{"name":"marked-client-text","description":"marked-client-text","parameters":{"type":"object"}}],
          "context":[{"description":"marked-client-text","value":"marked-client-text"}],
          "forwardedProps":{"note":"marked-client-text"}
        }
        """;

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-newsroom-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A client that sends messages, tools, a state and the ids of the run of another client gets the states that a client gets that sends
    /// nothing. Of its texts only the ids of the thread and the run come back, in the first event of its own stream.
    /// </summary>
    [Fact]
    public async Task Stream_MessagesToolsStateAndTheIdsOfAnotherRun_GivesTheSameStatesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        using NewsroomStream other = await NewsroomStream.OpenAsync(host, FullBody);
        await other.NextAsync();
        await other.NextAsync();

        // Act
        using NewsroomStream sender = await NewsroomStream.OpenAsync(host, FullBody);
        JsonNode[] sent = [await sender.NextAsync(), await sender.NextAsync()];
        using NewsroomStream plain = await NewsroomStream.OpenAsync(host);
        JsonNode[] none = [await plain.NextAsync(), await plain.NextAsync()];

        // Assert
        Assert.Equal(
            """{"type":"RUN_STARTED","threadId":"marked-client-text-thread","runId":"marked-client-text-run","protocolVersion":"1.0"}""",
            sent[0].ToJsonString());
        Assert.Equal("STATE_SNAPSHOT", (string?)none[1]["type"]);
        Assert.Equal(none[1].ToJsonString(), sent[1].ToJsonString());
        Assert.DoesNotContain(none, e => e.ToJsonString().Contains(Mark, StringComparison.Ordinal));
    }

    /// <summary>
    /// A message, a tool or an answer that has a valid form, but that the AG-UI server cannot turn into its own types, is ignored as every
    /// other one: the stream opens, and no exception with the text of the client leaves the route.
    /// </summary>
    /// <param name="part">The part of the body.</param>
    [Theory]
    [InlineData("""{"messages":[{"id":"m1","role":"user","content":[{"type":"image","source":{"type":"data","value":"aGk=","mimeType":"marked-client-text"}}]}]}""")]
    [InlineData("""{"messages":[{"id":"m1","role":"user","content":[{"type":"image","source":{"type":"data","value":"marked-client-text","mimeType":"image/png"}}]}]}""")]
    [InlineData("""{"messages":null}""")]
    [InlineData("""{"messages":[null]}""")]
    [InlineData("""{"tools":[null]}""")]
    [InlineData("""{"tools":[{"name":"","description":"marked-client-text"}]}""")]
    [InlineData("""{"resume":[{"interruptId":""}]}""")]
    public async Task Stream_PartThatTheServerCannotConvert_IsIgnoredAsync(string part)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host, part);
        string?[] events = [(string?)(await stream.NextAsync())["type"], (string?)(await stream.NextAsync())["type"]];

        // Assert
        Assert.Equal(HttpStatusCode.OK, stream.Response.StatusCode);
        Assert.Equal(["RUN_STARTED", "STATE_SNAPSHOT"], events);
    }

    /// <summary>
    /// A body that is no JSON object, or that has a field of a wrong type or an unknown role, gets 400, and another content type 415: always
    /// without a body, also in the development environment, where the framework would answer with the text of the client.
    /// </summary>
    /// <param name="environment">The name of the environment.</param>
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Stream_BodyIsNoInputOfARun_Gives400Or415WithoutABodyAsync(string environment)
    {
        // Arrange
        string[] bodies =
        [
            string.Empty, "null", "[]", "\"marked-client-text\"", "{", "{\"marked-client-text", "{\"threadId\":1}", "{\"messages\":\"marked-client-text\"}",
            "{\"messages\":[{\"id\":\"m1\",\"role\":\"marked-client-text\",\"content\":\"\"}]}", "{\"messages\":[1]}", "{\"messages\":[{\"role\":1}]}",
            "{\"messages\":[{\"id\":1,\"role\":\"user\",\"content\":\"\"}]}", "{\"messages\":[{\"id\":\"m1\",\"role\":\"user\",\"content\":1}]}",
            "{\"messages\":[{\"id\":\"m1\",\"role\":\"user\",\"content\":[1]}]}", "{\"messages\":[{\"id\":\"m1\",\"role\":\"user\",\"content\":[{\"type\":1}]}]}",
            "{\"tools\":\"marked-client-text\"}", "{\"tools\":[1]}", "{\"context\":[1]}", "{\"resume\":[1]}", "{\"state\":" + new string('[', 100) + new string(']', 100) + "}",
        ];
        await using WebApplication app = this.HostOnAPort(environment);
        await app.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient client = new() { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        HttpRequestMessage otherType = NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken);
        otherType.Content = new StringContent(Mark, Encoding.UTF8, "text/" + Mark);

        // Act
        List<(string Sent, (HttpStatusCode, string) Answer)> answers = [];
        foreach (string body in bodies)
        {
            using NewsroomStream refused = await NewsroomStream.SendAsync(client, NewsroomStream.Request(body, bearerToken: DirectorTestHost.ReadOnlyToken));
            answers.Add((body, await refused.RefusalAsync()));
        }

        using NewsroomStream notJson = await NewsroomStream.SendAsync(client, otherType);

        // Assert
        Assert.All(answers, a => Assert.Equal((a.Sent, (HttpStatusCode.BadRequest, string.Empty)), a));
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, string.Empty), await notJson.RefusalAsync());
    }

    /// <summary>
    /// A body of 16,384 bytes opens the stream; one byte more gets 413 without a body, with its length in the head of the request or not,
    /// also in the development environment. Only a real server has this limit, so the host listens on a port.
    /// </summary>
    /// <param name="environment">The name of the environment.</param>
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Stream_BodyOverTheLimit_Gives413WithoutABodyAsync(string environment)
    {
        // Arrange
        await using WebApplication app = this.HostOnAPort(environment);
        await app.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient client = new() { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        HttpRequestMessage chunked = NewsroomStream.Request(BodyOf(MaxBodyBytes + 1), bearerToken: DirectorTestHost.ReadOnlyToken);
        chunked.Headers.TransferEncodingChunked = true;

        // Act
        HttpStatusCode largest;
        using (NewsroomStream stream = await NewsroomStream.SendAsync(client, NewsroomStream.Request(BodyOf(MaxBodyBytes), bearerToken: DirectorTestHost.ReadOnlyToken)))
        {
            largest = stream.Response.StatusCode;
        }

        using NewsroomStream tooLarge = await NewsroomStream.SendAsync(client, NewsroomStream.Request(BodyOf(MaxBodyBytes + 1), bearerToken: DirectorTestHost.ReadOnlyToken));
        using NewsroomStream tooLargeChunked = await NewsroomStream.SendAsync(client, chunked);

        // Assert
        Assert.Equal(HttpStatusCode.OK, largest);
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, string.Empty), await tooLarge.RefusalAsync());
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, string.Empty), await tooLargeChunked.RefusalAsync());
    }

    /// <summary>
    /// Accepted and refused requests with a marked text in the body, the query, the headers of the trace and the content type: no text of a
    /// client, no id of its trace and no token is in a log line, its attributes or its scopes, also with the lines of the framework from Debug
    /// on, in an exported span or in a file. No request for the stream has an exported span, and its lines have the ids of a trace that is not
    /// recorded; one for another route has a span, with the text of its trace header.
    /// </summary>
    [Fact]
    public async Task Search_AcceptedAndRefusedRequests_FindsNoTokenAndNoTextOfAClientAsync()
    {
        // Arrange
        ActivityTraceId trace = ActivityTraceId.CreateRandom();
        ActivitySpanId clientSpan = ActivitySpanId.CreateRandom();
        ActivityTraceId otherTrace = ActivityTraceId.CreateRandom();
        List<LogRecord> logs = [];
        SpanRecorder spans = new();
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt), configure: builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Debug);
            builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs));
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
        });
        string cookie = await LanPageRig.CookieAsync(host);
        string unknownRole = FullBody.Replace("\"role\":\"user\"", "\"role\":\"marked-client-text\"", StringComparison.Ordinal);
        HttpRequestMessage otherType = NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken);
        otherType.Content = new StringContent(Mark, Encoding.UTF8, "text/" + Mark);
        HttpRequestMessage otherMethod = NewsroomStream.Request(FullBody, bearerToken: DirectorTestHost.ReadOnlyToken);
        otherMethod.Method = HttpMethod.Put;
        HttpRequestMessage otherCharset = NewsroomStream.Request(FullBody, bearerToken: DirectorTestHost.ReadOnlyToken);
        otherCharset.Content!.Headers.ContentType = new MediaTypeHeaderValue("application/json", Mark);
        HttpRequestMessage brokenType = NewsroomStream.Request(FullBody, bearerToken: DirectorTestHost.ReadOnlyToken);
        brokenType.Content!.Headers.Remove("Content-Type");
        brokenType.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=\"" + Mark);
        HttpRequestMessage[] requests =
        [
            NewsroomStream.Request(FullBody, bearerToken: DirectorTestHost.ReadOnlyToken),
            otherCharset,
            NewsroomStream.Request(FullBody, cookie: cookie),
            NewsroomStream.Request(FullBody),
            NewsroomStream.Request(FullBody, bearerToken: WrongToken),
            NewsroomStream.Request(FullBody, bearerToken: HostTestConfig.ControlToken),
            NewsroomStream.Request(FullBody, bearerToken: DirectorTestHost.LanPageToken),
            NewsroomStream.Request(FullBody, cookie: LanPageRig.Forged(cookie)),
            NewsroomStream.Request(unknownRole, bearerToken: DirectorTestHost.ReadOnlyToken),
            otherType,
            brokenType,
            otherMethod,
        ];
        HttpRequestMessage brokenTrace = NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken);
        brokenTrace.Headers.Add("traceparent", Mark);
        brokenTrace.Headers.Add("tracestate", "vendor=" + Mark);

        // Act
        List<int> statuses = [];
        foreach (HttpRequestMessage request in requests)
        {
            AddTrace(request, trace, clientSpan);
            request.RequestUri = new Uri($"{StreamRoute}?{Mark}={Mark}&token={DirectorTestHost.ReadOnlyToken}", UriKind.Relative);
            using NewsroomStream stream = await NewsroomStream.SendAsync(host.Client, request);
            statuses.Add((int)stream.Response.StatusCode);
        }

        (await NewsroomStream.SendAsync(host.Client, brokenTrace)).Dispose();
        using HttpRequestMessage otherRoute = new(HttpMethod.Get, LanPageRig.SignInRoute);
        AddTrace(otherRoute, otherTrace, ActivitySpanId.CreateRandom());
        (await host.Client.SendAsync(otherRoute, TestContext.Current.CancellationToken)).Dispose();
        await Eventually.HoldsAsync(() => RequestSpans(spans, trace).Length == requests.Length && RequestSpans(spans, otherTrace).Length == 1);
        await host.StopAsync();

        // Assert
        Assert.Equal([200, 200, 200, 401, 401, 401, 401, 401, 400, 415, 415, 405], statuses);
        Assert.DoesNotContain(spans.Ended, s => s.TraceId == trace && s.Recorded);
        Assert.DoesNotContain(
            spans.Ended,
            s => s.TraceId != otherTrace && s.Recorded && $"{SpanRecorder.Describe(s)} {s.TraceStateString} {s.ParentId}".Contains(Mark, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(spans.Ended, s => s.TraceId == otherTrace && s.Recorded && s.TraceStateString == "vendor=" + Mark);
        string[] lines = [.. host.Logs.Messages, .. logs.Select(DisplayLeakTests.Describe)];
        Assert.Contains("Credential ReadOnlyToken present but not accepted.", lines);
        Assert.Contains(lines, line => line.Contains("RequestPath=" + StreamRoute, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Request matched endpoint", StringComparison.Ordinal));
        string[] files = [.. Directory.EnumerateFiles(host.StateRoot, "*", SearchOption.AllDirectories).Select(File.ReadAllText)];
        Assert.NotEmpty(files);
        string[] marked =
        [
            Mark, WrongToken, HostTestConfig.ControlToken, DirectorTestHost.LanPageToken, DirectorTestHost.ReadOnlyToken,
            cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..], trace.ToHexString(), clientSpan.ToHexString(),
        ];
        Assert.DoesNotContain(logs, line => line.TraceId == trace);
        Assert.All(
            logs.Where(line => LogScopes.AttributesOf(line).Contains(new KeyValuePair<string, object?>("RequestPath", StreamRoute))),
            line => Assert.True(line.TraceId != default && !line.TraceFlags.HasFlag(ActivityTraceFlags.Recorded)));
        Assert.DoesNotContain(lines.Concat(files), text => marked.Any(mark => text.Contains(mark, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A text that a client sends as the continuation of the history over MCP is in no log line, no attribute, no scope and no span.</summary>
    [Fact]
    public async Task History_TextAsContinuation_IsInNoLineAndNoSpanAsync()
    {
        // Arrange
        ActivityTraceId trace = ActivityTraceId.CreateRandom();
        List<LogRecord> logs = [];
        SpanRecorder spans = new();
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt), configure: builder =>
        {
            builder.Logging.AddFilter("LabRadio", LogLevel.Trace);
            builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(logs));
            builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
        });
        using HttpRequestMessage request = new(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"history","arguments":{"continuation":"marked-client-text"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HostTestConfig.ControlToken);
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
        string reply = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => RequestSpans(spans, trace).Length == 1);
        await host.StopAsync();

        // Assert
        Assert.Contains("\"error\":\"invalid_continuation\"", reply, StringComparison.Ordinal);
        string[] lines = [.. host.Logs.Messages, .. logs.Select(DisplayLeakTests.Describe)];
        string[] traced = [.. spans.Ended.Where(s => s.TraceId == trace).Select(SpanRecorder.Describe)];
        Assert.Contains("MCP tool history ended: invalid_continuation", lines);
        Assert.Contains(lines, line => line.Contains("Outcome=invalid_continuation", StringComparison.Ordinal));
        Assert.Contains(traced, span => span.StartsWith("Microsoft.AspNetCore.Hosting.HttpRequestIn", StringComparison.Ordinal));
        Assert.DoesNotContain(lines.Concat(traced), text => text.Contains(Mark, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A host that listens on a free port when it starts. The framework takes the environment only when the builder is made.</summary>
    private WebApplication HostOnAPort(string environment)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, StationRig.SpeechPlaceholder);
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false, environment);
        builder.AddDirector(isLinux: false);
        builder.Services.AddDirectorTestServices();
        SocketServer.UseSocket(builder);
        WebApplication app = builder.Build();
        app.MapDirector();
        return app;
    }

    /// <summary>A JSON object of exactly so many bytes.</summary>
    private static string BodyOf(int bytes)
    {
        const string Start = "{\"runId\":\"";
        const string End = "\"}";
        return Start + new string('x', bytes - Start.Length - End.Length) + End;
    }

    /// <summary>Puts a request into a trace of the test, with a marked text in each other header that tells of a trace.</summary>
    private static void AddTrace(HttpRequestMessage request, ActivityTraceId trace, ActivitySpanId span)
    {
        request.Headers.Add("traceparent", $"00-{trace}-{span}-01");
        request.Headers.Add("tracestate", "vendor=" + Mark);
        request.Headers.Add("baggage", "key=" + Mark);
        request.Headers.Add("Request-Id", Mark);
    }

    private static Activity[] RequestSpans(SpanRecorder spans, ActivityTraceId trace) => [.. spans.Ended.Where(s => s.TraceId == trace && s.Source.Name == AspNetCoreSource)];
}
