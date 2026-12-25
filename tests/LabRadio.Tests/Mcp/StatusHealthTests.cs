// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// The health part of the <c>status</c> reply: the speech host and the writer's model server with their configured timeouts on the
/// fake clock (download timeout 5 s, writer call timeout 8 s), and a stopped feed (values as literals).
/// </summary>
public sealed class StatusHealthTests
{
    private static readonly TimeSpan s_downloadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(8);

    /// <summary>A speech agent card answered 200 gives the speech host ready.</summary>
    [Fact]
    public async Task Status_SpeechCardAnswers200_SpeechIsReadyAsync()
    {
        // Arrange
        using FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(speech.BaseUrl, new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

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
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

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
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Task<McpReply> call = client.CallAsync("status");
        await Eventually.HoldsAsync(() => speech.CardRequests == 1);

        // Act
        await time.AdvanceTimerAsync(s_downloadTimeout);
        McpReply reply = await call.ConfigureAwait(true);

        // Assert
        Assert.Equal("unreachable", Health(reply).GetProperty("speech").GetString());
    }

    /// <summary>A writer host whose health route says that its model server is ready gives the model server ready.</summary>
    [Fact]
    public async Task Status_ModelServerAnswers200_ModelServerIsReadyAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            StationRig.SpeechPlaceholder,
            new FakeAudioPlayer(),
            new FakeTimeProvider(PlayoutRig.StartAt),
            adjust: v => v[WriterClientSettings.BaseUrlKey] = writer.BaseUrl.ToString());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("ready", Health(reply).GetProperty("model_server").GetString());
        Assert.Single(writer.HealthRequests);
    }

    /// <summary>A writer host whose health route gives no answer gives the model server unreachable once the call timeout passes on the fake clock.</summary>
    [Fact]
    public async Task Status_ModelServerHangs_ModelServerIsUnreachableAtTheCallTimeoutAsync()
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        writer.HealthHangs = true;
        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            StationRig.SpeechPlaceholder,
            new FakeAudioPlayer(),
            time,
            adjust: v => v[WriterClientSettings.BaseUrlKey] = writer.BaseUrl.ToString());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Task<McpReply> call = client.CallAsync("status");
        await Eventually.HoldsAsync(() => writer.HealthRequests.Count == 1);

        // Act
        await time.AdvanceTimerAsync(s_callTimeout);
        McpReply reply = await call.ConfigureAwait(true);

        // Assert
        Assert.Equal("unreachable", Health(reply).GetProperty("model_server").GetString());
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
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        JsonElement feed = Health(reply).GetProperty("feeds")[0];
        Assert.Equal("mainichi-en", feed.GetProperty("feed_id").GetString());
        Assert.True(feed.GetProperty("stopped").GetBoolean());
        Assert.Equal("http_403", feed.GetProperty("stop_reason").GetString());
        Assert.Equal(2, feed.GetProperty("requests_today").GetInt32());
    }

    private static JsonElement Health(McpReply reply)
    {
        Assert.False(reply.IsError);
        return reply.Structured!.Value.GetProperty("health");
    }
}
