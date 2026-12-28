// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Agent;
using LabRadio.Writer.Host.Configuration;
using LabRadio.Writer.Host.Replay;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.WriterHost;

/// <summary>
/// Tests for the replay client and the <c>replay</c> mode: writer calls are answered
/// only from <c>replay/writer.jsonl</c>, the last record per key wins, a miss is an error of its own, and no request leaves the host.
/// </summary>
public sealed class ReplayChatClientTests : IDisposable
{
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string ModelFile = "test-model.gguf";
    private const string OriginMark = "origin";
    private const string RecordedMark = "recorded";

    /// <summary>The key of <c>Title: Ferry adds a late run</c>.</summary>
    private const string FerryKey = "3e3f38fb1a9df4194b80b1c0d2d1140d06e4804fd6af296d8741e8c252e9a2e7";

    /// <summary>The key of <c>Title: Hall opens</c>.</summary>
    private const string HallKey = "7a97c5106116e30151bca9ca4786ac89c1339b210f46d62e188a9a7a42a172d2";

    private static readonly DateTimeOffset s_at = new(2026, 12, 14, 6, 50, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-replay-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A recorded key gives the recorded reply text and finish reason, with no reasoning content.</summary>
    [Fact]
    public async Task GetResponseAsync_RecordedKey_GivesTheRecordedResponseAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(FerryKey, "Title: Ferry adds a late run", "The ferry adds a late run.", finishReason: "length"), TestContext.Current.CancellationToken);
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile);

        // Act
        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Title: Ferry adds a late run")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The ferry adds a late run.", response.Text);
        Assert.Equal("length", response.FinishReason?.Value);
        ChatMessage message = Assert.Single(response.Messages);
        Assert.Equal(ChatRole.Assistant, message.Role);
        Assert.Empty(message.Contents.OfType<TextReasoningContent>());
        Assert.Equal(WriteSource.Corpus, response.AdditionalProperties![OriginMark]);
        Assert.Equal(true, response.AdditionalProperties[RecordedMark]);
    }

    /// <summary>A recorded reasoning text comes back as reasoning content, so the reasoning check drops the item in replay as it did live.</summary>
    [Fact]
    public async Task GetResponseAsync_RecordWithReasoning_GivesTheReasoningContentAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(FerryKey, "Title: Ferry adds a late run", "The ferry adds a late run.", reasoning: "I should restate it."), TestContext.Current.CancellationToken);
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile);

        // Act
        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Title: Ferry adds a late run")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("I should restate it.", Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<TextReasoningContent>()).Text);
        Assert.Equal("The ferry adds a late run.", response.Text);
    }

    /// <summary>On load the last record per key wins.</summary>
    [Fact]
    public async Task GetResponseAsync_TwoRecordsForOneKey_GivesTheLastAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(FerryKey, "Title: Ferry adds a late run", "The first reply."), TestContext.Current.CancellationToken);
        await corpus.AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        await corpus.AppendAsync(Record(FerryKey, "Title: Ferry adds a late run", "The last reply."), TestContext.Current.CancellationToken);
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile);

        // Act
        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Title: Ferry adds a late run")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The last reply.", response.Text);
    }

    /// <summary>A key with no record throws <see cref="ReplayMissException"/> that names the key.</summary>
    [Fact]
    public async Task GetResponseAsync_KeyWithNoRecord_ThrowsReplayMissAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile);

        // Act
        ReplayMissException miss = await Assert.ThrowsAsync<ReplayMissException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Title: Ferry adds a late run")], cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(FerryKey, miss.Key);
    }

    /// <summary>With an inner client, a recorded key is still answered from the corpus: the inner client gets no call.</summary>
    [Fact]
    public async Task GetResponseAsync_RecordedKeyWithInnerClient_MakesNoInnerCallAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(FerryKey, "Title: Ferry adds a late run", "The ferry adds a late run."), TestContext.Current.CancellationToken);
        using CountingChatClient inner = new();
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile, inner);

        // Act
        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Title: Ferry adds a late run")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The ferry adds a late run.", response.Text);
        Assert.Empty(inner.Calls);
    }

    /// <summary>With an inner client, a key with no record goes to it once, with the same messages and options, and its response comes back.</summary>
    [Fact]
    public async Task GetResponseAsync_KeyWithNoRecordWithInnerClient_GivesTheInnerResponseAsync()
    {
        // Arrange
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        using CountingChatClient inner = new();
        using ReplayChatClient client = new(corpus, PromptSha256, ModelFile, inner);
        ChatMessage[] messages = [new(ChatRole.User, "Title: Ferry adds a late run")];
        ChatOptions options = new() { MaxOutputTokens = 128 };

        // Act
        ChatResponse response = await client.GetResponseAsync(messages, options, TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(inner.Answer, response);
        (IEnumerable<ChatMessage> sentMessages, ChatOptions? sentOptions) = Assert.Single(inner.Calls);
        Assert.Same(messages, sentMessages);
        Assert.Same(options, sentOptions);
    }

    /// <summary>With an inner client, a service lookup reaches it, so the spans of the calls name the same provider and model as without the corpus.</summary>
    [Fact]
    public void GetService_InnerClient_GivesTheMetadataOfTheInnerClient()
    {
        // Arrange
        using CountingChatClient inner = new();
        using ReplayChatClient client = new(this.Corpus(), PromptSha256, ModelFile, inner);

        // Act
        ChatClientMetadata? metadata = client.GetService<ChatClientMetadata>();

        // Assert
        Assert.Same(inner.Metadata, metadata);
    }

    /// <summary>
    /// Through the service in <c>replay</c> mode, whether the request allows a recorded reply or not: the recorded reply, and 0 requests
    /// reach the model server.
    /// </summary>
    /// <param name="allowRecorded">Whether the request allows a recorded reply.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_ReplayModeRecordedKey_SendsNoRequestAsync(bool allowRecorded)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        await this.Corpus().AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        using HttpClient http = new();
        using WriterService service = this.ReplayService(server, http);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", allowRecorded), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriteResult("The hall opens.", PromptSha256, ModelFile, WriteSource.Corpus, Recorded: true), reply.Result);
        Assert.Empty(server.Requests);
        Assert.Empty(server.HealthRequests);
        Assert.Single(await File.ReadAllLinesAsync(Path.Combine(this._stateRoot, "replay", "writer.jsonl"), TestContext.Current.CancellationToken));
    }

    /// <summary>In <c>replay</c> mode a key with no record is a miss, whatever the request allows: it does not go to the model server.</summary>
    /// <param name="allowRecorded">Whether the request allows a recorded reply.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_ReplayModeKeyWithNoRecord_GivesReplayMissWithNoRequestAsync(bool allowRecorded)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient http = new();
        using WriterService service = this.ReplayService(server, http);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", allowRecorded), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteErrorCode.ReplayMiss, reply.Error?.Code);
        Assert.Empty(server.Requests);
        Assert.False(File.Exists(Path.Combine(this._stateRoot, "replay", "writer.jsonl")));
    }

    /// <summary>In <c>replay</c> mode a corpus that cannot be read is a miss, also when it holds the key.</summary>
    [Fact]
    public async Task WriteAsync_ReplayModeCorpusNotReadable_GivesReplayMissWithNoRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        await this.Corpus().AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        using FileStream locked = new(Path.Combine(this._stateRoot, "replay", "writer.jsonl"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using HttpClient http = new();
        using WriterService service = this.ReplayService(server, http);

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", AllowRecorded: true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteErrorCode.ReplayMiss, reply.Error?.Code);
        Assert.Empty(server.Requests);
    }

    private static ReplayRecord Record(string key, string input, string response, string? reasoning = null, string? finishReason = "stop") =>
        new(key, PromptSha256, input, response, reasoning, finishReason, ModelFile, s_at);

    /// <summary>A service in <c>replay</c> mode, with the address of a model server that it may not call.</summary>
    private WriterService ReplayService(FakeModelServer server, HttpClient http) =>
        WriterTestHost.CreateService(http, this._stateRoot, server.BaseUrl, new FakeTimeProvider(), change: values => values[ModelSettings.ModeKey] = ModelSettings.ReplayMode);

    private ReplayCorpus Corpus() => new(this._stateRoot, NullLogger<ReplayCorpus>.Instance);

    /// <summary>An inner client that keeps each call and answers every one with the same response.</summary>
    private sealed class CountingChatClient : IChatClient
    {
        public List<(IEnumerable<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public ChatResponse Answer { get; } = new(new ChatMessage(ChatRole.Assistant, "An inner reply."));

        public ChatClientMetadata Metadata { get; } = new("inner-provider");

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            this.Calls.Add((messages, options));
            return Task.FromResult(this.Answer);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceType == typeof(ChatClientMetadata) ? this.Metadata : null;

        public void Dispose()
        {
        }
    }
}
