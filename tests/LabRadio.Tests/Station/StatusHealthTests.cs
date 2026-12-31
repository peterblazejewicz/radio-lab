// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>
/// The health part of the <c>status</c> reply: the speech host, the writer host, the translator and the model server that each reports, with
/// the configured timeouts on the fake clock (download timeout 5 s, writer call timeout 8 s), and a stopped feed (values as literals).
/// </summary>
public sealed class StatusHealthTests
{
    private const string WrongToken = "a-wrong-token-of-sufficient-length-0123456789";
    private static readonly TimeSpan s_downloadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(8);

    /// <summary>A speech agent card answered 200 gives the speech host ready.</summary>
    [Fact]
    public async Task Status_SpeechCardAnswers200_SpeechIsReadyAsync()
    {
        // Arrange
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(speech.BaseUrl, new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("ready", Health(reply).GetProperty("speech").GetString());
        Assert.Equal(1, speech.CardRequests);
    }

    /// <summary>A speech agent card answered 503 gives the speech host not ready.</summary>
    [Fact]
    public async Task Status_SpeechCardAnswers503_SpeechIsNotReadyAsync()
    {
        // Arrange
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        speech.CardFails = true;
        using DirectorTestHost host = await DirectorTestHost.StartAsync(speech.BaseUrl, new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("not_ready", Health(reply).GetProperty("speech").GetString());
    }

    /// <summary>A speech agent card with no answer gives the speech host unreachable once the download timeout passes on the fake clock.</summary>
    [Fact]
    public async Task Status_SpeechCardHangs_SpeechIsUnreachableAtTheDownloadTimeoutAsync()
    {
        // Arrange
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        speech.CardHangs = true;
        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(speech.BaseUrl, new FakeAudioPlayer(), time);
        Task<JsonElement> call = StationRig.StatusAsync(host);
        await Eventually.HoldsAsync(() => speech.CardRequests == 1);

        // Act
        await time.AdvanceTimerAsync(s_downloadTimeout);
        JsonElement reply = await call.ConfigureAwait(true);

        // Assert
        Assert.Equal("unreachable", Health(reply).GetProperty("speech").GetString());
    }

    /// <summary>
    /// A writer host whose health route answers is ready, and the model server has the state that the answer gives; one status asks the
    /// health route once.
    /// </summary>
    /// <param name="body">The body of the health route.</param>
    /// <param name="modelServer">The state of the model server in the reply.</param>
    [Theory]
    [InlineData("""{"model_server":"ready"}""", "ready")]
    [InlineData("""{"model_server":"unreachable"}""", "unreachable")]
    [InlineData("""{"model_server":"not_used"}""", "not_used")]
    public async Task Status_WriterHostAnswers_GivesReadyAndTheModelServerStateAsync(string body, string modelServer)
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthBody = body;
        using DirectorTestHost host = await StartAsync(writer);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        AssertWriter(reply, "ready", modelServer);
        Assert.Single(writer.HealthRequests);
    }

    /// <summary>
    /// A writer host whose health route gives no answer is unreachable once the call timeout passes on the fake clock, and the model
    /// server is unknown.
    /// </summary>
    [Fact]
    public async Task Status_WriterHostHangs_IsUnreachableAtTheCallTimeoutAndModelServerUnknownAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthHangs = true;
        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await StartAsync(writer, time);
        Task<JsonElement> call = StationRig.StatusAsync(host);
        await Eventually.HoldsAsync(() => writer.HealthRequests.Count == 1);

        // Act
        await time.AdvanceTimerAsync(s_callTimeout);
        JsonElement reply = await call.ConfigureAwait(true);

        // Assert
        AssertWriter(reply, "unreachable", "unknown");
        Assert.Single(writer.HealthRequests);
    }

    /// <summary>
    /// The speech host and the writer host are asked at once: both requests are there before the clock moves, and one step of the longer
    /// timeout ends both.
    /// </summary>
    [Fact]
    public async Task Status_BothHostsHang_AsksBothAtOnceAsync()
    {
        // Arrange
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        speech.CardHangs = true;
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthHangs = true;
        FakeTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await StartAsync(writer, time, speech: speech.BaseUrl);

        // Act
        Task<JsonElement> call = StationRig.StatusAsync(host);
        await Eventually.HoldsAsync(() => speech.CardRequests == 1 && writer.HealthRequests.Count == 1);
        time.Advance(s_callTimeout);
        JsonElement reply = await call.ConfigureAwait(true);

        // Assert
        Assert.Equal("unreachable", Health(reply).GetProperty("speech").GetString());
        AssertWriter(reply, "unreachable", "unknown");
    }

    /// <summary>
    /// With the feed of Japanese headlines the translator and its model server have fields of their own, which do not change those of the
    /// writer host.
    /// </summary>
    [Theory]
    [InlineData(200, """{"model_server":"ready"}""", "ready", "ready")]
    [InlineData(200, """{"model_server":"unreachable"}""", "ready", "unreachable")]
    [InlineData(200, """{"model_server":"not_used"}""", "ready", "not_used")]
    [InlineData(503, """{"model_server":"ready"}""", "not_ready", "unknown")]
    public async Task Status_TranslatorAnswers_GivesItsStateBesideTheWriterAsync(int status, string body, string translator, string modelServer)
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        using FakeWriterServer second = await FakeWriterServer.StartTranslatorAsync(TestContext.Current.CancellationToken);
        second.ScriptHealth(status);
        second.HealthBody = body;
        using DirectorTestHost host = await StartAsync(writer, translator: second);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        AssertWriter(reply, "ready", "ready");
        AssertTranslator(reply, translator, modelServer);
        Assert.Single(second.HealthRequests);
    }

    /// <summary>The translator is asked at once with the writer host: one step of the call timeout ends both.</summary>
    [Fact]
    public async Task Status_WriterAndTranslatorHang_AsksBothAtOnceAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthHangs = true;
        using FakeWriterServer second = await FakeWriterServer.StartTranslatorAsync(TestContext.Current.CancellationToken);
        second.HealthHangs = true;
        FakeTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await StartAsync(writer, time, translator: second);

        // Act
        Task<JsonElement> call = StationRig.StatusAsync(host);
        await Eventually.HoldsAsync(() => writer.HealthRequests.Count == 1 && second.HealthRequests.Count == 1);
        time.Advance(s_callTimeout);
        JsonElement reply = await call.ConfigureAwait(true);

        // Assert
        AssertWriter(reply, "unreachable", "unknown");
        AssertTranslator(reply, "unreachable", "unknown");
    }

    /// <summary>A writer host that refuses the control token of the director is not ready, and the model server is unknown.</summary>
    [Fact]
    public async Task Status_WriterHostRefusesTheToken_IsNotReadyAndModelServerUnknownAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        using DirectorTestHost host = await StartAsync(writer, controlToken: WrongToken);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host, WrongToken);

        // Assert
        AssertWriter(reply, "not_ready", "unknown");
        Assert.Empty(writer.HealthRequests);
        Assert.Single(host.Logs.Messages, m => m == "Writer host not ready: health route answered 401.");
    }

    /// <summary>A caller that goes away while the writer host is asked ends the status without an error line.</summary>
    [Fact]
    public async Task Status_CallerGoesAway_IsNoErrorAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthHangs = true;
        using DirectorTestHost host = await StartAsync(writer);
        using HttpRequestMessage request = new(HttpMethod.Get, StationRig.StatusRoute);
        request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, HostTestConfig.ControlToken);
        using CancellationTokenSource caller = new();
        Task call = host.Client.SendAsync(request, caller.Token);
        await Eventually.HoldsAsync(() => writer.HealthRequests.Count == 1);

        // Act: the test server ends the call only when its request pipeline has ended, also after the caller has gone.
        await caller.CancelAsync();
        await call.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        // Assert
        Assert.True(call.IsCompleted);
        Assert.DoesNotContain(host.Logs.Messages, m => m.StartsWith("Broadcast status", StringComparison.Ordinal));
    }

    /// <summary>A feed whose host state has stopped on a 403 is stopped with the reason <c>http_403</c>.</summary>
    [Fact]
    public async Task Status_FeedHostStopped_FeedIsStoppedWithTheReasonAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt), root =>
            new FetchStateStore(new StateRootPaths(root)).WriteAsync(
                new FetchState("feed.example", "http_403", PlayoutRig.StartAt, 10800, 0, DateOnly.FromDateTime(PlayoutRig.StartAt.UtcDateTime), 2, null, new Dictionary<string, FeedValidators>()),
                TestContext.Current.CancellationToken));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        JsonElement feed = Health(reply).GetProperty("feeds")[0];
        Assert.Equal("mainichi-en", feed.GetProperty("feed_id").GetString());
        Assert.True(feed.GetProperty("stopped").GetBoolean());
        Assert.Equal("http_403", feed.GetProperty("stop_reason").GetString());
        Assert.Equal(2, feed.GetProperty("requests_today").GetInt32());
    }

    /// <summary>The feed of Japanese headlines is listed with its role.</summary>
    [Fact]
    public async Task Status_JapaneseFeed_IsListedWithItsRoleAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            StationRig.SpeechPlaceholder, new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt), adjust: values => DirectorTestHost.AddJapaneseFeed(values, 3));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        JsonElement feed = Health(reply).GetProperty("feeds")[3];
        Assert.Equal(("mainichi-ja", "news_japanese"), (feed.GetProperty("feed_id").GetString(), feed.GetProperty("role").GetString()));
    }

    /// <summary>Starts a director host that calls the fake writer host and, when given, the fake translator for the feed of Japanese headlines.</summary>
    private static Task<DirectorTestHost> StartAsync(FakeWriterServer writer, TimeProvider? time = null, string controlToken = HostTestConfig.ControlToken, Uri? speech = null, FakeWriterServer? translator = null) =>
        DirectorTestHost.StartAsync(
            speech ?? StationRig.SpeechPlaceholder,
            new FakeAudioPlayer(),
            time ?? new FakeTimeProvider(PlayoutRig.StartAt),
            adjust: values =>
            {
                values[WriterClientSettings.BaseUrlKey] = writer.BaseUrl.ToString();
                values[HostSettings.ControlTokenKey] = controlToken;
                if (translator is not null)
                {
                    DirectorTestHost.AddJapaneseFeed(values, 3);
                    values[WriterClientSettings.TranslatorBaseUrlKey] = translator.BaseUrl.ToString();
                }
            });

    private static void AssertWriter(JsonElement reply, string writer, string modelServer)
    {
        JsonElement health = Health(reply);
        Assert.Equal((writer, modelServer), (health.GetProperty("writer").GetString(), health.GetProperty("model_server").GetString()));
    }

    private static void AssertTranslator(JsonElement reply, string translator, string modelServer)
    {
        JsonElement health = Health(reply);
        Assert.Equal((translator, modelServer), (health.GetProperty("translator").GetString(), health.GetProperty("translator_model_server").GetString()));
    }

    private static JsonElement Health(JsonElement reply) => reply.GetProperty("health");
}
