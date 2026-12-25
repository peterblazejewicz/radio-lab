// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Agent;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the writer agent: the envelope in and out of both run methods, the metadata, and the typed error of each failure.</summary>
public sealed class WriterAgentTests : IDisposable
{
    private const string Key = "write:hall:1";
    private const string Request = """{"op":"write","version":1,"idempotency_key":"write:hall:1","payload":{"title":"Hall opens","allow_recorded":false}}""";
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";

    /// <summary>The limit of a call in the valid test configuration.</summary>
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(7);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-agent-").FullName;
    private readonly TrackingTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
    private readonly HttpClient _http = new();
    private readonly ListLoggerProvider _warnings = new(LogLevel.Warning);
    private readonly ILoggerFactory _loggerFactory;

    /// <summary>Initializes a new instance of the <see cref="WriterAgentTests"/> class.</summary>
    public WriterAgentTests() => this._loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(this._warnings));

    /// <inheritdoc/>
    public void Dispose()
    {
        this._http.Dispose();
        this._loggerFactory.Dispose();
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>Both run methods answer a request with the same envelope, in one text.</summary>
    /// <param name="streaming">Whether the streaming run method is called.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_ValidRequest_GivesTheResultEnvelopeAsync(bool streaming)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using WriterService service = this.CreateService(server.BaseUrl);

        // Act
        string reply = await RunAsync(this.CreateAgent(service), [new TextContent(Request)], Metadata(), streaming, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            """{"op":"write","version":1,"idempotency_key":"write:hall:1","result":{"text":"The hall opens.","prompt_sha256":"PROMPT","model_file":"test-model.gguf","source":"model","recorded":true}}""".Replace("PROMPT", PromptSha256, StringComparison.Ordinal),
            reply);
        Assert.Single(server.Requests);
    }

    /// <summary>A request that is not valid gives its typed error from both run methods, with no model call and one warning without the title.</summary>
    /// <param name="request">The request text.</param>
    /// <param name="expected">The reply.</param>
    /// <param name="warning">The log line.</param>
    [Theory]
    [InlineData("not json", """{"op":"write","version":1,"idempotency_key":null,"error":{"code":"invalid_envelope","message":"The envelope is invalid.","detail":"envelope"}}""", "Write request (null) refused: invalid_envelope.")]
    [InlineData("""{"op":"write","version":1,"idempotency_key":"a b","payload":{"title":"Hall opens","allow_recorded":false}}""", """{"op":"write","version":1,"idempotency_key":null,"error":{"code":"invalid_envelope","message":"The envelope is invalid.","detail":"idempotency_key"}}""", "Write request (null) refused: invalid_envelope.")]
    [InlineData("""{"op":"write","version":1,"idempotency_key":"k","payload":{"title":"Hall opens"}}""", """{"op":"write","version":1,"idempotency_key":"k","error":{"code":"invalid_envelope","message":"The envelope is invalid.","detail":"payload.allow_recorded"}}""", "Write request k refused: invalid_envelope.")]
    [InlineData("""{"op":"speak","version":1,"idempotency_key":"k","payload":{"title":"Hall opens","allow_recorded":false}}""", """{"op":"write","version":1,"idempotency_key":"k","error":{"code":"unsupported_op","message":"The operation is not supported.","detail":"speak"}}""", "Write request k refused: unsupported_op.")]
    [InlineData("""{"op":"write","version":2,"idempotency_key":"k","payload":{"title":"Hall opens","allow_recorded":false}}""", """{"op":"write","version":1,"idempotency_key":"k","error":{"code":"unsupported_version","message":"The envelope version is not supported.","detail":"2"}}""", "Write request k refused: unsupported_version.")]
    [InlineData("""{"op":"write","version":1,"idempotency_key":"k","payload":{"title":" ","allow_recorded":false}}""", """{"op":"write","version":1,"idempotency_key":"k","error":{"code":"invalid_title","message":"The title is empty or too long."}}""", "Write request k refused: invalid_title.")]
    public async Task Run_InvalidRequest_GivesTheTypedErrorAsync(string request, string expected, string warning)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.CreateService(server.BaseUrl);
        WriterAgent agent = this.CreateAgent(service);

        // Act
        string reply = await RunAsync(agent, [new TextContent(request)], Metadata(), streaming: false, TestContext.Current.CancellationToken);
        string streamed = await RunAsync(agent, [new TextContent(request)], Metadata(), streaming: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, reply);
        Assert.Equal(reply, streamed);
        Assert.Empty(server.Requests);
        Assert.Equal([warning, warning], this._warnings.Messages);
    }

    /// <summary>Metadata that differs from the envelope, has another type or is missing gives <c>invalid_envelope</c> with the key, and no model call.</summary>
    /// <param name="metadata">The metadata as JSON; null for a request without any.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"op":"write"}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"op":"speak","version":1}""")]
    [InlineData("""{"op":"write","version":2}""")]
    [InlineData("""{"op":1,"version":1}""")]
    [InlineData("""{"op":"write","version":"1"}""")]
    [InlineData("""{"op":null,"version":null}""")]
    [InlineData("""{"op":"\ud800","version":1}""")]
    public async Task Run_MetadataNotThatOfTheEnvelope_GivesInvalidEnvelopeAsync(string? metadata)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.CreateService(server.BaseUrl);
        AgentRunOptions? options = metadata is null ? null : Metadata(metadata);

        // Act
        string reply = await RunAsync(this.CreateAgent(service), [new TextContent(Request)], options, streaming: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            """{"op":"write","version":1,"idempotency_key":"write:hall:1","error":{"code":"invalid_envelope","message":"The envelope is invalid.","detail":"metadata"}}""",
            reply);
        Assert.Empty(server.Requests);
        Assert.Equal(["Write request write:hall:1 refused: invalid_envelope."], this._warnings.Messages);
    }

    /// <summary>A message with no part, a second part or a part that is no text is not an envelope.</summary>
    /// <param name="texts">The number of text parts, each a valid request.</param>
    /// <param name="data">The number of parts that are no text.</param>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    public async Task Run_NotOneTextPart_GivesInvalidEnvelopeAsync(int texts, int data)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.CreateService(server.BaseUrl);
        List<AIContent> parts =
        [
            .. Enumerable.Range(0, texts).Select(_ => new TextContent(Request)),
            .. Enumerable.Range(0, data).Select(_ => new DataContent(new byte[] { 1 }, "application/octet-stream")),
        ];

        // Act
        string reply = await RunAsync(this.CreateAgent(service), parts, Metadata(), streaming: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            """{"op":"write","version":1,"idempotency_key":null,"error":{"code":"invalid_envelope","message":"The envelope is invalid.","detail":"envelope"}}""",
            reply);
        Assert.Empty(server.Requests);
    }

    /// <summary>Each failure of the model call or of the corpus is a typed error with its fixed message and no detail; no exception leaves the agent.</summary>
    /// <param name="code">The error code.</param>
    /// <param name="message">Its message.</param>
    [Theory]
    [InlineData("model_unreachable", "The model server gave no answer.")]
    [InlineData("model_timeout", "The model server did not answer in time.")]
    [InlineData("model_error", "The model server gave an error or an unreadable reply.")]
    [InlineData("reasoning", "The reply held reasoning.")]
    [InlineData("replay_miss", "The corpus has no record for the request.")]
    public async Task Run_FailedCall_GivesTheTypedErrorAsync(string code, string message)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(code switch
        {
            "model_unreachable" => ModelStep.Abort,
            "model_timeout" => ModelStep.Hang,
            "model_error" => ModelStep.Raw(500, "error-body"),
            _ => ModelStep.Reply("The hall opens.", reasoning: "I should restate the title."),
        });
        using WriterService service = this.CreateService(server.BaseUrl, mode: code == "replay_miss" ? "replay" : "live");

        // Act
        Task<string> run = RunAsync(this.CreateAgent(service), [new TextContent(Request)], Metadata(), streaming: true, TestContext.Current.CancellationToken);
        if (code == "model_timeout")
        {
            await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
            this._time.Advance(s_limit);
        }

        string reply = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(
            $$$"""{"op":"write","version":1,"idempotency_key":"{{{Key}}}","error":{"code":"{{{code}}}","message":"{{{message}}}"}}""",
            reply);
    }

    /// <summary>The caller's cancellation leaves the agent as such, from both run methods.</summary>
    /// <param name="streaming">Whether the streaming run method is called.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_CallerGone_ThrowsItsCancellationAsync(bool streaming)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang);
        using WriterService service = this.CreateService(server.BaseUrl);
        using CancellationTokenSource caller = new();
        Task<string> run = RunAsync(this.CreateAgent(service), [new TextContent(Request)], Metadata(), streaming, caller.Token);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>Runs the agent on one message and gives the text of its reply, which must be one text part.</summary>
    private static async Task<string> RunAsync(WriterAgent agent, IList<AIContent> parts, AgentRunOptions? options, bool streaming, CancellationToken cancellationToken)
    {
        ChatMessage message = new(ChatRole.User, parts);
        AgentResponse response = streaming
            ? await agent.RunStreamingAsync(message, session: null, options, cancellationToken).ToAgentResponseAsync(cancellationToken).ConfigureAwait(false)
            : await agent.RunAsync(message, session: null, options, cancellationToken).ConfigureAwait(false);
        return Assert.IsType<TextContent>(Assert.Single(Assert.Single(response.Messages).Contents)).Text;
    }

    private static AgentRunOptions Metadata() => Metadata("""{"op":"write","version":1}""");

    /// <summary>Gives the metadata of a request in the form in which the A2A server passes it to the agent.</summary>
    private static AgentRunOptions Metadata(string json)
    {
        AdditionalPropertiesDictionary properties = [];
        foreach (JsonProperty property in JsonElement.Parse(json).EnumerateObject())
        {
            properties[property.Name] = property.Value;
        }

        return new AgentRunOptions { AdditionalProperties = properties };
    }

    private WriterAgent CreateAgent(WriterService service) => new(service, this._loggerFactory.CreateLogger<WriterAgent>());

    private WriterService CreateService(Uri modelBaseUrl, string mode = "live") => WriterTestHost.CreateService(
        this._http,
        this._stateRoot,
        modelBaseUrl,
        this._time,
        change: values => values["LabRadio:Model:Mode"] = mode);
}
