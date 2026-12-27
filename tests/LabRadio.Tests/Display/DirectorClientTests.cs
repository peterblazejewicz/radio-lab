// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Display;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>Tests for the questions of the display program to the director: when it asks, what it sends, and what it logs when no answer comes.</summary>
public sealed class DirectorClientTests
{
    private const string NewsState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":{"kind":"news_item","text":"First invented text.","japanese":null,"english":null,"credit":null},"muted":false,"can_mute":true,"next_start_local":null}""";
    private const string PairState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"犬","reading":"いぬ"},{"text":"がいる。"}],"english":null,"credit":"Invented credit"},"muted":false,"can_mute":true,"next_start_local":null}""";
    private const string PairStateWithoutReading = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"犬"},{"text":"がいる。"}],"english":null,"credit":"Invented credit"},"muted":false,"can_mute":true,"next_start_local":null}""";
    private const string MutedNewsState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":{"kind":"news_item","text":"First invented text.","japanese":null,"english":null,"credit":null},"muted":true,"can_mute":true,"next_start_local":null}""";
    private const string IdleState = """{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_local":"2026-12-16T07:00:00"}""";
    private const string MutedReply = """{"outcome":"muted","muted":true}""";
    private const string SinkFailedReply = """{"outcome":"sink_control_failed","muted":false}""";
    private const string MutePath = "/control/display/mute";
    private const string UnmutePath = "/control/display/unmute";
    private const string FailedTouchText = "That did not work";
    private const string LostText = "No connection to the radio";
    private const string BackLine = "Connection to the director is back.";
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(6);

    /// <summary>While the director answers, a request leaves every 250 ms.</summary>
    [Fact]
    public async Task Run_DirectorAnswers_AsksEvery250MillisecondsAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };

        // Act
        await rig.StartAndSettleAsync();
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(1000));

        // Assert
        Assert.Equal([0, 250, 500, 750, 1000], rig.Requests.Select(r => r.At.TotalMilliseconds));
    }

    /// <summary>The time that a reply takes is a part of the 250 ms.</summary>
    [Fact]
    public async Task Run_ReplyTakesTime_KeepsTheIntervalAsync()
    {
        // Arrange
        using DirectorClientRig rig = new();
        TaskCompletionSource<HttpResponseMessage> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Answer = _ => reply.Task;
        rig.Start();

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        reply.SetResult(await DirectorClientRig.Reply(NewsState)(TestContext.Current.CancellationToken));
        await rig.SettleAsync();

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(150), rig.Wait);
    }

    /// <summary>A reply that takes longer than the interval holds back the next request, which leaves as soon as the reply is there.</summary>
    [Fact]
    public async Task Run_ReplyTakesLongerThanInterval_AsksOneAtATimeAsync()
    {
        // Arrange
        using DirectorClientRig rig = new();
        TaskCompletionSource<HttpResponseMessage> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Answer = _ => reply.Task;
        rig.Start();

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(5750));
        int whileOpen = rig.Requests.Count;
        rig.Answer = DirectorClientRig.Reply(NewsState);
        reply.SetResult(await rig.Answer(TestContext.Current.CancellationToken));
        await rig.SettleAsync();

        // Assert
        Assert.Equal(1, whileOpen);
        Assert.Equal([0, 5750], rig.Requests.Select(r => r.At.TotalMilliseconds));
        Assert.Equal(1, rig.MostOpen);
    }

    /// <summary>Without an answer the client goes on every 250 ms until the timeout has passed, and then asks every 5 s.</summary>
    [Fact]
    public async Task Run_ConnectionLost_AsksEvery5SecondsAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.RefuseAsync };

        // Act
        await rig.StartAndSettleAsync();
        await rig.StepUntilAsync(TimeSpan.FromSeconds(16));

        // Assert
        double[] beforeLoss = [.. Enumerable.Range(0, 25).Select(i => i * 250.0)];
        Assert.Equal([.. beforeLoss, 11_000, 16_000], rig.Requests.Select(r => r.At.TotalMilliseconds));
    }

    /// <summary>The director is lost and returns: the present state shows again and the client asks every 250 ms again.</summary>
    [Fact]
    public async Task Run_DirectorLostAndBack_ShowsPresentStateAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();

        // Act
        rig.Answer = DirectorClientRig.RefuseAsync;
        await rig.StepUntilAsync(s_requestTimeout);
        TimeSpan waitWhileLost = rig.Wait;
        rig.Answer = DirectorClientRig.Reply(PairState);
        await rig.StepAsync();

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(5), waitWhileLost);
        Assert.Equal(TimeSpan.FromMilliseconds(250), rig.Wait);
        Assert.Equal([1, null, 2], rig.Screens.Select(s => s.Cue?.EntryIndex));
        Assert.Equal([null, LostText, null], rig.Screens.Select(s => s.Line));
        Assert.Equal(["Connection to the director lost (HttpRequestException).", BackLine], rig.Log);
        Assert.Single(rig.Warnings);
    }

    /// <summary>The state from before the loss shows again when it is still the present one.</summary>
    [Fact]
    public async Task Run_SameStateAfterLoss_ShowsItAgainAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(PairState) };
        await rig.StartAndSettleAsync();

        // Act
        rig.Answer = DirectorClientRig.RefuseAsync;
        await rig.StepUntilAsync(s_requestTimeout);
        rig.Answer = DirectorClientRig.Reply(PairState);
        await rig.StepAsync();

        // Assert
        Assert.Equal([2, null, 2], rig.Screens.Select(s => s.Cue?.EntryIndex));
    }

    /// <summary>A failure that ends before the timeout changes nothing on the screen and writes no line.</summary>
    [Fact]
    public async Task Run_ShortFailure_StaysConnectedAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();

        // Act
        rig.Answer = DirectorClientRig.RefuseAsync;
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(5750));
        rig.Answer = DirectorClientRig.Reply(NewsState);
        await rig.StepAsync();
        rig.Answer = DirectorClientRig.RefuseAsync;
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(11_750));

        // Assert
        Assert.Single(rig.Screens);
        Assert.Empty(rig.Log);
    }

    /// <summary>A request without any reply ends at the timeout on the given clock; the next one leaves at once.</summary>
    [Fact]
    public async Task Run_NoReplyWithinTimeout_GivesTheRequestUpAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.HangAsync };
        rig.Start();
        await rig.Time.WaitForTimerAsync(s_requestTimeout, TestContext.Current.CancellationToken);

        // Act
        rig.Answer = DirectorClientRig.Reply(NewsState);
        rig.Time.Advance(s_requestTimeout);
        await rig.SettleAsync();

        // Assert
        Assert.Equal([0, 6000], rig.Requests.Select(r => r.At.TotalMilliseconds));
        Assert.Equal([LostText, null], rig.Screens.Select(s => s.Line));
        Assert.Equal(["Connection to the director lost (TaskCanceledException).", BackLine], rig.Log);
    }

    /// <summary>Each kind of missing answer is logged once per loss, with its status or its type, without the token and without a text.</summary>
    /// <param name="status">The status of each reply, or null for a refused connection.</param>
    /// <param name="body">The body of each reply.</param>
    /// <param name="reason">The reason in the log line.</param>
    [Theory]
    [InlineData(null, "", "HttpRequestException")]
    [InlineData(302, "", "status 302")]
    [InlineData(401, "", "status 401")]
    [InlineData(403, "", "status 403")]
    [InlineData(429, "", "status 429")]
    [InlineData(500, NewsState, "status 500")]
    [InlineData(200, "First invented text.", "JsonException")]
    [InlineData(200, "null", "JsonException")]
    [InlineData(200, """{"phase":"First invented text."}""", "JsonException")]
    [InlineData(200, """{"phase":"on_air","cue":null,"entry":null,"muted":false,"can_mute":true,"next_start_local":null}""", "JsonException")]
    [InlineData(200, """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":null,"muted":false,"can_mute":true,"next_start_local":null}""", "JsonException")]
    [InlineData(200, """{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_local":null}""", "JsonException")]
    public async Task Run_NoAnswer_LogsReasonOncePerLossAsync(int? status, string body, string reason)
    {
        // Arrange
        Func<CancellationToken, Task<HttpResponseMessage>> failure = status is { } code ? DirectorClientRig.Reply(body, (HttpStatusCode)code) : DirectorClientRig.RefuseAsync;
        using DirectorClientRig rig = new() { Answer = failure };

        // Act
        await rig.StartAndSettleAsync();
        await rig.StepUntilAsync(TimeSpan.FromSeconds(16));
        rig.Answer = DirectorClientRig.Reply(NewsState);
        await rig.StepAsync();
        rig.Answer = failure;
        await rig.StepUntilAsync(TimeSpan.FromSeconds(37));

        // Assert
        string lost = $"Connection to the director lost ({reason}).";
        Assert.Equal([lost, BackLine, lost], rig.Log);
        Assert.Equal([lost, lost], rig.Warnings);
    }

    /// <summary>A request is a plain read of the state route; the token is in the authorization header and nowhere else.</summary>
    [Fact]
    public async Task Run_Request_HasTokenInHeaderOnlyAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };

        // Act
        await rig.StartAndSettleAsync();

        // Assert
        DirectorRequest request = Assert.Single(rig.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("http://localhost:1234/control/display", request.Url.AbsoluteUri);
        Assert.Equal("Authorization: Bearer placeholder-control-token-of-the-tests", request.Headers.Trim());
        Assert.False(request.HasBody);
    }

    /// <summary>The transport of the program follows no redirect and uses no proxy, so the token goes to the configured address only.</summary>
    [Fact]
    public void CreateHandler_Always_HasNoRedirectAndNoProxy()
    {
        // Arrange & Act
        using SocketsHttpHandler handler = DirectorClient.CreateHandler();

        // Assert
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
    }

    /// <summary>An equal state is shown once, also with readings; a state that differs in one reading is shown.</summary>
    [Fact]
    public async Task Run_EqualState_ShowsItOnceAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(PairState) };

        // Act
        await rig.StartAndSettleAsync();
        await rig.StepAsync();
        int afterEqualState = rig.Screens.Count;
        rig.Answer = DirectorClientRig.Reply(PairStateWithoutReading);
        await rig.StepAsync();

        // Assert
        Assert.Equal(1, afterEqualState);
        Assert.Equal(["いぬ", null], rig.Screens.Select(s => s.Entry!.Japanese![0].Reading));
    }

    /// <summary>A stop in the middle of a request ends the client; it is not a lost connection.</summary>
    [Fact]
    public async Task Run_StoppedDuringRequest_EndsWithoutLogLineAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.HangAsync };
        rig.Start();
        rig.Time.Advance(TimeSpan.FromMilliseconds(5999));

        // Act
        await rig.StopAsync();

        // Assert
        Assert.True(rig.Run.IsCanceled);
        Assert.Single(rig.Requests);
        Assert.Empty(rig.Log);
    }

    /// <summary>A touch sends one request without a body, takes the mute state of the reply at once and shows no message, also when nothing changed.</summary>
    /// <param name="mute">Whether the button said mute.</param>
    /// <param name="path">The path of the request.</param>
    /// <param name="outcome">The outcome in the reply.</param>
    /// <param name="muted">The mute state in the reply.</param>
    /// <param name="buttons">The text on the button in each screen, joined by a space.</param>
    [Theory]
    [InlineData(true, MutePath, "muted", true, "Mute Unmute")]
    [InlineData(false, UnmutePath, "unmuted", false, "Unmute Mute")]
    [InlineData(true, MutePath, "already_muted", true, "Mute Unmute")]
    [InlineData(false, UnmutePath, "not_muted", false, "Unmute Mute")]
    [InlineData(true, MutePath, "nothing_to_mute", false, "Mute")]
    public async Task Touch_Reply_ShowsReportedStateAsync(bool mute, string path, string outcome, bool muted, string buttons)
    {
        // Arrange
        string reply = $$"""{"outcome":"{{outcome}}","muted":{{(muted ? "true" : "false")}}}""";
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(mute ? NewsState : MutedNewsState), TouchAnswer = DirectorClientRig.Reply(reply) };
        await rig.StartAndSettleAsync();
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute));

        // Assert
        Assert.False(failed);
        Assert.Equal(buttons, string.Join(' ', rig.Screens.Select(s => s.Button)));
        Assert.All(rig.Screens, s => Assert.Null(s.Message));
        DirectorRequest request = Assert.Single(rig.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal("http://localhost:1234" + path, request.Url.AbsoluteUri);
        Assert.Equal("Authorization: Bearer placeholder-control-token-of-the-tests", request.Headers.Trim());
        Assert.False(request.HasBody);
        Assert.Equal([$"Touch {(mute ? "mute" : "unmute")} at 2026-12-15T07:00:00.1000000+00:00: {outcome}."], rig.Log);
        Assert.Empty(rig.Warnings);
    }

    /// <summary>A failed touch shows the message for 5 s beside the reported state; it goes away while the director sends no new state.</summary>
    /// <param name="status">The status of the reply, or null for a refused connection.</param>
    /// <param name="body">The body of the reply.</param>
    /// <param name="reason">The outcome or the reason in the log line.</param>
    [Theory]
    [InlineData(500, SinkFailedReply, "sink_control_failed")]
    [InlineData(500, "", "status 500")]
    [InlineData(null, "", "HttpRequestException")]
    [InlineData(302, "", "status 302")]
    [InlineData(401, "", "status 401")]
    [InlineData(403, MutedReply, "status 403")]
    [InlineData(429, "", "status 429")]
    [InlineData(200, "First invented text.", "JsonException")]
    [InlineData(200, "null", "JsonException")]
    [InlineData(200, """{"muted":true}""", "JsonException")]
    [InlineData(200, """{"outcome":"muted"}""", "JsonException")]
    public async Task Touch_Fails_ShowsMessageFor5SecondsAsync(int? status, string body, string reason)
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();
        rig.Answer = DirectorClientRig.HangAsync;
        rig.TouchAnswer = status is { } code ? DirectorClientRig.Reply(body, (HttpStatusCode)code) : DirectorClientRig.RefuseAsync;

        // Act
        Task touch = rig.TouchAsync(mute: true);
        bool failed = await rig.TouchFailedAsync(touch);
        rig.Time.Advance(TimeSpan.FromMilliseconds(4999));
        string?[] before = [.. rig.Screens.Select(s => s.Message)];
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        bool failedAgain = await rig.TouchFailedAsync(touch);

        // Assert
        Assert.True(failed);
        Assert.False(failedAgain);
        Assert.Equal([null, FailedTouchText], before);
        Assert.Equal([null, FailedTouchText, null], rig.Screens.Select(s => s.Message));
        Assert.All(rig.Screens, s => Assert.Equal("Mute", s.Button));
        Assert.All(rig.Screens, s => Assert.Equal(1, s.Cue?.EntryIndex));
        Assert.Equal([$"Touch mute at 2026-12-15T07:00:00.0000000+00:00: {reason}."], rig.Log);
    }

    /// <summary>A failed sink command is a report of the director too: the message shows, with the mute state of that reply.</summary>
    [Fact]
    public async Task Touch_SinkControlFailsAfterChangeElsewhere_ShowsStateOfTheReplyAsync()
    {
        // Arrange
        using DirectorClientRig rig = new()
        {
            Answer = DirectorClientRig.Reply(NewsState),
            TouchAnswer = DirectorClientRig.Reply("""{"outcome":"sink_control_failed","muted":true}""", HttpStatusCode.InternalServerError),
        };
        await rig.StartAndSettleAsync();

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));

        // Assert
        Assert.True(failed);
        Assert.Equal([("Mute", null), ("Unmute", FailedTouchText)], rig.Screens.Select(s => (s.Button, s.Message)));
    }

    /// <summary>
    /// A touch without a reply ends at the timeout, with the message and the state that the director last reported. The touch is between two
    /// requests for the state, so nothing else happens at the time of its timeout.
    /// </summary>
    [Fact]
    public async Task Touch_NoReplyWithinTimeout_ShowsMessageAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();
        CancellationToken request = default;
        rig.TouchAnswer = token =>
        {
            request = token;
            return DirectorClientRig.HangAsync(token);
        };

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        Task touch = rig.TouchAsync(mute: true);
        rig.Time.Advance(TimeSpan.FromMilliseconds(150));
        await rig.SettleAsync();
        await rig.StepUntilAsync(s_requestTimeout);
        rig.Time.Advance(TimeSpan.FromMilliseconds(99));
        bool endedEarly = request.IsCancellationRequested;
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.False(endedEarly);
        Assert.True(request.IsCancellationRequested);
        Assert.True(await rig.TouchFailedAsync(touch));
        Assert.Equal([null, FailedTouchText], rig.Screens.Select(s => s.Message));
        Assert.Equal(["Mute", "Mute"], rig.Screens.Select(s => s.Button));
        Assert.Equal(["Touch mute at 2026-12-15T07:00:00.1000000+00:00: TaskCanceledException."], rig.Log);
    }

    /// <summary>A second touch before the reply to the first is dropped; after the reply the button takes the next one.</summary>
    [Fact]
    public async Task Touch_SecondBeforeReply_IsDroppedAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();
        TaskCompletionSource<HttpResponseMessage> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.TouchAnswer = _ => reply.Task;

        // Act
        Task first = rig.TouchAsync(mute: true);
        bool secondTaken = !rig.TouchAsync(mute: true).IsCompleted;
        string[] beforeReply = [.. rig.Touches];
        reply.SetResult(await DirectorClientRig.Reply(MutedReply)(TestContext.Current.CancellationToken));
        bool firstFailed = await rig.TouchFailedAsync(first);
        rig.TouchAnswer = DirectorClientRig.Reply("""{"outcome":"unmuted","muted":false}""");
        bool thirdFailed = await rig.TouchFailedAsync(rig.TouchAsync(mute: false));

        // Assert
        Assert.False(secondTaken);
        Assert.Equal([MutePath], beforeReply);
        Assert.False(firstFailed);
        Assert.False(thirdFailed);
        Assert.Equal([MutePath, UnmutePath], rig.Touches);
        Assert.Equal(["Mute", "Unmute", "Mute"], rig.Screens.Select(s => s.Button));
        Assert.Equal(2, rig.Log.Count);
    }

    /// <summary>A second failure shows the message for 5 s of its own; the end of the first one does not cut it.</summary>
    [Fact]
    public async Task Touch_FailsAgain_ShowsMessageFor5MoreSecondsAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState), TouchAnswer = DirectorClientRig.Reply(SinkFailedReply, HttpStatusCode.InternalServerError) };
        await rig.StartAndSettleAsync();
        Task first = rig.TouchAsync(mute: true);
        Assert.True(await rig.TouchFailedAsync(first));

        // Act
        await rig.StepUntilAsync(TimeSpan.FromSeconds(3));
        Task second = rig.TouchAsync(mute: true);
        bool secondFailed = await rig.TouchFailedAsync(second);
        await rig.StepUntilAsync(TimeSpan.FromSeconds(5));
        await rig.TouchFailedAsync(first);
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(7750));
        string?[] afterFirst = [.. rig.Screens.Select(s => s.Message)];
        await rig.StepAsync();
        await rig.TouchFailedAsync(second);

        // Assert
        Assert.True(secondFailed);
        Assert.Equal([null, FailedTouchText], afterFirst);
        Assert.Equal([null, FailedTouchText, null], rig.Screens.Select(s => s.Message));
    }

    /// <summary>A touch that works takes the message of the failed one before it away.</summary>
    [Fact]
    public async Task Touch_WorksAfterFailure_EndsMessageAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();
        Assert.True(await rig.TouchFailedAsync(rig.TouchAsync(mute: true)));
        rig.TouchAnswer = DirectorClientRig.Reply(MutedReply);

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));

        // Assert
        Assert.False(failed);
        Assert.Equal([null, FailedTouchText, null], rig.Screens.Select(s => s.Message));
        Assert.Equal(["Mute", "Mute", "Unmute"], rig.Screens.Select(s => s.Button));
    }

    /// <summary>A state that was asked for before the reply of a touch came does not change the button, but its entry shows; the next state counts in full.</summary>
    [Fact]
    public async Task Run_StateAskedBeforeTouchReply_KeepsButtonAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState), TouchAnswer = DirectorClientRig.Reply(MutedReply) };
        await rig.StartAndSettleAsync();
        TaskCompletionSource<HttpResponseMessage> state = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Answer = _ =>
        {
            asked.SetResult();
            return state.Task;
        };
        rig.Time.Advance(rig.Wait);
        await Task.WhenAny(asked.Task, rig.Run);

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));
        rig.Answer = DirectorClientRig.Reply(PairState);
        state.SetResult(await rig.Answer(TestContext.Current.CancellationToken));
        await rig.SettleAsync();
        (int?, string?)[] afterOldState = [.. rig.Screens.Select(s => (s.Cue?.EntryIndex, s.Button))];
        await rig.StepAsync();

        // Assert
        Assert.False(failed);
        Assert.Equal([(1, "Mute"), (1, "Unmute"), (2, "Unmute")], afterOldState);
        Assert.Equal([(1, "Mute"), (1, "Unmute"), (2, "Unmute"), (2, "Mute")], rig.Screens.Select(s => (s.Cue?.EntryIndex, s.Button)));
    }

    /// <summary>A touch that got no reply does not hold back the mute state of a state that was asked for before.</summary>
    [Fact]
    public async Task Run_StateAskedBeforeTouchWithoutReply_ChangesButtonAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();
        TaskCompletionSource<HttpResponseMessage> state = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Answer = _ =>
        {
            asked.SetResult();
            return state.Task;
        };
        rig.Time.Advance(rig.Wait);
        await Task.WhenAny(asked.Task, rig.Run);

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));
        state.SetResult(await DirectorClientRig.Reply(MutedNewsState)(TestContext.Current.CancellationToken));
        await rig.SettleAsync();

        // Assert
        Assert.True(failed);
        Assert.Equal(["Mute", "Mute", "Unmute"], rig.Screens.Select(s => s.Button));
    }

    /// <summary>A change of the mute state that came by another way is on the button within 1 s.</summary>
    [Fact]
    public async Task Run_MuteChangesElsewhere_ShowsItWithin1SecondAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();

        // Act
        rig.Answer = DirectorClientRig.Reply(MutedNewsState);
        await rig.StepUntilAsync(TimeSpan.FromSeconds(1));
        string?[] afterMute = [.. rig.Screens.Select(s => s.Button)];
        rig.Answer = DirectorClientRig.Reply(NewsState);
        await rig.StepUntilAsync(TimeSpan.FromSeconds(2));

        // Assert
        Assert.Equal(["Mute", "Unmute"], afterMute);
        Assert.Equal(["Mute", "Unmute", "Mute"], rig.Screens.Select(s => s.Button));
    }

    /// <summary>When the director is lost while mute is on and a touch waits, only the lost connection shows; a touch while lost sends nothing.</summary>
    [Fact]
    public async Task Touch_NoReplyWhileConnectionLost_ShowsLostConnectionAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(MutedNewsState), TouchAnswer = DirectorClientRig.HangAsync };
        await rig.StartAndSettleAsync();
        rig.Answer = DirectorClientRig.RefuseAsync;

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        Task touch = rig.TouchAsync(mute: false);
        rig.Time.Advance(TimeSpan.FromMilliseconds(150));
        await rig.SettleAsync();
        await rig.StepUntilAsync(s_requestTimeout);
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        bool failed = await rig.TouchFailedAsync(touch);
        bool takenWhileLost = !rig.TouchAsync(mute: false).IsCompleted;

        // Assert
        Assert.True(failed);
        Assert.False(takenWhileLost);
        Assert.Equal([UnmutePath], rig.Touches);
        Assert.Equal([null, LostText], rig.Screens.Select(s => s.Line));
        Assert.Equal(["Unmute", null], rig.Screens.Select(s => s.Button));
        Assert.All(rig.Screens, s => Assert.Null(s.Message));
    }

    /// <summary>The reply to a touch is no answer to a request for the state, so it does not put off the lost connection.</summary>
    [Fact]
    public async Task Touch_ReplyWithoutStates_DoesNotPutOffTheLossAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState), TouchAnswer = DirectorClientRig.Reply(MutedReply) };
        await rig.StartAndSettleAsync();
        rig.Answer = DirectorClientRig.RefuseAsync;
        await rig.StepUntilAsync(TimeSpan.FromMilliseconds(5750));

        // Act
        bool failed = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));
        await rig.StepAsync();

        // Assert
        Assert.False(failed);
        Assert.Equal(s_requestTimeout, rig.Elapsed);
        Assert.Equal([null, null, LostText], rig.Screens.Select(s => s.Line));
    }

    /// <summary>Without a button on the screen a touch sends nothing and writes no line.</summary>
    [Fact]
    public async Task Touch_NoButton_SendsNothingAsync()
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(IdleState), TouchAnswer = DirectorClientRig.Reply(MutedReply) };

        // Act
        bool failedBeforeStart = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));
        await rig.StartAndSettleAsync();
        bool failedWhileIdle = await rig.TouchFailedAsync(rig.TouchAsync(mute: true));

        // Assert
        Assert.False(failedBeforeStart);
        Assert.False(failedWhileIdle);
        Assert.Empty(rig.Touches);
        Assert.Empty(rig.Log);
    }

    /// <summary>No log line and no URL holds the token or a text of an entry, whatever the director answers.</summary>
    [Fact]
    public async Task Run_StatesTouchesAndFailures_LeakNoTokenAndNoTextAsync()
    {
        // Arrange
        string[] secrets = ["placeholder-control-token-of-the-tests", "First invented text.", "犬", "いぬ", "がいる。", "Invented credit"];
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();

        // Act
        foreach (Func<CancellationToken, Task<HttpResponseMessage>> answer in new[]
        {
            DirectorClientRig.Reply(MutedReply),
            DirectorClientRig.Reply(SinkFailedReply, HttpStatusCode.InternalServerError),
            DirectorClientRig.Reply(PairState),
            DirectorClientRig.Reply(NewsState, HttpStatusCode.InternalServerError),
            DirectorClientRig.RefuseAsync,
        })
        {
            rig.TouchAnswer = answer;
            await rig.TouchFailedAsync(rig.TouchAsync(mute: true));
        }

        rig.Answer = DirectorClientRig.Reply(PairState);
        await rig.StepAsync();
        rig.Answer = DirectorClientRig.Reply(PairState, HttpStatusCode.InternalServerError);
        await rig.StepUntilAsync(s_requestTimeout + s_requestTimeout);
        rig.Answer = DirectorClientRig.Reply(NewsState);
        await rig.StepAsync();

        // Assert
        Assert.Equal(7, rig.Log.Count);
        string[] written = [.. rig.Log, .. rig.Requests.Select(r => Uri.UnescapeDataString(r.Url.AbsoluteUri))];
        Assert.All(secrets, secret => Assert.DoesNotContain(written, line => line.Contains(secret, StringComparison.Ordinal)));
    }
}
