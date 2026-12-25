// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Writer;

/// <summary>
/// Tests for the replay client and the <c>replay</c> mode: writer calls are answered
/// only from <c>replay/writer.jsonl</c>, the last record per key wins, a miss is a writer error, and no request leaves the host.
/// </summary>
public sealed class ReplayChatClientTests : IDisposable
{
    private const string NewsExecutorId = "news";
    private const string PromptSha256 = "08b7668f54a32914dddfed3ea5d1e21687daed92ef0b8c0d410a7a97520d240c";
    private const string ModelFile = "test-model.gguf";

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
    /// Through the writer agent in <c>replay</c> mode, in a resumed run as in any other: the recorded reply, and 0 requests reach the
    /// model server.
    /// </summary>
    /// <param name="resumed">Whether the run is a resumed one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_ReplayModeRecordedKey_SendsNoRequestAsync(bool resumed)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        ReplayCorpus corpus = this.Corpus();
        await corpus.AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);
        using HttpClient http = new();
        WriterAgent writer = this.ReplayWriter(server, corpus, http);

        // Act
        WriterReply reply = await writer.WriteAsync(new WriterInput("item-1", "Hall opens", "Title: Hall opens"), resumed, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.Ok, "The hall opens.", null, "stop"), reply);
        Assert.Empty(server.Requests);
        Assert.Empty(server.HealthRequests);
        Assert.Single(await File.ReadAllLinesAsync(Path.Combine(this._stateRoot, "replay", "writer.jsonl"), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// In a resumed run in <c>replay</c> mode a key with no record is a miss as in any other run: it does not go to the model server.
    /// </summary>
    [Fact]
    public async Task WriteAsync_ReplayModeResumedKeyWithNoRecord_ThrowsReplayMissWithNoRequestAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient http = new();
        WriterAgent writer = this.ReplayWriter(server, this.Corpus(), http);

        // Act
        ReplayMissException miss = await Assert.ThrowsAsync<ReplayMissException>(
            () => writer.WriteAsync(new WriterInput("item-1", "Hall opens", "Title: Hall opens"), resumed: true, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HallKey, miss.Key);
        Assert.Empty(server.Requests);
    }

    /// <summary>In <c>replay</c> mode the news executor waits for no model server health check.</summary>
    [Fact]
    public async Task HandleAsync_ReplayMode_WaitsForNoHealthCheckAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[WriterSettings.ModeKey] = WriterSettings.ReplayMode);
        await rig.Services.GetRequiredService<ReplayCorpus>().AppendAsync(Record(HallKey, "Title: Hall opens", "The hall opens."), TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["The hall opens."], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText));
        Assert.Empty(rig.Model.HealthRequests);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>Through the news executor: a miss is a writer error that drops the item; it never falls back to a live call (1 of 1).</summary>
    [Fact]
    public async Task HandleAsync_ReplayModeKeyWithNoRecord_DropsTheItemWithNoLiveCallAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[WriterSettings.ModeKey] = WriterSettings.ReplayMode);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.AllItemsDropped, result.Reason);
        Assert.Empty(result.Entries);
        Assert.Contains("Item https://feed.example/a dropped: writer error ReplayMiss.", rig.Host.Logs.Messages);
        Assert.Empty(rig.Model.Requests);
        Assert.Empty(rig.Model.HealthRequests);
        Assert.False(File.Exists(new StateRootPaths(rig.Host.StateRoot).WriterReplay));
    }

    private static ReplayRecord Record(string key, string input, string response, string? reasoning = null, string? finishReason = "stop") =>
        new(key, PromptSha256, input, response, reasoning, finishReason, ModelFile, s_at);

    /// <summary>A writer agent in <c>replay</c> mode, with the address of a model server that it may not call.</summary>
    private WriterAgent ReplayWriter(FakeModelServer server, ReplayCorpus corpus, HttpClient http)
    {
        IOptions<WriterSettings> settings = TestSettings.Writer(TestSettings.Configuration(this._stateRoot, server.BaseUrl, values => values[WriterSettings.ModeKey] = WriterSettings.ReplayMode));
        return new WriterAgent(http, WriterPrompt.LoadEmbedded(), corpus, settings, new FakeTimeProvider(), NullLoggerFactory.Instance);
    }

    private ReplayCorpus Corpus() => new(new StateRootPaths(this._stateRoot), NullLogger<ReplayCorpus>.Instance);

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
