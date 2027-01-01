// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>
/// Tests for the mute button of the display as a client of the audio output agent: what it shows for each state of the speaker, when it asks,
/// what a touch does, and what a lost, slow or restarted agent costs.
/// </summary>
public sealed class SpeakerClientTests
{
    private const string Connect = "server/discover";
    private const string State = "state";
    private const string Mute = "mute";
    private const string Unmute = "unmute";
    private const string BackLine = "Connection to the audio output agent is back.";
    private const string RefusedLine = "Connection to the audio output agent lost (HttpRequestException).";
    private const string OtherSink = "test.other-sink:0";
    private const string AgentToken = "unit-test-audio-output-token-0123456789-abcdef";
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(6);

    /// <summary>A connected speaker gives a button with its mute state, which shows once while it stays the same.</summary>
    /// <param name="muted">Whether the speaker is muted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_SpeakerConnected_ShowsItsMuteOnceAsync(bool muted)
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.Muted = muted;

        // Act
        await rig.StartBothAsync();
        await rig.StepAsync();

        // Assert
        Assert.Equal([(muted, false)], rig.Shown);
        Assert.Empty(rig.Log);
    }

    /// <summary>A speaker that is not connected gives no button, also when it was muted; it comes back with the button. An agent that answers is not lost.</summary>
    [Fact]
    public async Task Run_SpeakerGoesAndComesBack_ShowsNoButtonMeanwhileAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.Muted = true;
        await rig.StartAgentAsync(rig.Time);
        rig.Start();
        await rig.SettleAsync();

        // Act
        rig.Sink.DefaultName = OtherSink;
        await LookAsync(rig, () => !rig.AgentState.Connected);
        await rig.StepAsync();
        (bool?, bool)[] whileAway = [.. rig.Shown];
        rig.Sink.DefaultName = AudioOutputTestHost.SinkName;
        await LookAsync(rig, () => rig.AgentState.Connected);
        await rig.StepAsync();

        // Assert
        Assert.Equal([(true, false), (null, false)], whileAway);
        Assert.Equal([(true, false), (null, false), (true, false)], rig.Shown);
        Assert.Empty(rig.Log);
    }

    /// <summary>A speaker that was never there gives no button, and a touch then sends nothing.</summary>
    [Fact]
    public async Task Touch_NoButton_SendsNothingAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.DefaultName = null;

        // Act
        await rig.TouchAsync(mute: true);
        await rig.StartBothAsync();
        await rig.TouchAsync(mute: true);

        // Assert
        Assert.Equal([Connect, State], rig.Calls.Select(c => c.Name));
        Assert.Empty(rig.Shown);
        Assert.Empty(rig.Log);
    }

    /// <summary>The client connects once and asks every 500 ms.</summary>
    [Fact]
    public async Task Run_AgentAnswers_AsksEvery500MillisecondsAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();

        // Act
        await rig.StartBothAsync();
        await rig.StepAsync();
        await rig.StepAsync();

        // Assert
        Assert.Equal([(Connect, 0), (State, 0), (State, 500), (State, 1000)], rig.Calls.Select(c => (c.Name, c.At.TotalMilliseconds)));
    }

    /// <summary>The time that a reply takes is a part of the 500 ms.</summary>
    [Fact]
    public async Task Run_ReplyTakesTime_KeepsTheIntervalAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        TaskCompletionSource<HttpResponseMessage> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await rig.StartAgentAsync();
        rig.Script = call => call.Name == State ? _ => reply.Task : null;
        rig.Start();
        await Eventually.HoldsAsync(() => rig.Calls.Count == 2);

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        reply.SetResult(await rig.Calls.Last().ToolReply("""{"level":40,"muted":true,"connected":true}""")(TestContext.Current.CancellationToken));
        await rig.SettleAsync(TimeSpan.FromMilliseconds(400));

        // Assert
        Assert.Equal([(true, false)], rig.Shown);
    }

    /// <summary>A change that the agent made, by the call of another program or at its set time, shows within 1 s.</summary>
    [Fact]
    public async Task Run_AgentChangesTheMute_ShowsItWithin1SecondAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        using TrackingTimeProvider agentTime = new(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        await rig.StartAgentAsync(agentTime);
        rig.Start();
        await rig.SettleAsync();
        using McpTestClient other = await McpTestClient.ConnectAsync(rig.Agent!);

        // Act
        await other.CallAsync(Mute);
        await rig.StepAsync();
        (bool?, bool)[] afterCall = [.. rig.Shown];
        TimeSpan afterCallAt = rig.Elapsed;
        agentTime.Advance(TimeSpan.FromHours(1));
        await Eventually.HoldsAsync(() => !rig.AgentState.Muted);
        await rig.StepAsync();

        // Assert
        Assert.Equal([(false, false), (true, false)], afterCall);
        Assert.Equal([(false, false), (true, false), (false, false)], rig.Shown);
        Assert.Equal((500, 1000), (afterCallAt.TotalMilliseconds, rig.Elapsed.TotalMilliseconds));
    }

    /// <summary>A change that another program made at the sink shows within 3 s: after the next look of the agent, on the same clock.</summary>
    [Fact]
    public async Task Run_OtherProgramChangesTheSink_ShowsItWithin3SecondsAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartAgentAsync(rig.Time);
        rig.Start();
        await rig.SettleAsync();

        // Act
        rig.Sink.Muted = true;
        await LookAsync(rig, () => rig.AgentState.Muted);
        await rig.StepAsync();

        // Assert
        Assert.Equal([(false, false), (true, false)], rig.Shown);
        Assert.Equal(2500, rig.Elapsed.TotalMilliseconds);
    }

    /// <summary>A touch calls the tool that the button names, and the client asks at once: the button changes with no wait.</summary>
    /// <param name="mute">Whether the button said mute.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="command">The command at the sink.</param>
    [Theory]
    [InlineData(true, Mute, "set-mute 47 1")]
    [InlineData(false, Unmute, "set-mute 47 0")]
    public async Task Touch_AgentMakesTheChange_ShowsItAtOnceAsync(bool mute, string tool, string command)
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.Muted = !mute;
        await rig.StartBothAsync();
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));

        // Act
        await rig.TouchAsync(mute);
        await rig.SettleAsync();

        // Assert
        Assert.Equal([command], rig.Sink.Changes);
        Assert.Equal([(!mute, false), (mute, false)], rig.Shown);
        Assert.Equal([(Connect, 0), (State, 0), (tool, 100), (State, 100)], rig.Calls.Select(c => (c.Name, c.At.TotalMilliseconds)));
        Assert.Equal([$"Touch {tool} at 2026-12-15T07:00:00.1000000+00:00: done."], rig.Log);
        Assert.Empty(rig.Warnings);
    }

    /// <summary>A state that was asked for before the reply to a touch can be older than the change, so the client asks once more, at once.</summary>
    [Fact]
    public async Task Touch_WhileAQuestionIsOpen_AsksOnceMoreAtOnceAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        TaskCompletionSource<HttpResponseMessage> old = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Script = call => call.Name == State ? _ => old.Task : null;
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await Eventually.HoldsAsync(() => rig.Calls.Count == 3);

        // Act
        SpeakerCall open = rig.Calls.Last();
        await rig.TouchAsync(mute: true);
        rig.Script = _ => null;
        old.SetResult(await open.ToolReply("""{"level":40,"muted":false,"connected":true}""")(TestContext.Current.CancellationToken));

        // The wait after the old state has ended before it began; the one after the new state lasts.
        await rig.SettleAsync();
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(false, false), (true, false)], rig.Shown);
        Assert.Equal([(State, 500), (Mute, 500), (State, 500)], rig.Calls.Skip(2).Select(c => (c.Name, c.At.TotalMilliseconds)));
    }

    /// <summary>An agent that cannot make the change says so: the message shows for 5 s beside the button, which stays as the agent reports it.</summary>
    [Fact]
    public async Task Touch_AgentReportsAnError_ShowsMessageFor5SecondsAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.ChangeExitCode = 3;
        await rig.StartBothAsync();

        // Act
        Task touch = rig.TouchAsync(mute: true);
        await rig.WaitForMessageAsync(touch);
        await rig.SettleAsync();
        rig.Time.Advance(TimeSpan.FromMilliseconds(4999));
        (bool?, bool)[] before = [.. rig.Shown];
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await touch.ConfigureAwait(true);

        // Assert
        Assert.Equal([(false, false), (false, true)], before);
        Assert.Equal([(false, false), (false, true), (false, false)], rig.Shown);
        Assert.Equal((State, 0), rig.Calls.Skip(3).Select(c => (c.Name, c.At.TotalMilliseconds)).First());
        Assert.Equal(["Touch mute at 2026-12-15T07:00:00.0000000+00:00: refused by the agent."], rig.Log);
    }

    /// <summary>A touch that gets no usable reply shows the message, with the reason in the log.</summary>
    /// <param name="status">The status of the reply, or null for a refused connection.</param>
    /// <param name="body">The body of the reply.</param>
    /// <param name="reason">The reason in the log line.</param>
    [Theory]
    [InlineData(null, "", "HttpRequestException")]
    [InlineData(401, "", "status 401")]
    [InlineData(500, AgentToken, "status 500")]
    [InlineData(200, AgentToken, "McpException")]
    public async Task Touch_NoReply_ShowsMessageAsync(int? status, string body, string reason)
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        rig.Script = call => call.Name == Mute ? NoReply(status, body) : null;

        // Act
        await rig.WaitForMessageAsync(rig.TouchAsync(mute: true));
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(false, false), (false, true)], rig.Shown);
        Assert.Equal([$"Touch mute at 2026-12-15T07:00:00.0000000+00:00: {reason}."], rig.Log);
    }

    /// <summary>
    /// A touch that hangs costs only that touch: the client goes on asking and shows what the agent reports. At the request timeout the touch
    /// is given up, with the message, and the button takes the next one.
    /// </summary>
    [Fact]
    public async Task Touch_Hangs_GivesUpAtTheTimeoutAndHoldsNothingUpAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        CancellationToken request = default;
        Task<HttpResponseMessage> Hang(CancellationToken token)
        {
            request = token;
            return DirectorClientRig.HangAsync(token);
        }

        rig.Script = call => call.Name == Mute ? Hang : null;

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        Task touch = rig.TouchAsync(mute: true);
        await Eventually.HoldsAsync(() => request.CanBeCanceled);
        using McpTestClient other = await McpTestClient.ConnectAsync(rig.Agent!);
        await other.CallAsync(Mute);
        rig.Time.Advance(TimeSpan.FromMilliseconds(400));
        await rig.SettleAsync();
        (bool?, bool)[] whileOpen = [.. rig.Shown];
        for (int step = 0; step < 11; step++)
        {
            await rig.StepAsync();
        }

        rig.Time.Advance(TimeSpan.FromMilliseconds(99));
        bool endedEarly = request.IsCancellationRequested;
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await rig.WaitForMessageAsync(touch);
        await rig.SettleAsync();
        await rig.TouchAsync(mute: false);
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(false, false), (true, false)], whileOpen);
        Assert.False(endedEarly);
        Assert.Equal([(false, false), (true, false), (true, true), (true, false), (false, false)], rig.Shown);
        Assert.Equal(["Touch mute at 2026-12-15T07:00:00.1000000+00:00: TaskCanceledException.", "Touch unmute at 2026-12-15T07:00:06.1000000+00:00: done."], rig.Log);
    }

    /// <summary>A second touch before the reply to the first one is dropped.</summary>
    [Fact]
    public async Task Touch_SecondBeforeReply_IsDroppedAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Sink.Before = command => command == "set-mute 47 1" ? release.Task : Task.CompletedTask;

        // Act
        Task first = rig.TouchAsync(mute: true);
        await rig.TouchAsync(mute: true);
        release.SetResult();
        await first.ConfigureAwait(true);
        await rig.SettleAsync();

        // Assert
        Assert.Equal([Mute], rig.Calls.Select(c => c.Name).Where(name => name is Mute or Unmute));
        Assert.Single(rig.Log);
    }

    /// <summary>A second failure shows the message for 5 s of its own; the end of the first one does not cut it.</summary>
    [Fact]
    public async Task Touch_FailsAgain_ShowsMessageFor5MoreSecondsAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.ChangeExitCode = 3;
        await rig.StartBothAsync();
        Task first = rig.TouchAsync(mute: true);
        await rig.WaitForMessageAsync(first);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        Task second = rig.TouchAsync(mute: true);
        await rig.WaitForMessageAsync(second);
        rig.Time.Advance(TimeSpan.FromSeconds(2));
        await first.ConfigureAwait(true);
        rig.Time.Advance(TimeSpan.FromMilliseconds(2999));
        (bool?, bool)[] before = [.. rig.Shown];
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await second.ConfigureAwait(true);

        // Assert
        Assert.Equal([(false, false), (false, true)], before);
        Assert.Equal([(false, false), (false, true), (false, false)], rig.Shown);
    }

    /// <summary>A touch that works takes the message of the failed one before it away.</summary>
    [Fact]
    public async Task Touch_WorksAfterFailure_EndsMessageAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Sink.ChangeExitCode = 3;
        await rig.StartBothAsync();
        await rig.WaitForMessageAsync(rig.TouchAsync(mute: true));
        await rig.SettleAsync();
        rig.Sink.ChangeExitCode = 0;

        // Act
        await rig.TouchAsync(mute: true);
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(false, false), (false, true), (false, false), (true, false)], rig.Shown);
    }

    /// <summary>While the agent does not run the display has no button; the client tries every 500 ms, so the button is there with the first answer.</summary>
    [Fact]
    public async Task Run_FirstConnectionFails_ConnectsWhenTheAgentRunsAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        rig.Start();
        await rig.SettleAsync();
        await rig.StepAsync();

        // Act
        await rig.StartAgentAsync();
        await rig.StepAsync();

        // Assert
        Assert.Equal([(Connect, 0), (Connect, 500), (Connect, 1000), (State, 1000)], rig.Calls.Select(c => (c.Name, c.At.TotalMilliseconds)));
        Assert.Equal([(false, false)], rig.Shown);
        Assert.Equal([RefusedLine, BackLine], rig.Log);
        Assert.Equal([RefusedLine], rig.Warnings);
    }

    /// <summary>A first connection that hangs ends at the request timeout and not before, with no second message in the meantime; the next one leaves at once.</summary>
    [Fact]
    public async Task Run_FirstConnectionHangs_TriesAgainAfterTheTimeoutAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartAgentAsync();
        rig.Script = _ => DirectorClientRig.HangAsync;
        rig.Start();
        await Eventually.HoldsAsync(() => rig.Calls.Count == 1);

        // Act
        bool hasLimitOfTheLibrary = rig.Time.HasTimer(TimeSpan.FromSeconds(5));
        rig.Time.Advance(s_requestTimeout - TimeSpan.FromMilliseconds(1));
        rig.Script = _ => null;
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await rig.SettleAsync();

        // Assert
        Assert.False(hasLimitOfTheLibrary, "After 5 s the library would send another first message on its own.");
        Assert.Equal([(Connect, 0), (Connect, 6000), (State, 6000)], rig.Calls.Select(c => (c.Name, c.At.TotalMilliseconds)));
        Assert.Equal([(false, false)], rig.Shown);
        Assert.Equal(["Connection to the audio output agent lost (TaskCanceledException).", BackLine], rig.Log);
    }

    /// <summary>The connection and the first question have one time limit together.</summary>
    [Fact]
    public async Task Run_ConnectionTakesTime_LeavesTheRestToTheQuestionAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartAgentAsync();
        TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Script = call => call.Name == State ? DirectorClientRig.HangAsync : null;
        rig.BeforeAgent = connected.Task;
        rig.Start();
        await Eventually.HoldsAsync(() => rig.Calls.Count == 1);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(4));
        connected.SetResult();
        await Eventually.HoldsAsync(() => rig.Calls.Count == 2);
        rig.Script = _ => null;
        rig.Time.Advance(TimeSpan.FromSeconds(2));
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(Connect, 0), (State, 4000), (State, 6000)], rig.Calls.Select(c => (c.Name, c.At.TotalMilliseconds)));
    }

    /// <summary>A question that hangs leaves the button until the request timeout; then there is none, until the next answer.</summary>
    [Fact]
    public async Task Run_QuestionHangs_ShowsNoButtonAfterTheTimeoutAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        rig.Script = _ => DirectorClientRig.HangAsync;
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await Eventually.HoldsAsync(() => rig.Calls.Count == 3);

        // Act
        rig.Time.Advance(s_requestTimeout - TimeSpan.FromMilliseconds(1));
        (bool?, bool)[] before = [.. rig.Shown];
        rig.Script = _ => null;
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await rig.SettleAsync();

        // Assert
        Assert.Equal([(false, false)], before);
        Assert.Equal([(false, false), (null, false), (false, false)], rig.Shown);
        Assert.Equal([(State, 500), (State, 6500)], rig.Calls.Skip(2).Select(c => (c.Name, c.At.TotalMilliseconds)));
        Assert.Equal(["Connection to the audio output agent lost (TaskCanceledException).", BackLine], rig.Log);
    }

    /// <summary>An answer without a usable state takes the button away at once. It is logged once for each loss, with its status or its type and no text.</summary>
    /// <param name="status">The status of each reply, or null for a refused connection.</param>
    /// <param name="body">The body of each reply; one that starts with a brace is the content of a tool reply.</param>
    /// <param name="reason">The reason in the log line.</param>
    [Theory]
    [InlineData(null, "", "HttpRequestException")]
    [InlineData(302, "", "status 302")]
    [InlineData(401, "", "status 401")]
    [InlineData(500, AgentToken, "status 500")]
    [InlineData(200, AgentToken, "McpException")]
    [InlineData(200, "null", "JsonException")]
    [InlineData(200, """{"error":"command_failed"}""", "JsonException")]
    [InlineData(200, """{"level":40,"connected":true}""", "JsonException")]
    [InlineData(200, """{"level":40,"muted":false}""", "JsonException")]
    public async Task Run_NoState_ShowsNoButtonAndLogsOncePerLossAsync(int? status, string body, string reason)
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        Func<CancellationToken, Task<HttpResponseMessage>> Fail(SpeakerCall call) =>
            body == "null" || body.StartsWith('{') ? call.ToolReply(body) : NoReply(status, body);

        // Act
        rig.Script = Fail;
        await rig.StepAsync();
        await rig.StepAsync();
        rig.Script = _ => null;
        await rig.StepAsync();
        rig.Script = Fail;
        await rig.StepAsync();

        // Assert
        string lost = $"Connection to the audio output agent lost ({reason}).";
        Assert.Equal([(false, false), (null, false), (false, false), (null, false)], rig.Shown);
        Assert.Equal([lost, BackLine, lost], rig.Log);
        Assert.Equal([lost, lost], rig.Warnings);
    }

    /// <summary>
    /// The agent restarts: without it there is no button and a touch that was on its way shows its message; the same client goes on with the
    /// new agent, which still has the mute.
    /// </summary>
    [Fact]
    public async Task Run_AgentRestarts_GoesOnWithTheSameClientAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        await rig.TouchAsync(mute: true);
        await rig.SettleAsync();

        // Act
        rig.StopAgent();
        await rig.WaitForMessageAsync(rig.TouchAsync(mute: false));
        await rig.SettleAsync();
        await rig.StartAgentAsync();
        await rig.StepAsync();

        // Assert
        Assert.Equal([(false, false), (true, false), (true, true), (null, true), (true, true)], rig.Shown);
        Assert.Single(rig.Calls, c => c.Name == Connect);
        Assert.Equal(
            ["Touch mute at 2026-12-15T07:00:00.0000000+00:00: done.", "Touch unmute at 2026-12-15T07:00:00.0000000+00:00: HttpRequestException.", RefusedLine, BackLine],
            rig.Log);
    }

    /// <summary>
    /// Every message is a POST to the one route with the token in the header, also after a first connection that the server refuses. No URL
    /// and no log line holds the token, whatever the agent answers.
    /// </summary>
    [Fact]
    public async Task Run_EveryMessage_HasTheTokenInTheHeaderOnlyAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new() { Script = _ => NoReply(405, AgentToken) };
        rig.Start();
        await rig.SettleAsync();

        // Act
        rig.Script = _ => null;
        await rig.StartAgentAsync();
        await rig.StepAsync();
        await rig.TouchAsync(mute: true);
        await rig.SettleAsync();
        rig.Script = _ => NoReply(401, AgentToken);
        await rig.StepAsync();

        // Assert
        Assert.Equal([Connect, Connect, State, Mute, State, State], rig.Calls.Select(c => c.Name));
        Assert.All(rig.Calls, c => Assert.Equal((HttpMethod.Post, "http://localhost:4321/mcp", "Bearer " + AgentToken), (c.Method, c.Url.AbsoluteUri, c.Authorization)));
        Assert.Equal(4, rig.Log.Count);
        Assert.DoesNotContain(rig.Log, line => line.Contains(AgentToken, StringComparison.Ordinal));
    }

    /// <summary>A stop in the middle of a question ends the client; it is not a lost agent.</summary>
    [Fact]
    public async Task Run_StoppedDuringAQuestion_EndsWithoutLogLineAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();
        rig.Script = _ => DirectorClientRig.HangAsync;
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await Eventually.HoldsAsync(() => rig.Calls.Count == 3);

        // Act
        await rig.StopAsync();

        // Assert
        Assert.True(rig.Run.IsCanceled);
        Assert.Equal([(false, false)], rig.Shown);
        Assert.Empty(rig.Log);
    }

    /// <summary>A stop between two questions ends the client with no wait for the next one.</summary>
    [Fact]
    public async Task Run_StoppedBetweenTwoQuestions_EndsAtOnceAsync()
    {
        // Arrange
        using SpeakerClientRig rig = new();
        await rig.StartBothAsync();

        // Act
        await rig.StopAsync();

        // Assert
        Assert.True(rig.Run.IsCanceled);
        Assert.Equal([Connect, State], rig.Calls.Select(c => c.Name));
        Assert.Empty(rig.Log);
    }

    private static Func<CancellationToken, Task<HttpResponseMessage>> NoReply(int? status, string body) =>
        status is { } code ? DirectorClientRig.Reply(body, (HttpStatusCode)code) : DirectorClientRig.RefuseAsync;

    /// <summary>Lets 2 s pass for the client and an agent on its clock, and waits until the look of the agent at that time has its effect.</summary>
    private static async Task LookAsync(SpeakerClientRig rig, Func<bool> isSeen)
    {
        for (int step = 0; step < 4; step++)
        {
            await rig.StepAsync().ConfigureAwait(false);
        }

        await Eventually.HoldsAsync(isSeen).ConfigureAwait(false);
    }
}
