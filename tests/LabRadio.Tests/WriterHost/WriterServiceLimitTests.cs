// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Agent;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the lock, the limit and the cancellation of the service, alone and in its host: one call at a time, and no call outlives its limit or its caller.</summary>
public sealed class WriterServiceLimitTests : IDisposable
{
    private const string FirstKey = "write:first:1";
    private const string SecondKey = "write:second:2";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-limit-").FullName;
    private readonly TrackingTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly HoldFirstRequestHandler _held = new();
    private readonly HttpClient _http;

    /// <summary>Initializes a new instance of the <see cref="WriterServiceLimitTests"/> class.</summary>
    public WriterServiceLimitTests()
    {
        this._loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(this._logs));
        this._held.InnerHandler = new SocketsHttpHandler();
        this._http = new HttpClient(this._held);
    }

    private string CorpusPath => Path.Combine(this._stateRoot, "replay", "writer.jsonl");

    /// <inheritdoc/>
    public void Dispose()
    {
        this._http.Dispose();
        this._loggerFactory.Dispose();
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>Two calls at once make one model call at a time, and both are answered.</summary>
    [Fact]
    public async Task WriteAsync_TwoCallsAtOnce_MakesOneModelCallAtATimeAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The ferry adds a late run."));
        using WriterService service = this.Create(server);

        // Act
        Task<WriteEnvelope> first = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), TestContext.Current.CancellationToken);
        await this._held.WaitUntilHeldAsync();
        Task<WriteEnvelope> second = service.WriteAsync(WriteEnvelope.WriteOp, SecondKey, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);
        this._held.Release();
        WriteEnvelope[] replies = await Task.WhenAll(first, second);

        // Assert
        Assert.Equal(["The hall opens.", "The ferry adds a late run."], replies.Select(r => r.Result?.Text));
        Assert.Equal([FirstKey, SecondKey], replies.Select(r => r.IdempotencyKey));
        Assert.Equal(1, this._held.MostAtOnce);
    }

    /// <summary>
    /// Two requests at once over HTTP share one lock: while the model call of the first is open, the second waits up to its limit and
    /// sends nothing. The limit of the first has passed too, so both end with <c>model_timeout</c>, and the next request gets its turn.
    /// </summary>
    [Fact]
    public async Task MessageSend_TwoRequestsAtOnce_MakesOneModelCallAtATimeAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."));
        using HoldFirstRequestHandler held = new();
        using WriterTestHost host = await WriterTestHost.StartAsync(
            WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl),
            this._time,
            builder => builder.Services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler(() => held)));
        using HttpClient client = host.CreateClient();

        // Act
        Task<WriteEnvelope> first = SendAsync(FirstKey);
        await held.WaitUntilHeldAsync();
        await this._time.WaitForTimerAsync(WriterTestHost.CallTimeout, TestContext.Current.CancellationToken);
        Task<WriteEnvelope> second = SendAsync(SecondKey);

        // The timer of the limit exists just before the service waits for its turn; the wait itself gives no signal.
        await this._time.WaitForTimerAsync(WriterTestHost.CallTimeout, TestContext.Current.CancellationToken);
        this._time.Advance(WriterTestHost.CallTimeout);
        WriteEnvelope waited = await second.ConfigureAwait(true);
        held.Release();
        WriteEnvelope ended = await first.ConfigureAwait(true);
        WriteEnvelope next = await SendAsync("write:third:3");

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, SecondKey, WriteErrorCode.ModelTimeout), waited);
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, FirstKey, WriteErrorCode.ModelTimeout), ended);
        Assert.Single(host.Logs.Messages, $"Write call {SecondKey} failed: model_timeout (LabRadio:Model:CallTimeout ended in the wait for an earlier call).");
        Assert.Equal("The hall opens.", next.Result?.Text);
        Assert.Equal(1, held.MostAtOnce);
        Assert.Single(server.Requests);

        Task<WriteEnvelope> SendAsync(string key) =>
            WriterTestHost.WriteAsync(client, WriteEnvelope.Request(WriteEnvelope.WriteOp, key, "Hall opens", allowRecorded: false), TestContext.Current.CancellationToken);
    }

    /// <summary>A model call with no answer ends at the limit with <c>model_timeout</c>; one line says that it ended in the model call, and nothing is recorded.</summary>
    [Fact]
    public async Task WriteAsync_LimitEndsInTheModelCall_GivesModelTimeoutAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang, ModelStep.Reply("The hall opens."));
        using WriterService service = this.Create(server);
        this._held.Release();

        // Act
        Task<WriteEnvelope> write = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), TestContext.Current.CancellationToken);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        this._time.Advance(WriterTestHost.CallTimeout);
        WriteEnvelope reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, FirstKey, WriteErrorCode.ModelTimeout), reply);
        Assert.Single(server.Requests);
        Assert.False(File.Exists(this.CorpusPath));
        Assert.Equal(
            $"Write call {FirstKey} failed: model_timeout (LabRadio:Model:CallTimeout ended in the model call).",
            Assert.Single(this._logs.Messages, m => m.Contains(FirstKey, StringComparison.Ordinal)));
    }

    /// <summary>A call that still waits for an earlier one at its limit ends with <c>model_timeout</c>; one line says so, and it sends and records nothing.</summary>
    [Fact]
    public async Task WriteAsync_LimitEndsInTheWait_GivesModelTimeoutAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.Create(server);
        Task<WriteEnvelope> first = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), TestContext.Current.CancellationToken);
        await this._held.WaitUntilHeldAsync();

        // Act
        Task<WriteEnvelope> second = service.WriteAsync(WriteEnvelope.WriteOp, SecondKey, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);
        this._time.Advance(WriterTestHost.CallTimeout);
        WriteEnvelope reply = await second.ConfigureAwait(true);
        this._held.Release();
        await first.ConfigureAwait(true);

        // Assert
        Assert.Equal(WriteEnvelope.Failure(WriteEnvelope.WriteOp, SecondKey, WriteErrorCode.ModelTimeout), reply);
        Assert.Empty(server.Requests);
        Assert.False(File.Exists(this.CorpusPath));
        Assert.Equal(
            $"Write call {SecondKey} failed: model_timeout (LabRadio:Model:CallTimeout ended in the wait for an earlier call).",
            Assert.Single(this._logs.Messages, m => m.Contains(SecondKey, StringComparison.Ordinal)));
    }

    /// <summary>The limit starts when the call arrives: 3 s of waiting leave 4 s for the model call.</summary>
    [Fact]
    public async Task WriteAsync_ModelCallAfterAWait_EndsAtTheLimitFromArrivalAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens."), ModelStep.Hang);
        using WriterService service = this.Create(server);
        Task<WriteEnvelope> first = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), TestContext.Current.CancellationToken);
        await this._held.WaitUntilHeldAsync();
        Task<WriteEnvelope> second = service.WriteAsync(WriteEnvelope.WriteOp, SecondKey, Payload("Ferry adds a late run"), TestContext.Current.CancellationToken);
        this._time.Advance(TimeSpan.FromSeconds(3));
        this._held.Release();
        await first.ConfigureAwait(true);
        await server.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);

        // Act
        this._time.Advance(TimeSpan.FromSeconds(4));
        WriteEnvelope reply = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(WriteErrorCode.ModelTimeout, reply.Error?.Code);
    }

    /// <summary>The caller's cancellation ends the model request, reaches the caller, is not logged and leaves the lock free for the next call.</summary>
    [Fact]
    public async Task WriteAsync_CallerGoneInTheModelCall_EndsTheRequestAndThrowsAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang, ModelStep.Reply("The hall opens."));
        using WriterService service = this.Create(server);
        this._held.Release();
        using CancellationTokenSource caller = new();
        Task<WriteEnvelope> write = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), caller.Token);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await caller.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        WriteEnvelope next = await service.WriteAsync(WriteEnvelope.WriteOp, SecondKey, Payload("Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, this._held.Cancelled);
        Assert.DoesNotContain(this._logs.Messages, m => m.Contains(FirstKey, StringComparison.Ordinal));
        Assert.Equal("The hall opens.", next.Result?.Text);
    }

    /// <summary>A caller that goes away while its call waits gets its cancellation, and its call sends nothing.</summary>
    [Fact]
    public async Task WriteAsync_CallerGoneInTheWait_SendsNothingAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        using WriterService service = this.Create(server);
        Task<WriteEnvelope> first = service.WriteAsync(WriteEnvelope.WriteOp, FirstKey, Payload("Hall opens"), TestContext.Current.CancellationToken);
        await this._held.WaitUntilHeldAsync();
        using CancellationTokenSource caller = new();
        Task<WriteEnvelope> second = service.WriteAsync(WriteEnvelope.WriteOp, SecondKey, Payload("Ferry adds a late run"), caller.Token);

        // Act
        await caller.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        this._held.Release();
        await first.ConfigureAwait(true);

        // Assert
        Assert.Single(server.Requests);
        Assert.DoesNotContain(this._logs.Messages, m => m.Contains(SecondKey, StringComparison.Ordinal));
    }

    private static WritePayload Payload(string title) => new(title, AllowRecorded: false);

    private WriterService Create(FakeModelServer server) => WriterTestHost.CreateService(this._http, this._stateRoot, server.BaseUrl, this._time, this._loggerFactory);

    /// <summary>Holds the first request until its release, whatever its token says, and counts the requests that are open at once and the cancelled ones.</summary>
    private sealed class HoldFirstRequestHandler : DelegatingHandler
    {
        private readonly TaskCompletionSource _isHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _open;

        public int MostAtOnce { get; private set; }

        public int Cancelled { get; private set; }

        public Task WaitUntilHeldAsync() => this._isHeld.Task.WaitAsync(TestContext.Current.CancellationToken);

        public void Release() => this._released.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.MostAtOnce = Math.Max(this.MostAtOnce, Interlocked.Increment(ref this._open));
            try
            {
                if (this._isHeld.TrySetResult())
                {
                    await this._released.Task.ConfigureAwait(false);
                }

                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                this.Cancelled++;
                throw;
            }
            finally
            {
                Interlocked.Decrement(ref this._open);
            }
        }
    }
}
