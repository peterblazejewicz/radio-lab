// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Speech;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the speech client (FR-014, research.md R7).</summary>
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
    public async Task Success_gives_the_id_and_sends_op_and_version_as_metadataAsync()
    {
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        Assert.True(SpeechEnvelopeCodec.IsValidId(result.Id));
        SpeechCall call = Assert.Single(this._server.Calls);
        Assert.Equal(Text, call.Text);
        Assert.Equal("speak", call.MetadataOp);
        Assert.Equal("1", call.MetadataVersion);
    }

    /// <summary>The idempotency key is valid, built from the op, and differs between calls.</summary>
    [Fact]
    public async Task Idempotency_key_is_valid_and_differs_between_callsAsync()
    {
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        await client.SpeakAsync(Text, TestContext.Current.CancellationToken);
        await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.All(calls, c => Assert.True(SpeechEnvelopeCodec.IsValidIdempotencyKey(c.IdempotencyKey)));
        Assert.All(calls, c => Assert.StartsWith("speak:", c.IdempotencyKey, StringComparison.Ordinal));
        Assert.NotEqual(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>A transport error is retried once with the same key.</summary>
    [Fact]
    public async Task Transport_error_is_retried_once_with_the_same_keyAsync()
    {
        this._server.Script(SpeechStep.Abort, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.Equal(2, calls.Count);
        Assert.Equal(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>Two transport errors give unavailable after exactly two calls.</summary>
    [Fact]
    public async Task Two_transport_errors_give_unavailable_after_exactly_two_callsAsync()
    {
        this._server.Script(SpeechStep.Abort, SpeechStep.Abort, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
        Assert.Equal(2, this._server.Calls.Count);
    }

    /// <summary>A timeout of the HTTP client is retried once with the same key.</summary>
    [Fact]
    public async Task Timeout_is_retried_once_with_the_same_keyAsync()
    {
        this._server.Script(SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(10)), SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromMilliseconds(300));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Ok, result.Status);
        IReadOnlyList<SpeechCall> calls = this._server.Calls;
        Assert.Equal(2, calls.Count);
        Assert.Equal(calls[0].IdempotencyKey, calls[1].IdempotencyKey);
    }

    /// <summary>Connection refused gives unavailable.</summary>
    [Fact]
    public async Task Connection_refused_gives_unavailableAsync()
    {
        Uri closed = FakeSpeechServer.ClosedPortUrl();
        using HttpClient http = CreateHttp(closed, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, closed, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
    }

    /// <summary>A server exception (A2AException) is not retried.</summary>
    [Fact]
    public async Task Server_exception_is_not_retriedAsync()
    {
        this._server.Script(SpeechStep.Crash, SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A typed error is not retried and its code is reported.</summary>
    [Fact]
    public async Task Typed_error_is_not_retried_and_its_code_is_reportedAsync()
    {
        this._server.Script(SpeechStep.TypedError(SpeechErrorCode.NoPhonemes), SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Equal("no_phonemes", result.Detail);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A wrong token is refused before the agent runs and is not retried.</summary>
    [Fact]
    public async Task Wrong_token_is_refused_before_the_agent_runs_and_is_not_retriedAsync()
    {
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(5), credential: WrongToken);
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());

        SpeechCallResult result = await client.SpeakAsync(Text, TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Error, result.Status);
        Assert.Empty(this._server.Calls);
    }

    /// <summary>The budget runs on the time provider: past it the call gives unavailable without a retry.</summary>
    [Fact]
    public async Task Budget_comes_from_the_time_provider_and_ends_the_call_without_a_retryAsync()
    {
        this._server.Script(SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(20)), SpeechStep.Success);
        FakeTimeProvider time = new();
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(60));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, time, callBudget: TimeSpan.FromSeconds(30));

        Task<SpeechCallResult> pending = client.SpeakAsync(Text, TestContext.Current.CancellationToken);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(31));
        SpeechCallResult result = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(SpeechCallStatus.Unavailable, result.Status);
        Assert.Single(this._server.Calls);
    }

    /// <summary>A cancelled caller token is not a retry case and reaches the caller.</summary>
    [Fact]
    public async Task Cancelled_caller_token_reaches_the_caller_without_a_retryAsync()
    {
        this._server.Script(SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(20)), SpeechStep.Success);
        using HttpClient http = CreateHttp(this._server.BaseUrl, TimeSpan.FromSeconds(60));
        SpeechClient client = CreateClient(http, this._server.BaseUrl, new FakeTimeProvider());
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<SpeechCallResult> pending = client.SpeakAsync(Text, caller.Token);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Single(this._server.Calls);
    }

    /// <summary>The HTTP clients of the host carry the configured timeouts.</summary>
    [Fact]
    public async Task Http_client_timeouts_are_the_configured_valuesAsync()
    {
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            this._server.BaseUrl,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v["LabRadio:Speech:CallTimeout"] = "00:00:07";
                v["LabRadio:Speech:DownloadTimeout"] = "00:00:09";
            }).ConfigureAwait(true);
        IHttpClientFactory factory = host.Services.GetRequiredService<IHttpClientFactory>();

        Assert.Equal(TimeSpan.FromSeconds(7), factory.CreateClient(SpeechClient.HttpClientName).Timeout);
        Assert.Equal(TimeSpan.FromSeconds(9), factory.CreateClient(AudioDownloader.HttpClientName).Timeout);
    }

    private static HttpClient CreateHttp(Uri baseUrl, TimeSpan timeout, string credential = HostTestConfig.ControlToken)
    {
        HttpClient http = new() { BaseAddress = baseUrl, Timeout = timeout };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return http;
    }

    private static SpeechClient CreateClient(HttpClient http, Uri baseUrl, TimeProvider time, TimeSpan? callBudget = null)
    {
        // The client reads only the base URL and the budget; the transport timeout is the HttpClient's own.
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DirectorSettings.SpeechBaseUrlKey] = baseUrl.ToString(),
            [DirectorSettings.CallTimeoutKey] = "00:00:01",
            [DirectorSettings.CallBudgetKey] = (callBudget ?? TimeSpan.FromSeconds(120)).ToString("c", CultureInfo.InvariantCulture),
            [DirectorSettings.DownloadTimeoutKey] = "00:00:01",
            [DirectorSettings.LeadInKey] = "00:00:00",
        }).Build();
        DirectorSettings settings = new();
        Assert.Empty(settings.Populate(configuration));
        return new SpeechClient(http, Options.Create(settings), time, NullLogger<SpeechClient>.Instance);
    }
}
