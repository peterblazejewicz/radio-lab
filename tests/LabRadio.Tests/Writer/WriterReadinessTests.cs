// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the readiness check of the writer host and its wait.</summary>
public sealed class WriterReadinessTests
{
    private const string WrongToken = "a-wrong-token-of-sufficient-length-0123456789";
    private const string ModelUnreachable = """{"model_server":"unreachable"}""";
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(8);

    /// <summary>A readable answer of status 200 is a ready writer host with the model server's state of the body, from one request.</summary>
    [Theory]
    [InlineData("""{"model_server":"ready"}""", ModelServerState.Ready)]
    [InlineData("""{"model_server":"unreachable"}""", ModelServerState.Unreachable)]
    [InlineData("""{"model_server":"not_used"}""", ModelServerState.NotUsed)]
    public async Task CheckAsync_ReadableBody_GivesReadyAndModelStateAsync(string body, object expected)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthBody = body;

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.Ready, (ModelServerState)expected), state);
        Assert.Equal("/health", Assert.Single(rig.Server.HealthRequests));
    }

    /// <summary>Any other status, also one with a readable body, and a body that is not readable are a writer host that is not ready.</summary>
    [Theory]
    [InlineData(500, """{"model_server":"ready"}""")]
    [InlineData(204, "")]
    [InlineData(200, "")]
    [InlineData(200, "not json")]
    [InlineData(200, "null")]
    [InlineData(200, "{}")]
    [InlineData(200, """{"model_server":"unknown"}""")]
    [InlineData(200, """{"model_server":0}""")]
    public async Task CheckAsync_OtherAnswer_GivesNotReadyAndUnknownAsync(int status, string body)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.ScriptHealth(status);
        rig.Server.HealthBody = body;

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.NotReady, ModelServerState.Unknown), state);
    }

    /// <summary>A refused token is a writer host that is not ready; the log names the status and not the token.</summary>
    [Fact]
    public async Task CheckAsync_WrongToken_GivesNotReadyAndLogsNoTokenAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[HostSettings.ControlTokenKey] = WrongToken);

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.NotReady, ModelServerState.Unknown), state);
        Assert.Contains("Writer host not ready: health route answered 401.", rig.Logs.Messages);
        Assert.All(rig.Logs.Messages, m => Assert.DoesNotContain(WrongToken, m, StringComparison.Ordinal));
    }

    /// <summary>A redirect is another answer: it is not followed.</summary>
    [Fact]
    public async Task CheckAsync_Redirect_SendsNothingToOtherAddressAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        rig.Server.ScriptHealth(307);
        rig.Server.HealthLocation = new Uri(other.BaseUrl, "health");

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.NotReady, ModelServerState.Unknown), state);
        Assert.Empty(other.HealthRequests);
    }

    /// <summary>A refused connection is an unreachable writer host.</summary>
    [Fact]
    public async Task CheckAsync_RefusedConnection_GivesUnreachableAndUnknownAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[WriterClientSettings.BaseUrlKey] = FakeSpeechServer.ClosedPortUrl().ToString());

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.Unreachable, ModelServerState.Unknown), state);
    }

    /// <summary>A connection that breaks inside the health answer is an unreachable writer host, not an unreadable body.</summary>
    [Fact]
    public async Task CheckAsync_AnswerCut_GivesUnreachableAndUnknownAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthCuts = true;

        // Act
        (WriterHealth Writer, ModelServerState ModelServer) state = await rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.Unreachable, ModelServerState.Unknown), state);
        Assert.Single(rig.Logs.Messages, m => m.StartsWith("Received HTTP response headers", StringComparison.Ordinal));
        Assert.Contains("Writer host not ready (HttpRequestException).", rig.Logs.Messages);
    }

    /// <summary>A check with no answer ends at the call timeout (8 s): an unreachable writer host after one request.</summary>
    [Fact]
    public async Task CheckAsync_NoAnswer_GivesUnreachableAtCallTimeoutAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthHangs = true;

        // Act
        Task<(WriterHealth Writer, ModelServerState ModelServer)> check = rig.Readiness.CheckAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_callTimeout);

        // Assert
        Assert.Equal((WriterHealth.Unreachable, ModelServerState.Unknown), await check.ConfigureAwait(true));
        Assert.Equal(s_callTimeout, rig.Elapsed);
    }

    /// <summary>The caller's cancellation reaches the caller.</summary>
    [Fact]
    public async Task CheckAsync_CallerCancels_ReachesCallerAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthHangs = true;
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task check = rig.Readiness.CheckAsync(caller.Token);
        await rig.Time.WaitForTimerAsync(s_callTimeout, TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
    }

    /// <summary>A model server that is ready, or not used, passes at the first poll.</summary>
    [Theory]
    [InlineData("""{"model_server":"ready"}""")]
    [InlineData("""{"model_server":"not_used"}""")]
    public async Task WaitReadyAsync_ModelReadyOrNotUsed_PassesAtFirstPollAsync(string body)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthBody = body;

        // Act
        bool ready = await rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(ready);
        Assert.Single(rig.Server.HealthRequests);
    }

    /// <summary>The wait polls every 2 s, past a writer host that is not ready and past a model server that is not, until both are ready.</summary>
    [Fact]
    public async Task WaitReadyAsync_HostThenModelComeUp_PassesAtThirdPollAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.ScriptHealth(503);
        rig.Server.HealthBody = ModelUnreachable;

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_poll);
        await rig.Time.WaitForTimerAsync(s_poll, TestContext.Current.CancellationToken);
        rig.Server.HealthBody = """{"model_server":"ready"}""";
        rig.Time.Advance(s_poll);
        bool ready = await wait.ConfigureAwait(true);

        // Assert
        Assert.True(ready);
        Assert.Equal(3, rig.Server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(4), rig.Elapsed);
    }

    /// <summary>A model server that stays down ends the wait at 60 s, after 31 polls.</summary>
    [Fact]
    public async Task WaitReadyAsync_ModelStaysDown_EndsAtHealthWaitAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthBody = ModelUnreachable;

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(wait, maxTimers: 30, ignore: s_callTimeout);

        // Assert
        Assert.False(await wait.ConfigureAwait(true));
        Assert.Equal(31, rig.Server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(60), rig.Elapsed);
        Assert.Contains("Writer not ready within LabRadio:Writer:HealthWait (31 polls): writer host ready, model server unreachable.", rig.Logs.Messages);
    }

    /// <summary>A refused token does not end the wait early: it is polled for the whole 60 s.</summary>
    [Fact]
    public async Task WaitReadyAsync_WrongToken_PollsForWholeHealthWaitAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[HostSettings.ControlTokenKey] = WrongToken);

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(wait, maxTimers: 30, ignore: s_callTimeout);

        // Assert
        Assert.False(await wait.ConfigureAwait(true));
        Assert.Equal(TimeSpan.FromSeconds(60), rig.Elapsed);
        Assert.Contains("Writer not ready within LabRadio:Writer:HealthWait (31 polls): writer host not_ready, model server unknown.", rig.Logs.Messages);
    }

    /// <summary>The last delay is cut to what is left of the wait: a wait of 3 s polls at 0, 2 and 3 s.</summary>
    [Fact]
    public async Task WaitReadyAsync_WaitIsNoMultipleOfInterval_EndsAtHealthWaitAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[WriterClientSettings.HealthWaitKey] = "00:00:03");
        rig.Server.HealthBody = ModelUnreachable;

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<TimeSpan> delays = await rig.Time.AdvanceTimersUntilAsync(wait, ignore: s_callTimeout);

        // Assert
        Assert.False(await wait.ConfigureAwait(true));
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1)], delays);
        Assert.Equal(3, rig.Server.HealthRequests.Count);
    }

    /// <summary>The time of a poll with no answer counts: with a health wait of 8 s, one poll that ends at the call timeout ends the wait.</summary>
    [Fact]
    public async Task WaitReadyAsync_PollGetsNoAnswer_EndsAfterOnePollAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[WriterClientSettings.HealthWaitKey] = "00:00:08");
        rig.Server.HealthHangs = true;

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Server.HealthRequests.Count == 1);
        await rig.Time.AdvanceTimerAsync(s_callTimeout);
        bool ready = await wait.ConfigureAwait(true);

        // Assert
        Assert.False(ready);
        Assert.Single(rig.Server.HealthRequests);
    }

    /// <summary>A step of the wall clock, forward or backward, neither ends nor lengthens the wait.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(-1)]
    public async Task WaitReadyAsync_WallClockSteps_StillEndsAtHealthWaitAsync(int hours)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.HealthBody = ModelUnreachable;

        // Act
        Task<bool> wait = rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_poll, TestContext.Current.CancellationToken);
        rig.Time.StepWallClock(TimeSpan.FromHours(hours));
        rig.Time.Advance(s_poll);
        await rig.Time.AdvanceTimersUntilAsync(wait, maxTimers: 29, ignore: s_callTimeout);

        // Assert
        Assert.False(await wait.ConfigureAwait(true));
        Assert.Equal(31, rig.Server.HealthRequests.Count);
        Assert.Equal(TimeSpan.FromSeconds(60), rig.Elapsed);
    }

    /// <summary>The check of the translator asks only that host and gives the values of the check of the writer host.</summary>
    [Fact]
    public async Task CheckTranslatorAsync_ReadableBody_GivesReadyAndModelStateAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.HealthBody = ModelUnreachable;

        // Act
        (WriterHealth? Writer, ModelServerState? ModelServer) state = await rig.Readiness.CheckTranslatorAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((WriterHealth.Ready, ModelServerState.Unreachable), state);
        Assert.Equal("/health", Assert.Single(rig.Translator.HealthRequests));
        Assert.Empty(rig.Server.HealthRequests);
    }

    /// <summary>Without the feed of Japanese headlines there is no translator: both states are null and no host is asked.</summary>
    [Fact]
    public async Task CheckTranslatorAsync_NoTranslator_GivesNullAndAsksNoHostAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();

        // Act
        (WriterHealth? Writer, ModelServerState? ModelServer) state = await rig.Readiness.CheckTranslatorAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((null, null), state);
        Assert.Empty(rig.Server.HealthRequests);
    }

    /// <summary>The preparation does not wait for a translator that is not ready.</summary>
    [Fact]
    public async Task WaitReadyAsync_TranslatorNotReady_IsReadyAtOnceAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.ScriptHealth(503);

        // Act
        bool ready = await rig.Readiness.WaitReadyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(ready);
        Assert.Equal(TimeSpan.Zero, rig.Elapsed);
        Assert.Empty(rig.Translator.HealthRequests);
    }
}
