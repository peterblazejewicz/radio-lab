// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Replay;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.WriterHost;

/// <summary>
/// Tests for the recording client (<c>ReplayRecord</c>, <c>replay/writer.jsonl</c>): in <c>live</c> mode each answered call appends one record.
/// </summary>
public sealed class RecordingChatClientTests : IDisposable
{
    private const string KeyField = "key";
    private const string ResponseField = "response";
    private const string ReasoningField = "reasoning";
    private const string FinishReasonField = "finish_reason";
    private const string PromptSha256Field = "prompt_sha256";
    private const string InputField = "input";
    private const string ModelFileField = "model_file";
    private const string AtField = "at";
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string ModelFile = "test-model.gguf";
    private const string OriginMark = "origin";
    private const string RecordedMark = "recorded";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-recording-").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));

    private string CorpusPath => Path.Combine(this._stateRoot, "replay", "writer.jsonl");

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An answered call appends one line with every field of the replay record and returns the inner response.</summary>
    [Fact]
    public async Task GetResponseAsync_AnsweredCall_AppendsOneRecordAsync()
    {
        // Arrange
        ChatResponse answer = new(new ChatMessage(ChatRole.Assistant, "The ferry adds a late run.")) { FinishReason = ChatFinishReason.Stop };
        using RecordingChatClient client = this.Create(new AnsweringChatClient(answer));

        // Act
        ChatResponse response = await client.GetResponseAsync(UserMessage("Title: Ferry adds a late run"), Options(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(answer, response);
        string line = Assert.Single(await File.ReadAllLinesAsync(this.CorpusPath, TestContext.Current.CancellationToken));
        using JsonDocument record = JsonDocument.Parse(line);
        JsonElement root = record.RootElement;
        Assert.Equal([KeyField, PromptSha256Field, InputField, ResponseField, ReasoningField, FinishReasonField, ModelFileField, AtField], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("3e3f38fb1a9df4194b80b1c0d2d1140d06e4804fd6af296d8741e8c252e9a2e7", root.GetProperty(KeyField).GetString());
        Assert.Equal(PromptSha256, root.GetProperty(PromptSha256Field).GetString());
        Assert.Equal("Title: Ferry adds a late run", root.GetProperty(InputField).GetString());
        Assert.Equal("The ferry adds a late run.", root.GetProperty(ResponseField).GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty(ReasoningField).ValueKind);
        Assert.Equal("stop", root.GetProperty(FinishReasonField).GetString());
        Assert.Equal(ModelFile, root.GetProperty(ModelFileField).GetString());
        Assert.Equal("2026-12-15T06:45:00+00:00", root.GetProperty(AtField).GetString());
    }

    /// <summary>A reply with reasoning content is answered too: its reasoning text is kept, apart from the reply text.</summary>
    [Fact]
    public async Task GetResponseAsync_ReplyWithReasoning_RecordsTheReasoningTextAsync()
    {
        // Arrange
        ChatResponse answer = new(new ChatMessage(ChatRole.Assistant, [new TextReasoningContent("I should restate it."), new TextContent("Docks open today.")]))
        {
            FinishReason = ChatFinishReason.Length,
        };
        using RecordingChatClient client = this.Create(new AnsweringChatClient(answer));

        // Act
        await client.GetResponseAsync(UserMessage("Title: Docks open"), Options(), TestContext.Current.CancellationToken);

        // Assert
        using JsonDocument record = JsonDocument.Parse(Assert.Single(await File.ReadAllLinesAsync(this.CorpusPath, TestContext.Current.CancellationToken)));
        JsonElement root = record.RootElement;
        Assert.Equal("eebfc915395ee30d3823f3ef32d2438cdd2b0f8b8e5c47ec0d4e58854bb16544", root.GetProperty(KeyField).GetString());
        Assert.Equal("Docks open today.", root.GetProperty(ResponseField).GetString());
        Assert.Equal("I should restate it.", root.GetProperty(ReasoningField).GetString());
        Assert.Equal("length", root.GetProperty(FinishReasonField).GetString());
    }

    /// <summary>Two answered calls append two records in call order; the corpus keeps every prompt and response.</summary>
    [Fact]
    public async Task GetResponseAsync_TwoCalls_AppendsTwoRecordsAsync()
    {
        // Arrange
        using RecordingChatClient client = this.Create(new AnsweringChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A reply."))));

        // Act
        await client.GetResponseAsync(UserMessage("Title: Hall opens"), Options(), TestContext.Current.CancellationToken);
        await client.GetResponseAsync(UserMessage("Title: Parks open"), Options(), TestContext.Current.CancellationToken);

        // Assert
        string[] keys = [.. (await File.ReadAllLinesAsync(this.CorpusPath, TestContext.Current.CancellationToken)).Select(l => JsonElement.Parse(l).GetProperty(KeyField).GetString()!)];
        Assert.Equal(
            ["7a97c5106116e30151bca9ca4786ac89c1339b210f46d62e188a9a7a42a172d2", "623f74707033a398b96acdefb67514ca6a67372f41f9ecb3262ffbf3608b372b"],
            keys);
    }

    /// <summary>A call that the inner client does not answer appends no record, and its failure reaches the caller.</summary>
    [Fact]
    public async Task GetResponseAsync_InnerCallFails_AppendsNoRecordAsync()
    {
        // Arrange
        using RecordingChatClient client = this.Create(new AnsweringChatClient(null));

        // Act
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync(UserMessage("Title: Hall opens"), Options(), TestContext.Current.CancellationToken));

        // Assert
        Assert.False(File.Exists(this.CorpusPath));
    }

    /// <summary>The writer makes non-streaming calls only; a streaming call is refused, never passed on unrecorded.</summary>
    [Fact]
    public void GetStreamingResponse_AnyCall_ThrowsNotSupported()
    {
        // Arrange
        using RecordingChatClient client = this.Create(new AnsweringChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A reply."))));

        // Act & Assert
        Assert.Throws<NotSupportedException>(() => client.GetStreamingResponseAsync(UserMessage("Title: Hall opens"), Options(), TestContext.Current.CancellationToken));
    }

    /// <summary>The response of a recorded call is marked: it came from the model and it is recorded.</summary>
    [Fact]
    public async Task GetResponseAsync_AnsweredCall_MarksTheResponseAsRecordedAsync()
    {
        // Arrange
        using RecordingChatClient client = this.Create(new AnsweringChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A reply."))));

        // Act
        ChatResponse response = await client.GetResponseAsync(UserMessage("Title: Hall opens"), Options(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteSource.Model, response.AdditionalProperties![OriginMark]);
        Assert.Equal(true, response.AdditionalProperties[RecordedMark]);
    }

    /// <summary>When the corpus cannot be written, the response still comes back, marked as not recorded, with one error line without the text.</summary>
    [Fact]
    public async Task GetResponseAsync_CorpusNotWritable_GivesTheResponseMarkedNotRecordedAsync()
    {
        // Arrange
        Directory.CreateDirectory(this.CorpusPath);
        ListLoggerProvider logs = new();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        ChatResponse answer = new(new ChatMessage(ChatRole.Assistant, "The hall opens."));
        using RecordingChatClient client = this.Create(new AnsweringChatClient(answer), loggerFactory.CreateLogger<RecordingChatClient>());

        // Act
        ChatResponse response = await client.GetResponseAsync(UserMessage("Title: Hall opens"), Options(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(answer, response);
        Assert.Equal(WriteSource.Model, response.AdditionalProperties![OriginMark]);
        Assert.Equal(false, response.AdditionalProperties[RecordedMark]);
        Assert.Equal("The reply is not recorded: the corpus cannot be written (UnauthorizedAccessException).", Assert.Single(logs.Messages));
    }

    /// <summary>A call that is cancelled while its record is written ends as cancelled: it is no failed write.</summary>
    [Fact]
    public async Task GetResponseAsync_CancelledBeforeTheRecord_ThrowsOperationCanceledAsync()
    {
        // Arrange
        using CancellationTokenSource caller = new();
        using RecordingChatClient client = this.Create(new AnsweringChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A reply.")), caller.Cancel));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetResponseAsync(UserMessage("Title: Hall opens"), Options(), caller.Token));
    }

    private static ChatMessage[] UserMessage(string text) => [new(ChatRole.User, text)];

    private static ChatOptions Options() => new() { Instructions = "You write short items for a radio news bulletin." };

    private RecordingChatClient Create(IChatClient inner, ILogger<RecordingChatClient>? logger = null) =>
        new(inner, new ReplayCorpus(this._stateRoot, NullLogger<ReplayCorpus>.Instance), PromptSha256, ModelFile, this._time, logger ?? NullLogger<RecordingChatClient>.Instance);

    /// <summary>An inner client that answers every call with one response, after an action if it has one, or fails with no response when it has none.</summary>
    private sealed class AnsweringChatClient(ChatResponse? answer, Action? beforeAnswer = null) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            beforeAnswer?.Invoke();
            return answer is null ? throw new HttpRequestException("No response.") : Task.FromResult(answer);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
