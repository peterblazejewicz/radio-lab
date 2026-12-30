// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the speech client.</summary>
public sealed class SpeechClientTests : IAsyncLifetime
{
    private const string Text = "This is a test sentence.";
    private const string WrongToken = "a-wrong-token-of-sufficient-length-0123456789";
    private FakeSpeechServer _server = null!;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._server.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>A reply with a result gives its id and carries op and version as run options.</summary>
    [Fact]
    public async Task SpeakAsync_Success_GivesIdAndSendsOpAndVersionAsMetadataAsync()
    {
        // Arrange
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        Assert.True(SpeechEnvelopeCodec.IsValidId(result.Id));
        SpeechCall call = Assert.Single(this._server.Calls);
        Assert.Equal(Text, call.Text);
        Assert.Equal("speak", call.MetadataOp);
        Assert.Equal("1", call.MetadataVersion);
    }

    /// <summary>The director's own client does not follow a redirect: no request reaches the other address, and the call fails with no retry.</summary>
    [Fact]
    public async Task SpeakAsync_Redirect_SendsNothingToOtherAddressAsync()
    {
        // Arrange
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        this._server.RedirectTo = new Uri(other.BaseUrl, "v1/chat/completions");
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer());

        // Act
        SpeechCallResult result = await host.Services.GetRequiredService<SpeechClient>().SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("a2a_InternalError", result.Detail);
        Assert.Equal(1, this._server.Redirects);
        Assert.Empty(other.Requests);
    }

    /// <summary>A reply whose seconds are 0 or less is an invalid reply, after one call and no retry.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SpeakAsync_SecondsNotAboveZero_GivesInvalidReplyErrorAfterOneCallAsync(double seconds)
    {
        // Arrange
        this._server.Script(SpeechStep.SuccessWithRawSeconds(seconds));
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("invalid_reply", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A reply whose seconds are above the segment limit of 60 s is an error with detail <c>invalid_seconds</c>, after one call and no retry.</summary>
    [Fact]
    public async Task SpeakAsync_SecondsAboveSegmentLimit_GivesInvalidSecondsErrorAfterOneCallAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.SuccessWithRawSeconds(60.001));
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("invalid_seconds", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A reply whose seconds are above 0 and at most the segment limit of 60 s is a result.</summary>
    [Theory]
    [InlineData(0.001)]
    [InlineData(60)]
    public async Task SpeakAsync_SecondsWithinSegmentLimit_GivesOkAsync(double seconds)
    {
        // Arrange
        this._server.Script(SpeechStep.SuccessWithRawSeconds(seconds));
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        Assert.Equal(seconds, result.Seconds);
        Assert.Single(this._server.Calls);
    }

    /// <summary>The idempotency key is valid, built from the op, and differs between calls.</summary>
    [Fact]
    public async Task SpeakAsync_IdempotencyKey_IsValidAndDiffersBetweenCallsAsync()
    {
        // Arrange
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        await client.SpeakAsync(Text, TestContext.Current.CancellationToken);
        await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.All(calls, c => Assert.True(SpeechEnvelopeCodec.IsValidIdempotencyKey(c.IdempotencyKey)));
        Assert.All(calls, c => Assert.StartsWith("speak:", c.IdempotencyKey, StringComparison.Ordinal));
        Assert.NotEqual(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>A transport error is retried once with the same key.</summary>
    [Fact]
    public async Task SpeakAsync_TransportError_RetriesOnceWithSameKeyAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Abort, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.Equal(2, calls.Count);
        Assert.Equal(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>Two transport errors give unavailable after exactly two calls.</summary>
    [Fact]
    public async Task SpeakAsync_TwoTransportErrors_GiveUnavailableAfterExactlyTwoCallsAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Abort, SpeechStep.Abort, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
        Assert.Equal(2, this._server.Calls.Count);
    }

    /// <summary>An attempt with no answer ends at the call timeout of 1 s on the time provider and is retried once with the same key.</summary>
    [Fact]
    public async Task SpeakAsync_Timeout_RetriesOnceWithSameKeyAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang, SpeechStep.Success);
        FakeTimeProvider time = new();
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, time);

        // Act
        Task<SpeechCallResult> pending = client.SpeakAsync(Text, TestContext.Current.CancellationToken);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(1));
        SpeechCallResult result = await pending.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.Equal(2, calls.Count);
        Assert.Equal(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>Connection refused gives unavailable.</summary>
    [Fact]
    public async Task SpeakAsync_ConnectionRefused_GivesUnavailableAsync()
    {
        // Arrange
        Uri closed = FakeSpeechServer.ClosedPortUrl();
        using HttpClient http = CreateHttp(closed);
        SpeechClient client = CreateClient(http, closed, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
    }

    /// <summary>A server exception (A2AException) is not retried.</summary>
    [Fact]
    public async Task SpeakAsync_ServerException_IsNotRetriedAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Crash, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("a2a_InternalError", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>An HTTP 200 reply whose body is not JSON is an error with detail <c>invalid_reply</c>, after one call and no retry.</summary>
    [Fact]
    public async Task SpeakAsync_ReplyNotJson_GivesErrorAfterOneCallAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.NotJson, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("invalid_reply", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A typed error is not retried and its code is reported.</summary>
    [Fact]
    public async Task SpeakAsync_TypedError_IsNotRetriedAndReportsCodeAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.TypedError(SpeechErrorCode.NoPhonemes), SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("no_phonemes", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A wrong token is refused before the agent runs and is not retried.</summary>
    [Fact]
    public async Task SpeakAsync_WrongToken_IsRefusedBeforeAgentRunsAndNotRetriedAsync()
    {
        // Arrange
        using HttpClient http = CreateHttp(this._server.BaseUrl, credential: WrongToken);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Empty(this._server.Calls);
    }

    /// <summary>
    /// The budget runs on the time provider: with a call timeout of 20 s and a budget of 30 s, the retry that gets no answer ends at
    /// the budget, 10 s before its own call timeout, and the call gives unavailable after two calls.
    /// </summary>
    [Fact]
    public async Task SpeakAsync_Budget_ComesFromTimeProviderAndEndsTheRetryAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang, SpeechStep.Hang, SpeechStep.Success);
        FakeTimeProvider time = new();
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, time, callTimeout: TimeSpan.FromSeconds(20), callBudget: TimeSpan.FromSeconds(30));

        // Act
        Task<SpeechCallResult> pending = client.SpeakAsync(Text, TestContext.Current.CancellationToken);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(20));
        await this._server.WaitForCallsAsync(2, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(10));
        SpeechCallResult result = await pending.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
        Assert.Equal(2, this._server.Calls.Count);
    }

    /// <summary>
    /// Two clients of the host never have two calls open: the second text goes out only when the first one has ended, its retry included.
    /// The budget of the second text starts then: after a wait as long as the whole budget (30 s) it still has a call of 20 s and a retry.
    /// </summary>
    [Fact]
    public async Task SpeakAsync_TwoClientsAtOnce_SecondWaitsForItsTurnAndHasItsWholeBudgetAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang, SpeechStep.Hang, SpeechStep.Hang, SpeechStep.Success);
        FakeTimeProvider time = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer(), time, values =>
        {
            values[DirectorSettings.CallTimeoutKey] = "00:00:20";
            values[DirectorSettings.CallBudgetKey] = "00:00:30";
        });

        // Act
        Task<SpeechCallResult> first = host.Services.GetRequiredService<SpeechClient>().SpeakAsync("The first text.", TestContext.Current.CancellationToken);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        Task<SpeechCallResult> second = host.Services.GetRequiredService<SpeechClient>().SpeakAsync("The second text.", TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(20));
        await this._server.WaitForCallsAsync(2, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(10));
        SpeechCallResult cut = await first.ConfigureAwait(true);
        await Task.WhenAny(this._server.WaitForCallsAsync(3, TestContext.Current.CancellationToken), second);
        time.Advance(TimeSpan.FromSeconds(20));
        SpeechCallResult spoken = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(SpeechCallStatus.Unavailable, cut.Status);
        Assert.Equal(SpeechCallStatus.Ok, spoken.Status);
        Assert.Equal(["The first text.", "The first text.", "The second text.", "The second text."], this._server.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// A caller that gives up its wait frees no turn that another call has, and a call that ends with an exception gives its turn back: the
    /// text after them goes out.
    /// </summary>
    [Fact]
    public async Task SpeakAsync_CancelledWaitAndCancelledCall_GiveNextTextItsTurnAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang, SpeechStep.Success);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer());
        using CancellationTokenSource firstCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using CancellationTokenSource secondCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SpeechCallResult> first = host.Services.GetRequiredService<SpeechClient>().SpeakAsync("The first text.", firstCaller.Token);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        Task<SpeechCallResult> second = host.Services.GetRequiredService<SpeechClient>().SpeakAsync("The second text.", secondCaller.Token);
        Task<SpeechCallResult> third = host.Services.GetRequiredService<SpeechClient>().SpeakAsync("The third text.", TestContext.Current.CancellationToken);
        await secondCaller.CancelAsync();
        Exception? cancelledWait = await Record.ExceptionAsync(() => second);
        await firstCaller.CancelAsync();
        Exception? cancelledCall = await Record.ExceptionAsync(() => first);
        SpeechCallResult spoken = await third.ConfigureAwait(true);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledWait);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledCall);
        Assert.Equal(SpeechCallStatus.Ok, spoken.Status);
        Assert.Equal(["The first text.", "The third text."], this._server.Calls.Select(c => c.Text));
    }

    /// <summary>A cancelled caller token is not a retry case and reaches the caller.</summary>
    [Fact]
    public async Task SpeakAsync_CancelledCallerToken_ReachesCallerWithoutRetryAsync()
    {
        // Arrange
        this._server.Script(SpeechStep.Hang, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SpeechCallResult> pending = client.SpeakAsync(Text, caller.Token);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A transport fault that arrives after the caller's token is cancelled reaches the caller after one request.</summary>
    [Fact]
    public async Task SpeakAsync_TransportFaultAfterCallerCancelled_ReachesCallerWithoutRetryAsync()
    {
        // Arrange
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using CancelThenThrowClient http = new(caller, new HttpRequestException("connection reset")) { BaseAddress = this._server.BaseUrl };
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        // Act
        Task<SpeechCallResult> pending = client.SpeakAsync(Text, caller.Token);

        // Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => pending);
        Assert.Equal(1, http.Requests);
    }

    /// <summary>
    /// The speech, download, feed, enclosure and writer clients of the host set no transport timeout of their own: each configured
    /// timeout, and the podcast budget of an enclosure download, runs on the time provider.
    /// </summary>
    [Fact]
    public async Task HttpClient_HostClients_HaveNoTransportTimeoutAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);
        IHttpClientFactory factory = host.Services.GetRequiredService<IHttpClientFactory>();

        // Act
        TimeSpan[] timeouts =
        [
            .. new[] { SpeechClient.HttpClientName, AudioDownloader.HttpClientName, FetchEtiquette.HttpClientName, FetchEtiquette.EnclosureHttpClientName, WriterClient.HttpClientName }
                .Select(name => factory.CreateClient(name).Timeout),
        ];

        // Assert
        Assert.All(timeouts, timeout => Assert.Equal(Timeout.InfiniteTimeSpan, timeout));
    }

    /// <summary>
    /// Cancels a token source and then fails each request with a given exception. It replaces the client's send, because the send of
    /// <see cref="HttpClient"/> reports a handler's <see cref="HttpRequestException"/> as a cancellation once the token is cancelled.
    /// </summary>
    private sealed class CancelThenThrowClient(CancellationTokenSource source, Exception fault) : HttpClient
    {
        private int _requests;

        public int Requests => Volatile.Read(ref this._requests);

        public override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._requests);
            await source.CancelAsync().ConfigureAwait(false);
            throw fault;
        }
    }

    private static HttpClient CreateHttp(Uri baseUrl, string credential = HostTestConfig.ControlToken)
    {
        HttpClient http = new() { BaseAddress = baseUrl };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return http;
    }

    private static SpeechClient CreateClient(HttpClient http, Uri baseUrl, TimeProvider time, TimeSpan? callTimeout = null, TimeSpan? callBudget = null)
    {
        // The client reads the base URL, the call timeout, the budget and the segment limit.
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DirectorSettings.SpeechBaseUrlKey] = baseUrl.ToString(),
            [DirectorSettings.CallTimeoutKey] = (callTimeout ?? TimeSpan.FromSeconds(1)).ToString("c", CultureInfo.InvariantCulture),
            [DirectorSettings.CallBudgetKey] = (callBudget ?? TimeSpan.FromSeconds(120)).ToString("c", CultureInfo.InvariantCulture),
            [DirectorSettings.DownloadTimeoutKey] = "00:00:01",
            [DirectorSettings.SegmentLimitKey] = "00:01:00",
            [DirectorSettings.LeadInKey] = "00:00:00.7",
            [DirectorSettings.MarginKey] = "00:00:05",
            [DirectorSettings.SinkControlTimeoutKey] = "00:00:05",
            [DirectorSettings.SinkKey] = "test.speaker-sink",
        }).Build();
        DirectorSettings settings = new();
        Assert.Empty(settings.Populate(configuration));
        return new SpeechClient(http, Options.Create(settings), time, new CallLocks(), NullLogger<SpeechClient>.Instance);
    }
}
