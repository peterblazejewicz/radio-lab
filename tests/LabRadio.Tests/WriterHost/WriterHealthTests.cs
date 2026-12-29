// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the health route of the writer host, which gives the state of the model server.</summary>
public sealed class WriterHealthTests : IDisposable
{
    private const string Ready = """{"model_server":"ready"}""";
    private const string Unreachable = """{"model_server":"unreachable"}""";

    /// <summary>The limit of a health request to the model server in the valid test configuration.</summary>
    private static readonly TimeSpan s_probeTimeout = TimeSpan.FromSeconds(3);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-health-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Only status 200 of the model server is ready; the route asks once, with the API key, and itself answers 200.</summary>
    /// <param name="status">The status of the model server.</param>
    /// <param name="expected">The body of the route.</param>
    [Theory]
    [InlineData(200, Ready)]
    [InlineData(204, Unreachable)]
    [InlineData(401, Unreachable)]
    [InlineData(503, Unreachable)]
    public async Task Health_ModelServerAnswers_GivesItsStateAsync(int status, string expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth(status);
        using WriterTestHost host = await WriterTestHost.StartAsync(WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl));

        // Act
        (HttpStatusCode code, string body) = await GetHealthAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Equal(expected, body);
        Assert.Equal("Bearer unit-test-writer-api-key-0123456789", Assert.Single(server.HealthRequests).Authorization);
        Assert.Empty(server.Requests);
    }

    /// <summary>A refused connection is unreachable.</summary>
    [Fact]
    public async Task Health_RefusedConnection_GivesUnreachableAsync()
    {
        // Arrange
        using WriterTestHost host = await WriterTestHost.StartAsync(WriterTestHost.ValidConfig(this._stateRoot, FakeSpeechServer.ClosedPortUrl()));

        // Act
        (HttpStatusCode code, string body) = await GetHealthAsync(host);

        // Assert
        Assert.Equal((HttpStatusCode.OK, Unreachable), (code, body));
    }

    /// <summary>A model server that does not answer is unreachable when the health request ends at its own timeout, not at the limit of a call.</summary>
    [Fact]
    public async Task Health_NoAnswer_GivesUnreachableAtItsOwnTimeoutAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.HealthHangs = true;
        using WriterTestHost host = await WriterTestHost.StartAsync(WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl), time);

        // Act
        Task<(HttpStatusCode Code, string Body)> health = GetHealthAsync(host);
        await time.WaitForTimerAsync(s_probeTimeout, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => server.HealthRequests.Count == 1);
        time.Advance(s_probeTimeout);
        (HttpStatusCode code, string body) = await health.ConfigureAwait(true);

        // Assert
        Assert.Equal((HttpStatusCode.OK, Unreachable), (code, body));
    }

    /// <summary>In <c>replay</c> mode the state is not used and the model server is not asked.</summary>
    [Fact]
    public async Task Health_ReplayMode_GivesNotUsedAndAsksNothingAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        Dictionary<string, string?> values = WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl);
        values["LabRadio:Model:Mode"] = "replay";
        using WriterTestHost host = await WriterTestHost.StartAsync(values);

        // Act
        (HttpStatusCode code, string body) = await GetHealthAsync(host);

        // Assert
        Assert.Equal((HttpStatusCode.OK, """{"model_server":"not_used"}"""), (code, body));
        Assert.Empty(server.HealthRequests);
    }

    /// <summary>The route answers while a <c>write</c> call holds the model server.</summary>
    [Fact]
    public async Task Health_WriteCallOpen_DoesNotWaitForItAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Hang);
        using WriterTestHost host = await WriterTestHost.StartAsync(WriterTestHost.ValidConfig(this._stateRoot, server.BaseUrl), time);
        using HttpClient client = host.CreateClient();
        Task<WriteEnvelope> write = WriterTestHost.WriteAsync(client, WriteEnvelope.Request(WriteEnvelope.WriteOp, "k1", "Hall opens", allowRecorded: false), TestContext.Current.CancellationToken);
        await server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        (HttpStatusCode code, string body) = await GetHealthAsync(host);
        bool writeWasOpen = !write.IsCompleted;
        time.Advance(WriterTestHost.CallTimeout);
        WriteEnvelope reply = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal((HttpStatusCode.OK, Ready), (code, body));
        Assert.True(writeWasOpen);
        Assert.Equal(WriteErrorCode.ModelTimeout, reply.Error?.Code);
    }

    private static async Task<(HttpStatusCode Code, string Body)> GetHealthAsync(WriterTestHost host)
    {
        using HttpClient client = host.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }
}
