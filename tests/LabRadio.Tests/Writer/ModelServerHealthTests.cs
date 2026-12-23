// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the model server health wait.</summary>
public sealed class ModelServerHealthTests : IDisposable
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(8);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-health-").FullName;
    private readonly TrackingTimeProvider _time = new(s_start);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A healthy server answers the first poll; the request carries the bearer key.</summary>
    [Fact]
    public async Task WaitHealthyAsync_HealthyServer_IsHealthyAtTheFirstPollAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        ModelServerHealth health = this.Create(server.BaseUrl);

        // Act
        bool healthy = await health.WaitHealthyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(healthy);
        ModelRequest request = Assert.Single(server.HealthRequests);
        Assert.Equal("/health", request.Path);
        Assert.Equal("Bearer unit-test-writer-api-key-0123456789", request.Authorization);
    }

    /// <summary>The server is polled every <c>Writer:HealthPollInterval</c> until it answers 200.</summary>
    [Fact]
    public async Task WaitHealthyAsync_LoadingServer_PollsUntilHealthyAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth(503, 503, 200);
        ModelServerHealth health = this.Create(server.BaseUrl);

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_poll);
        await this._time.AdvanceTimerAsync(s_poll);
        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.True(healthy);
        Assert.Equal(3, server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(4), this._time.GetUtcNow() - s_start);
    }

    /// <summary>No healthy answer within <c>Writer:HealthWait</c> gives not healthy, the <c>writer_unavailable</c> case.</summary>
    [Fact]
    public async Task WaitHealthyAsync_NeverHealthy_IsUnhealthyAfterHealthWaitAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth([.. Enumerable.Repeat(503, 100)]);
        ModelServerHealth health = this.Create(server.BaseUrl);

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        for (int poll = 1; poll <= 30; poll++)
        {
            await this._time.AdvanceTimerAsync(s_poll);
        }

        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.False(healthy);
        Assert.Equal(TimeSpan.FromSeconds(60), this._time.GetUtcNow() - s_start);
        Assert.Equal(31, server.HealthRequests.Count);
    }

    /// <summary>A forward step of the wall clock during the wait does not end it; a healthy answer within the health wait counts.</summary>
    [Fact]
    public async Task WaitHealthyAsync_WallClockStepsForwardThenHealthy_IsHealthyAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth(503, 503, 200);
        ModelServerHealth health = this.Create(server.BaseUrl);
        long started = this._time.GetTimestamp();

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        await this._time.WaitForTimerAsync(s_poll, TestContext.Current.CancellationToken);
        this._time.StepWallClock(new TimeSpan(7, 40, 0));
        this._time.Advance(s_poll);
        await this._time.AdvanceTimersUntilAsync(wait, ignore: s_callTimeout);
        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.True(healthy);
        Assert.Equal(3, server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(4), this._time.GetElapsedTime(started));
    }

    /// <summary>A backward step of the wall clock during the wait does not lengthen it: a server never healthy is unhealthy after the health wait.</summary>
    [Fact]
    public async Task WaitHealthyAsync_WallClockStepsBackwardNeverHealthy_IsUnhealthyAfterHealthWaitAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth([.. Enumerable.Repeat(503, 100)]);
        ModelServerHealth health = this.Create(server.BaseUrl);
        long started = this._time.GetTimestamp();

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        await this._time.WaitForTimerAsync(s_poll, TestContext.Current.CancellationToken);
        this._time.StepWallClock(TimeSpan.FromHours(-1));
        this._time.Advance(s_poll);
        await this._time.AdvanceTimersUntilAsync(wait, maxTimers: 29, ignore: s_callTimeout);
        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.False(healthy);
        Assert.Equal(31, server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(60), this._time.GetElapsedTime(started));
    }

    /// <summary>
    /// A poll with no answer ends at <c>Writer:CallTimeout</c> (8 s) on the time provider and counts as not healthy; with a health wait
    /// of 8 s the wait then ends not healthy after the one poll.
    /// </summary>
    [Fact]
    public async Task WaitHealthyAsync_PollGetsNoAnswer_EndsThePollAtTheCallTimeoutAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.HealthHangs = true;
        ModelServerHealth health = this.Create(server.BaseUrl, values => values[WriterSettings.HealthWaitKey] = "00:00:08");

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => server.HealthRequests.Count == 1);
        await this._time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.False(healthy);
        Assert.Single(server.HealthRequests);
        Assert.Equal(TimeSpan.FromSeconds(8), this._time.GetUtcNow() - s_start);
    }

    /// <summary>A refused connection counts as not healthy and the poll goes on.</summary>
    [Fact]
    public async Task WaitHealthyAsync_RefusedConnection_IsUnhealthyAfterHealthWaitAsync()
    {
        // Arrange
        ModelServerHealth health = this.Create(FakeSpeechServer.ClosedPortUrl(), values => values[WriterSettings.HealthWaitKey] = "00:00:02");

        // Act
        Task<bool> wait = health.WaitHealthyAsync(TestContext.Current.CancellationToken);
        await this._time.AdvanceTimerAsync(s_poll);
        bool healthy = await wait.ConfigureAwait(true);

        // Assert
        Assert.False(healthy);
        Assert.Equal(TimeSpan.FromSeconds(2), this._time.GetUtcNow() - s_start);
    }

    /// <summary>One probe sends one request: 200 is ready, 500 is unreachable.</summary>
    /// <param name="status">The health answer.</param>
    /// <param name="expected">Whether the probe gives ready.</param>
    [Theory]
    [InlineData(200, true)]
    [InlineData(500, false)]
    public async Task ProbeOnceAsync_HealthAnswer_GivesReadyOnlyOn200Async(int status, bool expected)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.ScriptHealth(status, 200);
        ModelServerHealth health = this.Create(server.BaseUrl);

        // Act
        bool ready = await health.ProbeOnceAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, ready);
        Assert.Single(server.HealthRequests);
    }

    /// <summary>A refused connection gives unreachable, not an exception.</summary>
    [Fact]
    public async Task ProbeOnceAsync_RefusedConnection_GivesUnreachableAsync()
    {
        // Arrange
        ModelServerHealth health = this.Create(FakeSpeechServer.ClosedPortUrl());

        // Act
        bool ready = await health.ProbeOnceAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(ready);
    }

    /// <summary>A probe with no answer ends at <c>Writer:CallTimeout</c> (8 s) on the time provider: unreachable after one request.</summary>
    [Fact]
    public async Task ProbeOnceAsync_NoAnswer_GivesUnreachableAtTheCallTimeoutAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.HealthHangs = true;
        ModelServerHealth health = this.Create(server.BaseUrl);

        // Act
        Task<bool> probe = health.ProbeOnceAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => server.HealthRequests.Count == 1);
        await this._time.AdvanceTimerAsync(s_callTimeout);
        bool ready = await probe.ConfigureAwait(true);

        // Assert
        Assert.False(ready);
        Assert.Single(server.HealthRequests);
        Assert.Equal(s_callTimeout, this._time.GetUtcNow() - s_start);
    }

    private ModelServerHealth Create(Uri baseUrl, Action<Dictionary<string, string?>>? change = null)
    {
        var settings = TestSettings.Writer(TestSettings.Configuration(this._stateRoot, baseUrl, change));
        HttpClient http = new();
        return new ModelServerHealth(http, settings, this._time, NullLogger<ModelServerHealth>.Instance);
    }
}
