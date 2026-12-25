// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Agent;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the service behind the writer agent: the request to the model server, the corpus, and the typed error of each failure.</summary>
public sealed class WriterServiceTests : IDisposable
{
    private const string Instructions =
        "You write short items for a radio news bulletin.\n"
        + "Restate the news item as a newsroom flash: one or two short spoken English sentences.\n"
        + "Use only the facts in the title. Do not add any name, number, date, place, cause or background that is not in it.\n"
        + "Keep the names of the people, organisations and places in the title.\n"
        + "Keep every number as written.\n"
        + "Never name a news agency, newspaper, publisher or other source.\n"
        + "Use your own wording. Do not copy long phrases from the input.\n"
        + "Reply with the flash text only: no heading, no quotes, no comments.";

    private const string Key = "write:hall:1";
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string ModelFile = "test-model.gguf";
    private const string ModelApiKey = "unit-test-writer-api-key-0123456789";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-service-").FullName;
    private readonly TrackingTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly HttpClient _http = new();

    /// <summary>Initializes a new instance of the <see cref="WriterServiceTests"/> class.</summary>
    public WriterServiceTests() =>
        this._loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(this._logs).SetMinimumLevel(LogLevel.Trace));

    private string CorpusPath => Path.Combine(this._stateRoot, "replay", "writer.jsonl");

    /// <inheritdoc/>
    public void Dispose()
    {
        this._http.Dispose();
        this._loggerFactory.Dispose();
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>The request holds exactly the system and user messages, the model file, temperature 0, seed 42 and the output limit, and it goes with the API key.</summary>
    [Fact]
    public async Task WriteAsync_OneTitle_SendsTheFrozenRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The ferry adds a late run."));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Success(Key, new WriteResult("The ferry adds a late run.", PromptSha256, ModelFile, WriteSource.Model, Recorded: true)), reply);
        ModelRequest request = Assert.Single(server.Requests);
        Assert.Equal("/v1/chat/completions", request.Path);
        Assert.Equal("Bearer " + ModelApiKey, request.Authorization);
        using JsonDocument body = JsonDocument.Parse(request.Body);
        JsonElement root = body.RootElement;
        Assert.Equal(["max_completion_tokens", "messages", "model", "seed", "temperature"], root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(ModelFile, root.GetProperty("model").GetString());
        JsonElement[] messages = [.. root.GetProperty("messages").EnumerateArray()];
        Assert.Equal(2, messages.Length);
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal(Instructions, ContentText(messages[0]));
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("Title: Ferry adds a late run", ContentText(messages[1]));
        Assert.Equal(0, root.GetProperty("temperature").GetInt32());
        Assert.Equal(42, root.GetProperty("seed").GetInt64());
        Assert.Equal(128, root.GetProperty("max_completion_tokens").GetInt32());
    }

    /// <summary>Each call gets a new session: the second request holds no history of the first.</summary>
    [Fact]
    public async Task WriteAsync_TwoTitles_SendsNoHistoryAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        await service.WriteAsync(Key, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);
        await service.WriteAsync(Key, Payload("Market opens a new hall"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, server.Requests.Count);
        using JsonDocument second = JsonDocument.Parse(server.Requests[1].Body);
        JsonElement[] messages = [.. second.RootElement.GetProperty("messages").EnumerateArray()];
        Assert.Equal(2, messages.Length);
        Assert.Equal("Title: Market opens a new hall", ContentText(messages[1]));
    }

    /// <summary>An empty text of the model is a result.</summary>
    [Fact]
    public async Task WriteAsync_EmptyReply_IsAResultAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply(string.Empty));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(string.Empty, reply.Result?.Text);
    }

    /// <summary>A refused connection gives <c>model_unreachable</c>.</summary>
    [Fact]
    public async Task WriteAsync_RefusedConnection_GivesModelUnreachableAsync()
    {
        // Arrange
        using WriterService service = this.Create(FakeSpeechServer.ClosedPortUrl());

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.ModelUnreachable), reply);
    }

    /// <summary>A connection that breaks before the reply or inside it gives <c>model_unreachable</c>, after one request.</summary>
    /// <param name="insideTheReply">Whether the reply has begun.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_BrokenConnection_GivesModelUnreachableAsync(bool insideTheReply)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(insideTheReply ? ModelStep.Cut : ModelStep.Abort);
        using StatusRecorder recorder = new();
        using HttpClient http = new(recorder);
        using WriterService service = WriterTestHost.CreateService(http, this._stateRoot, server.BaseUrl, this._time, this._loggerFactory);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(insideTheReply ? [200] : [], recorder.Statuses);
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.ModelUnreachable), reply);
        Assert.Single(server.Requests);
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>An HTTP error status gives <c>model_error</c> after one request, and one log line names the status.</summary>
    /// <param name="status">The status.</param>
    [Theory]
    [InlineData(401)]
    [InlineData(503)]
    public async Task WriteAsync_ErrorStatus_GivesModelErrorAsync(int status)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Status(status));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.ModelError), reply);
        Assert.Single(server.Requests);
        Assert.Contains($"Write call {Key} failed: model_error (HTTP {status}).", this._logs.Messages);
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>A reply that is not a chat completion gives <c>model_error</c> and is not recorded.</summary>
    /// <param name="body">The body of the 200 reply.</param>
    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    public async Task WriteAsync_UnreadableReply_GivesModelErrorAsync(string body)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Raw(200, body));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.ModelError), reply);
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>A record is used only when the request allows it; otherwise the model server is asked again and its reply is recorded again.</summary>
    [Fact]
    public async Task WriteAsync_RecordedRequestNotAllowed_AsksTheModelServerAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("A second reply."));
        using WriterService service = this.Create(server.BaseUrl);
        await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("A second reply.", PromptSha256, ModelFile, WriteSource.Model, Recorded: true), reply.Result);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(2, (await this.ReadCorpusAsync()).Length);
    }

    /// <summary>When the request allows it, a record of an earlier process answers: no request reaches the model server and nothing is recorded again.</summary>
    [Fact]
    public async Task WriteAsync_RecordedRequestAllowed_AnswersFromTheCorpusAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("A second reply."));
        using (WriterService earlier = this.Create(server.BaseUrl))
        {
            await earlier.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);
        }

        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens", allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("The hall opens.", PromptSha256, ModelFile, WriteSource.Corpus, Recorded: true), reply.Result);
        Assert.Single(server.Requests);
        Assert.Single(await this.ReadCorpusAsync());
    }

    /// <summary>When the request allows a record and there is none, the model server is asked once and its reply is recorded once.</summary>
    [Fact]
    public async Task WriteAsync_UnrecordedRequestAllowed_AsksTheModelServerAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The ferry adds a late run."));
        using WriterService service = this.Create(server.BaseUrl);
        await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Ferry adds a late run", allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("The ferry adds a late run.", PromptSha256, ModelFile, WriteSource.Model, Recorded: true), reply.Result);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(
            ["Title: Hall opens", "Title: Ferry adds a late run"],
            (await this.ReadCorpusAsync()).Select(line => JsonElement.Parse(line).GetProperty("input").GetString()));
    }

    /// <summary>A reply with reasoning is refused, and it is refused again from the corpus, with no new request.</summary>
    [Fact]
    public async Task WriteAsync_RecordedReasoningReplyAllowed_GivesReasoningAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "I should restate the title."), ModelStep.Reply("A second reply."));
        using WriterService service = this.Create(server.BaseUrl);
        WriteEnvelope first = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope second = await service.WriteAsync(Key, Payload("Hall opens", allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.Reasoning), first);
        Assert.Equal(WriteEnvelope.Failure(Key, WriteErrorCode.Reasoning), second);
        Assert.Single(server.Requests);
        Assert.Single(await this.ReadCorpusAsync());
    }

    /// <summary>When the corpus cannot be written, the text is still the result, marked as not recorded, with one error line.</summary>
    [Fact]
    public async Task WriteAsync_CorpusNotWritable_GivesTheTextNotRecordedAsync()
    {
        // Arrange
        Directory.CreateDirectory(this.CorpusPath);
        using ListLoggerProvider errors = new(LogLevel.Error);
        this._loggerFactory.AddProvider(errors);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("The hall opens.", PromptSha256, ModelFile, WriteSource.Model, Recorded: false), reply.Result);
        Assert.Single(errors.Messages);
    }

    /// <summary>A corpus that cannot be read holds no record: the model server gives the text, with one warning that names no path.</summary>
    [Fact]
    public async Task WriteAsync_CorpusNotReadable_GivesTheTextOfTheModelServerAsync()
    {
        // Arrange
        Directory.CreateDirectory(Path.GetDirectoryName(this.CorpusPath)!);
        using FileStream locked = new(this.CorpusPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(Key, new WritePayload("Hall opens", AllowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("The hall opens.", PromptSha256, ModelFile, WriteSource.Model, Recorded: false), reply.Result);
        Assert.Single(this._logs.Messages, "The replay corpus cannot be read, so it gives no record (IOException).");
        Assert.DoesNotContain(this._logs.Messages, m => m.Contains(this._stateRoot, StringComparison.Ordinal));
    }

    /// <summary>An answered call logs its key, its origin and whether it is recorded, once.</summary>
    [Fact]
    public async Task WriteAsync_AnsweredCall_LogsKeyOriginAndRecordedAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        await service.WriteAsync(Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            $"Write call {Key} answered: source model, recorded True, replay key 7a97c5106116e30151bca9ca4786ac89c1339b210f46d62e188a9a7a42a172d2.",
            Assert.Single(this._logs.Messages, m => m.Contains(Key, StringComparison.Ordinal)));
    }

    /// <summary>No log line, at any level, and no error reply holds the title, the prompt, the reply, the API key or the error body of the model server.</summary>
    [Fact]
    public async Task WriteAsync_ResultsAndFailures_LogNoTextAndNoSecretAsync()
    {
        // Arrange
        const string Title = "Hall opens";
        const string Reply = "The hall is open now.";
        const string ErrorBody = "error-body-of-the-model-server";
        const string Reasoning = "reasoning-of-the-model";
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(
            ModelStep.Reply(Reply),
            ModelStep.Raw(500, ErrorBody),
            ModelStep.Raw(200, ErrorBody),
            ModelStep.Reply(Reply, Reasoning),
            ModelStep.Abort);
        using WriterService service = this.Create(server.BaseUrl);
        List<WriteEnvelope> replies = [];

        // Act
        for (int call = 0; call < 5; call++)
        {
            replies.Add(await service.WriteAsync(Key, Payload(Title), TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.Equal(
            [null, WriteErrorCode.ModelError, WriteErrorCode.ModelError, WriteErrorCode.Reasoning, WriteErrorCode.ModelUnreachable],
            replies.Select(r => r.Error?.Code));
        Assert.All(replies.Skip(1), r => Assert.Null(r.Error!.Detail));
        Assert.Equal(5, this._logs.Messages.Count(m => m.Contains(Key, StringComparison.Ordinal)));
        Assert.All(this._logs.Messages, line => Assert.All([Title, Reply, ErrorBody, Reasoning, ModelApiKey, "radio news bulletin"], text => Assert.DoesNotContain(text, line)));
    }

    private static WritePayload Payload(string title, bool allowRecorded = false) => new(title, allowRecorded);

    private static string? ContentText(JsonElement message)
    {
        JsonElement content = message.GetProperty("content");
        return content.ValueKind == JsonValueKind.String
            ? content.GetString()
            : string.Concat(content.EnumerateArray().Select(part => part.GetProperty("text").GetString()));
    }

    private Task<string[]> ReadCorpusAsync() => File.ReadAllLinesAsync(this.CorpusPath, TestContext.Current.CancellationToken);

    private WriterService Create(Uri modelBaseUrl) => WriterTestHost.CreateService(this._http, this._stateRoot, modelBaseUrl, this._time, this._loggerFactory);

    /// <summary>Records the status of each response whose headers reached the client.</summary>
    private sealed class StatusRecorder() : DelegatingHandler(new SocketsHttpHandler())
    {
        public List<int> Statuses { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            this.Statuses.Add((int)response.StatusCode);
            return response;
        }
    }
}
