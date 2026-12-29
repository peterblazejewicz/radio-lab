// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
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

    private const string TranslateInstructions = "Translate the Japanese newspaper headline into clear English. Give the translation only.";
    private const string WriteOp = "write";
    private const string TranslateOp = "translate";
    private const string JapaneseTitle = "新しい橋";
    private const string FirstTranslationSha256 = "4a3d92381381b7cf54bcc64f0676543437a54f07932da772db1b9be3fccb8549";
    private const string SecondTranslationSha256 = "15efc6c253300ca916a474d0a67bfd8e01164e6deae93ac2c9a8ae9c7ce49bed";
    private const string TranslatorModelFile = "test-translator.gguf";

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
    /// <param name="op">The operation.</param>
    /// <param name="title">The title.</param>
    /// <param name="instructions">The system message.</param>
    /// <param name="userMessage">The user message.</param>
    /// <param name="promptSha256">The hash of the prompt.</param>
    [Theory]
    [Skill("write", typeof(WriterService))]
    [InlineData(WriteOp, "Ferry adds a late run", Instructions, "Title: Ferry adds a late run", PromptSha256)]
    [InlineData(TranslateOp, JapaneseTitle, TranslateInstructions, JapaneseTitle, SecondTranslationSha256)]
    public async Task WriteAsync_OneTitle_SendsTheFrozenRequestAsync(string op, string title, string instructions, string userMessage, string promptSha256)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The ferry adds a late run."));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(op, Key, Payload(title), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Success(op, Key, new WriteResult("The ferry adds a late run.", promptSha256, ModelFile, WriteSource.Model, Recorded: true)), reply);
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
        Assert.Equal(instructions, ContentText(messages[0]));
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal(userMessage, ContentText(messages[1]));
        Assert.Equal(0, root.GetProperty("temperature").GetInt32());
        Assert.Equal(42, root.GetProperty("seed").GetInt64());
        Assert.Equal(128, root.GetProperty("max_completion_tokens").GetInt32());
    }

    /// <summary>In the role <c>translator</c> the request goes to the native route of the model server: the prompt as token ids, temperature 0, no prompt cache, the stop text and the configured token cap, with the API key.</summary>
    /// <param name="tokenCap">The configured token cap.</param>
    [Theory]
    [InlineData("200")]
    [InlineData("64")]
    public async Task WriteAsync_TranslatorRole_SendsTheTokenIdsOfThePromptAsync(string tokenCap)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The new bridge."));
        using WriterService service = this.CreateTranslator(server.BaseUrl, tokenCap);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Success(TranslateOp, Key, new WriteResult("The new bridge.", FirstTranslationSha256, TranslatorModelFile, WriteSource.Model, Recorded: true)), reply);
        ModelRequest request = Assert.Single(server.Requests);
        Assert.Equal("/completion", request.Path);
        Assert.Equal("Bearer " + ModelApiKey, request.Authorization);
        JsonElement expected = JsonElement.Parse(
            """{"prompt":[3,277,278,279,280,281,282,283,284,15,15,275,276,2,4],"temperature":0,"n_predict":TOKENS,"cache_prompt":false,"stop":["</s>"]}""".Replace("TOKENS", tokenCap, StringComparison.Ordinal));
        Assert.True(JsonElement.DeepEquals(expected, JsonElement.Parse(request.Body)), request.Body);
    }

    /// <summary>A translation comes back trimmed when the model ended it, by its end token or by the stop text, and empty when the token cap cut it.</summary>
    /// <param name="stopType">How the answer of the first model ended.</param>
    /// <param name="expected">The text of the result.</param>
    [Theory]
    [Skill("translate", typeof(WriterService))]
    [InlineData("eos", "The new bridge.")]
    [InlineData("word", "The new bridge.")]
    [InlineData("limit", "")]
    public async Task WriteAsync_TranslatorAnswerEnds_GivesTheTextOnlyWhenCompleteAsync(string stopType, string expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(new ModelStep(ModelStepKind.Reply, " The new bridge.\n", StopType: stopType));
        using WriterService service = this.CreateTranslator(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult(expected, FirstTranslationSha256, TranslatorModelFile, WriteSource.Model, Recorded: true), reply.Result);
    }

    /// <summary>In the role <c>writer</c> a translation comes back trimmed, and empty when it did not end by itself or holds reasoning.</summary>
    /// <param name="text">The answer of the model.</param>
    /// <param name="finishReason">The finish reason of the answer.</param>
    /// <param name="reasoning">The reasoning content, or null.</param>
    /// <param name="expected">The text of the result.</param>
    [Theory]
    [InlineData(" The new bridge.\n", "stop", null, "The new bridge.")]
    [InlineData("The new bridge.", "length", null, "")]
    [InlineData("The new bridge.", "content_filter", null, "")]
    [InlineData("The new bridge.", "stop", "I should translate it.", "")]
    [InlineData("<think>The new bridge.", "stop", null, "")]
    public async Task WriteAsync_WriterTranslation_GivesTheTextOnlyWhenCompleteAsync(string text, string finishReason, string? reasoning, string expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(new ModelStep(ModelStepKind.Reply, text, reasoning, FinishReason: finishReason));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult(expected, SecondTranslationSha256, ModelFile, WriteSource.Model, Recorded: true), reply.Result);
    }

    /// <summary>The rule for a cut or untrimmed answer is that of a translation: a written text comes back as the model gave it.</summary>
    [Fact]
    public async Task WriteAsync_CutWrittenText_ComesBackAsGivenAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(new ModelStep(ModelStepKind.Reply, "The hall opens ", FinishReason: "length"));
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The hall opens ", reply.Result?.Text);
    }

    /// <summary>A translation leaves one line in the corpus, whose key is made of the prompt hash, the title and the model file, and that line answers a later call.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    /// <param name="replayKey">The key of the line.</param>
    /// <param name="promptSha256">The hash of the prompt.</param>
    /// <param name="modelFile">The model file.</param>
    [Theory]
    [InlineData(false, "04610d3865e09b6f39bc19933c5389917c497c87dbbf43fcd555c69506556279", SecondTranslationSha256, ModelFile)]
    [InlineData(true, "2d83d9a5a115b1cefa5316ef7a5af8c8ddb13eb2fd458b6f8a366f0c843e098b", FirstTranslationSha256, TranslatorModelFile)]
    public async Task WriteAsync_TranslationAndItsReplay_ShareOneCorpusLineAsync(bool translator, string replayKey, string promptSha256, string modelFile)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The new bridge."), ModelStep.Reply("A second reply."));
        using WriterService service = translator ? this.CreateTranslator(server.BaseUrl) : this.Create(server.BaseUrl);

        // Act
        await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);
        WriteEnvelope replayed = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle, allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Success(TranslateOp, Key, new WriteResult("The new bridge.", promptSha256, modelFile, WriteSource.Corpus, Recorded: true)), replayed);
        Assert.Single(server.Requests);
        JsonElement line = JsonElement.Parse(Assert.Single(await this.ReadCorpusAsync()));
        Assert.Equal(
            (replayKey, promptSha256, JapaneseTitle, modelFile),
            (line.GetProperty("key").GetString(), line.GetProperty("prompt_sha256").GetString(), line.GetProperty("input").GetString(), line.GetProperty("model_file").GetString()));
    }

    /// <summary>A cut translation stays empty when the corpus answers.</summary>
    /// <param name="translator">Whether the host has the role <c>translator</c>.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_CutTranslationFromTheCorpus_IsStillEmptyAsync(bool translator)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(new ModelStep(ModelStepKind.Reply, "The new", FinishReason: "length", StopType: "limit"));
        using WriterService service = translator ? this.CreateTranslator(server.BaseUrl) : this.Create(server.BaseUrl);
        await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope replayed = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle, allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((string.Empty, WriteSource.Corpus), (replayed.Result?.Text, replayed.Result?.Source));
        Assert.Single(server.Requests);
    }

    /// <summary>A connection of the first translation model that breaks before the reply or inside it gives <c>model_unreachable</c> under the operation of the request, and nothing is recorded.</summary>
    /// <param name="insideTheReply">Whether the reply has begun.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_TranslatorConnectionBroken_GivesModelUnreachableAsync(bool insideTheReply)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(insideTheReply ? ModelStep.Cut : ModelStep.Abort);
        using WriterService service = this.CreateTranslator(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(TranslateOp, Key, WriteErrorCode.ModelUnreachable), reply);
        Assert.Single(server.Requests);
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>An HTTP error status of the first translation model gives <c>model_error</c> after one request, and a log line names the status.</summary>
    /// <param name="status">The status.</param>
    [Theory]
    [InlineData(401)]
    [InlineData(503)]
    public async Task WriteAsync_TranslatorErrorStatus_GivesModelErrorAsync(int status)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Status(status));
        using WriterService service = this.CreateTranslator(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(TranslateOp, Key, WriteErrorCode.ModelError), reply);
        Assert.Single(server.Requests);
        Assert.Contains(this._logs.Messages, m => m.Contains(Key, StringComparison.Ordinal) && m.Contains($"model_error (HTTP {status})", StringComparison.Ordinal));
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>A reply of the first translation model that is no completion, or does not say how it ended, gives <c>model_error</c> and is not recorded.</summary>
    /// <param name="body">The body of the 200 reply.</param>
    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"content\":5,\"stop_type\":\"eos\"}")]
    [InlineData("{\"stop_type\":\"eos\"}")]
    [InlineData("{\"content\":\"The new bridge.\"}")]
    [InlineData("{\"content\":\"The new bridge.\",\"stop_type\":null}")]
    [InlineData("{\"content\":\"The new bridge.\",\"stop_type\":\"none\"}")]
    public async Task WriteAsync_TranslatorReplyUnreadable_GivesModelErrorAsync(string body)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Raw(200, body));
        using WriterService service = this.CreateTranslator(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(TranslateOp, Key, Payload(JapaneseTitle), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(TranslateOp, Key, WriteErrorCode.ModelError), reply);
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>Each call gets a new session: the second request holds no history of the first.</summary>
    [Fact]
    public async Task WriteAsync_TwoTitles_SendsNoHistoryAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.Create(server.BaseUrl);

        // Act
        await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);
        await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Market opens a new hall"), TestContext.Current.CancellationToken);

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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.ModelUnreachable), reply);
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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(insideTheReply ? [200] : [], recorder.Statuses);
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.ModelUnreachable), reply);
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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.ModelError), reply);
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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.ModelError), reply);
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
        await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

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
            await earlier.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);
        }

        using WriterService service = this.Create(server.BaseUrl);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens", allowRecorded: true), TestContext.Current.CancellationToken);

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
        await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Ferry adds a late run", allowRecorded: true), TestContext.Current.CancellationToken);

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
        WriteEnvelope first = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Act
        WriteEnvelope second = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens", allowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.Reasoning), first);
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, Key, WriteErrorCode.Reasoning), second);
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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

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
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, Key, new WritePayload("Hall opens", AllowRecorded: true), TestContext.Current.CancellationToken);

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
        await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload("Hall opens"), TestContext.Current.CancellationToken);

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
            replies.Add(await service.WriteAsync(WriteEnvelope.WriteOp, Key, Payload(Title), TestContext.Current.CancellationToken));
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

    private WriterService CreateTranslator(Uri modelBaseUrl, string tokenCap = "200") => WriterTestHost.CreateService(
        this._http,
        this._stateRoot,
        modelBaseUrl,
        this._time,
        this._loggerFactory,
        values =>
        {
            WriterTestHost.UseTranslatorRole(values);
            values["LabRadio:Model:MaxOutputTokens"] = tokenCap;
        });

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
