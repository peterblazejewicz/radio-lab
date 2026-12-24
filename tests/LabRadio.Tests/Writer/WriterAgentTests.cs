// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the writer agent: the chat request, the retry rules and the recorded replies of a resumed run.</summary>
public sealed class WriterAgentTests : IDisposable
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

    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-").FullName;
    private readonly TrackingTimeProvider _time = new(s_start);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>The request holds exactly the system and user messages, temperature 0, seed 42, the token cap and the bearer key.</summary>
    [Fact]
    public async Task WriteAsync_OneItem_SendsTheContractRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The ferry adds a late run."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Ferry adds a late run"), resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The ferry adds a late run.", null, "stop"), reply);
        ModelRequest request = Assert.Single(server.Requests);
        Assert.Equal("/v1/chat/completions", request.Path);
        Assert.Equal("Bearer unit-test-writer-api-key-0123456789", request.Authorization);
        using JsonDocument body = JsonDocument.Parse(request.Body);
        JsonElement root = body.RootElement;
        Assert.Equal("test-model.gguf", root.GetProperty("model").GetString());
        JsonElement[] messages = [.. root.GetProperty("messages").EnumerateArray()];
        Assert.Equal(2, messages.Length);
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal(Instructions, ContentText(messages[0]));
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("Title: Ferry adds a late run", ContentText(messages[1]));
        Assert.Equal(0, root.GetProperty("temperature").GetInt32());
        Assert.Equal(42, root.GetProperty("seed").GetInt64());
        Assert.Equal(128, root.GetProperty("max_completion_tokens").GetInt32());
        Assert.False(root.TryGetProperty("chat_template_kwargs", out _));
        Assert.False(root.TryGetProperty("tools", out _));
    }

    /// <summary>Each item gets a new session: the second request holds no history of the first.</summary>
    [Fact]
    public async Task WriteAsync_TwoItems_SendsNoHistoryAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        await writer.WriteAsync(Input("Ferry adds a late run"), resumed: false, TestContext.Current.CancellationToken);
        await writer.WriteAsync(Input("Market opens a new hall"), resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, server.Requests.Count);
        using JsonDocument second = JsonDocument.Parse(server.Requests[1].Body);
        JsonElement[] messages = [.. second.RootElement.GetProperty("messages").EnumerateArray()];
        Assert.Equal(2, messages.Length);
        Assert.Equal("Title: Market opens a new hall", ContentText(messages[1]));
    }

    /// <summary>Pinned first: a refused connection surfaces as <see cref="ClientResultException"/> with status 0.</summary>
    [Fact]
    public async Task GetResponseAsync_RefusedConnection_ThrowsClientResultExceptionWithStatusZeroAsync()
    {
        // Arrange
        using HttpClient http = new();
        IChatClient chat = new ChatClient(
            "test-model.gguf",
            new ApiKeyCredential("unit-test-writer-api-key-0123456789"),
            new OpenAIClientOptions { Endpoint = new Uri(FakeSpeechServer.ClosedPortUrl(), "v1"), RetryPolicy = new ClientRetryPolicy(0), Transport = new HttpClientPipelineTransport(http) })
            .AsIChatClient();

        // Act
        ClientResultException ex = await Assert.ThrowsAsync<ClientResultException>(() => chat.GetResponseAsync("ping", cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, ex.Status);
    }

    /// <summary>A failure with no HTTP response is retried once after <c>Writer:RetryDelay</c>.</summary>
    [Fact]
    public async Task WriteAsync_NoResponseThenReply_RetriesOnceAfterRetryDelayAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Abort, ModelStep.Reply("The hall opens."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        Task<WriterReply> write = writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterReply reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The hall opens.", null, "stop"), reply);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), this._time.GetUtcNow() - s_start);
    }

    /// <summary>A failure with no HTTP response on both attempts gives a transport error after one retry.</summary>
    [Fact]
    public async Task WriteAsync_NoResponseTwice_GivesTransportErrorAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Abort, ModelStep.Abort, ModelStep.Reply("Too late."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        Task<WriterReply> write = writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterReply reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.WriterError, null, WriterError.Transport, null), reply);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), this._time.GetUtcNow() - s_start);
    }

    /// <summary>An HTTP status is a writer error with no retry; the SDK retries nothing.</summary>
    [Fact]
    public async Task WriteAsync_HttpStatus_GivesHttpStatusErrorWithNoRetryAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Status(503), ModelStep.Reply("Too late."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.WriterError, null, WriterError.HttpStatus, null), reply);
        Assert.Single(server.Requests);
    }

    /// <summary>A hanging server is cut when the item budget expires on the time provider: a timeout error, no attempt past the budget.</summary>
    [Fact]
    public async Task WriteAsync_HangingServer_EndsAtTheItemBudgetAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang, ModelStep.Hang, ModelStep.Hang);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        Task<WriterReply> write = writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        this._time.Advance(TimeSpan.FromSeconds(20));
        WriterReply reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.WriterError, null, WriterError.Timeout, null), reply);
        Assert.Single(server.Requests);
    }

    /// <summary>
    /// A call with no reply ends at <c>Writer:CallTimeout</c> (8 s) on the time provider and is retried once after the retry delay
    /// (1 s).
    /// </summary>
    [Fact]
    public async Task WriteAsync_ReplyPastCallTimeout_EndsTheCallAndRetriesAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang, ModelStep.Reply("The hall opens."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        Task<WriterReply> write = writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterReply reply = await write.ConfigureAwait(true);

        // Assert: the second reply, so the first call was cut at the call timeout and not waited for.
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The hall opens.", null, "stop"), reply);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(TimeSpan.FromSeconds(9), this._time.GetUtcNow() - s_start);
    }

    /// <summary>
    /// The retry reuses the replay key as the idempotency key: both attempts log the same key, the corpus keeps it with the one
    /// answered call, and no request to the model server carries it.
    /// </summary>
    [Fact]
    public async Task WriteAsync_RetryAfterNoResponse_ReusesTheReplayKeyAsync()
    {
        // Arrange
        const string HallKey = "7a97c5106116e30151bca9ca4786ac89c1339b210f46d62e188a9a7a42a172d2";
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Abort, ModelStep.Reply("The hall opens."));
        ListLoggerProvider logs = new();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        WriterAgent writer = this.Create(server.BaseUrl, loggerFactory: loggerFactory);

        // Act
        Task<WriterReply> write = writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterReply reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(WriterReplyStatus.Ok, reply.Status);
        Assert.Equal(
            ["Writer call attempt 1 for item item-1, replay key " + HallKey + ".", "Writer call attempt 2 for item item-1, replay key " + HallKey + "."],
            logs.Messages.Where(m => m.Contains(HallKey, StringComparison.Ordinal)));
        string record = Assert.Single(await this.ReadCorpusAsync());
        using JsonDocument corpus = JsonDocument.Parse(record);
        Assert.Equal(HallKey, corpus.RootElement.GetProperty("key").GetString());
        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, r => Assert.DoesNotContain(HallKey, r.Path + r.Body + r.Authorization, StringComparison.Ordinal));
    }

    /// <summary>
    /// Resumed in <c>live</c> mode, a request that an earlier process recorded is answered from the corpus: no request reaches the model
    /// server and the corpus gets no second line.
    /// </summary>
    [Fact]
    public async Task WriteAsync_ResumedRecordedRequest_SendsNothingAndRecordsNothingAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("A second reply."));
        await this.Create(server.BaseUrl).WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Hall opens"), resumed: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The hall opens.", null, "stop"), reply);
        Assert.Single(server.Requests);
        Assert.Single(await this.ReadCorpusAsync());
    }

    /// <summary>Resumed in <c>live</c> mode, a request with no record goes to the model server once and its reply is recorded once.</summary>
    [Fact]
    public async Task WriteAsync_ResumedUnrecordedRequest_SendsOneRequestAndRecordsItAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The ferry adds a late run."));
        await this.Create(server.BaseUrl).WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Ferry adds a late run"), resumed: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The ferry adds a late run.", null, "stop"), reply);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(
            ["Title: Hall opens", "Title: Ferry adds a late run"],
            (await this.ReadCorpusAsync()).Select(line => JsonElement.Parse(line).GetProperty("input").GetString()));
    }

    /// <summary>Not resumed, a request that has a record is sent to the model server and its reply is recorded again.</summary>
    [Fact]
    public async Task WriteAsync_NotResumedRecordedRequest_SendsTheRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("A second reply."));
        await this.Create(server.BaseUrl).WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "A second reply.", null, "stop"), reply);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(2, (await this.ReadCorpusAsync()).Length);
    }

    /// <summary>Resumed, a recorded reasoning reply is rejected from the corpus as it was from the server, with no new request.</summary>
    [Fact]
    public async Task WriteAsync_ResumedRecordedReasoningReply_GivesReasoningErrorAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "I should restate the title."), ModelStep.Reply("A second reply."));
        await this.Create(server.BaseUrl).WriteAsync(Input("Hall opens"), resumed: false, TestContext.Current.CancellationToken);
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(Input("Hall opens"), resumed: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.WriterError, null, WriterError.Reasoning, "stop"), reply);
        Assert.Single(server.Requests);
        Assert.Single(await this.ReadCorpusAsync());
    }

    private static WriterInput Input(string title) => new("item-1", title, "Title: " + title);

    private static string? ContentText(JsonElement message)
    {
        JsonElement content = message.GetProperty("content");
        return content.ValueKind == JsonValueKind.String
            ? content.GetString()
            : string.Concat(content.EnumerateArray().Select(part => part.GetProperty("text").GetString()));
    }

    private Task<string[]> ReadCorpusAsync() =>
        File.ReadAllLinesAsync(Path.Combine(this._stateRoot, "replay", "writer.jsonl"), TestContext.Current.CancellationToken);

    private WriterAgent Create(Uri baseUrl, ILoggerFactory? loggerFactory = null)
    {
        IOptions<WriterSettings> settings = TestSettings.Writer(TestSettings.Configuration(this._stateRoot, baseUrl));
        HttpClient http = new();
        ReplayCorpus corpus = new(new StateRootPaths(this._stateRoot), NullLogger<ReplayCorpus>.Instance);
        return new WriterAgent(http, WriterPrompt.LoadEmbedded(), corpus, settings, this._time, loggerFactory ?? NullLoggerFactory.Instance);
    }
}
