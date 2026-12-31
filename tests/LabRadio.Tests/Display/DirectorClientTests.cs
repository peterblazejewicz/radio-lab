// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Display;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Display;

/// <summary>Tests for the questions of the display program to the director: when it asks, what it sends, and what it logs when no answer comes.</summary>
public sealed class DirectorClientTests
{
    private const string NewsState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":{"kind":"news_item","text":"First invented text.","japanese":null,"english":null,"credit":null},"next_start_local":null}""";
    private const string PairState = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"犬","reading":"いぬ"},{"text":"がいる。"}],"english":null,"credit":"Invented credit"},"next_start_local":null}""";
    private const string PairStateWithoutReading = """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[{"text":"犬"},{"text":"がいる。"}],"english":null,"credit":"Invented credit"},"next_start_local":null}""";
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
    [InlineData(200, """{"phase":"on_air","cue":null,"entry":null,"next_start_local":null}""", "JsonException")]
    [InlineData(200, """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":1,"started_at":"2026-12-15T07:00:00+00:00"},"entry":null,"next_start_local":null}""", "JsonException")]
    [InlineData(200, """{"phase":"on_air","cue":null,"entry":{"kind":"news_item","text":"First invented text.","japanese":null,"english":null,"credit":null},"next_start_local":null}""", "JsonException")]
    [InlineData(200, """{"phase":"on_air","cue":{"programme_id":"2026-12-15","entry_index":2,"started_at":"2026-12-15T07:01:00+00:00"},"entry":{"kind":"pair_japanese","text":null,"japanese":[null],"english":null,"credit":null},"next_start_local":null}""", "JsonException")]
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

    /// <summary>An idle state without a next start is an answer: the screen says that the broadcast is paused, or names the station alone when the reply has no word of a pause.</summary>
    /// <param name="body">The body of each reply.</param>
    /// <param name="line">The text under the name of the station; null for none.</param>
    [Theory]
    [InlineData("""{"phase":"idle","cue":null,"entry":null,"next_start_local":null,"paused":true}""", "The broadcast is paused")]
    [InlineData("""{"phase":"idle","cue":null,"entry":null,"next_start_local":null}""", null)]
    public async Task Run_IdleWithoutNextStart_ShowsTheStateAsync(string body, string? line)
    {
        // Arrange
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(body) };

        // Act
        await rig.StartAndSettleAsync();
        await rig.StepUntilAsync(s_requestTimeout + TimeSpan.FromSeconds(1));

        // Assert
        Screen screen = Assert.Single(rig.Screens);
        Assert.Equal(("Lab Radio", line), (screen.Heading, screen.Line));
        Assert.Empty(rig.Log);
    }

    /// <summary>The first entry of the second of two blocks shows within 500 ms of its start, in the place of the entry of the first one.</summary>
    [Fact]
    public async Task Run_NextBlockBegins_ShowsItsFirstEntryWithinHalfASecondAsync()
    {
        // Arrange
        const string FirstId = "2026-12-15T0700";
        const string SecondId = "2026-12-15T0800";
        RunningOrder first = DisplayStateTests.Order(PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0));
        TaskCompletionSource end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAudioPlayer runner = new();

        // The probe, the lead-in and the first ident; then the lead-in and the second ident.
        runner.ExitWith(0);
        runner.ExitWith(0);
        runner.HangUntil(end.Task);
        runner.ExitWith(0);
        runner.Hang();
        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        using DirectorTestHost host = await StationRig.StartAsync(
            time,
            async root =>
            {
                await StateSeed.RunningOrderAsync(root, first with { Entries = [.. first.Entries, PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0)] }).ConfigureAwait(false);
                await StateSeed.RunningOrderAsync(root, first with { ProgrammeId = SecondId, Entries = [.. first.Entries, PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0)] }).ConfigureAwait(false);
            },
            runner,
            adjust: values => PlayoutRig.SetBlocks(values, onAirEnd: "10:00", "07:00", "08:00"));
        BlockPlayer playout = host.Services.GetRequiredService<BlockPlayer>();
        await Eventually.HoldsAsync(() => playout.Cue?.Order.ProgrammeId == FirstId);
        using DirectorClientRig rig = new() { Answer = _ => DisplayStateTests.GetAsync(host) };
        await rig.StartAndSettleAsync();
        CueEvent? before = rig.Screens.Last().Cue;

        // Act
        end.SetResult();
        await time.AdvanceToTheLastMinuteAsync(PlayoutRig.StartAt.AddHours(1));
        await Eventually.HoldsAsync(() => playout.Cue?.Order.ProgrammeId == SecondId);
        await rig.StepUntilAsync(rig.Elapsed + TimeSpan.FromMilliseconds(500));

        // Assert
        CueEvent? after = rig.Screens.Last().Cue;
        Assert.Equal((FirstId, 0), (before?.ProgrammeId, before?.EntryIndex));
        Assert.Equal((SecondId, 0), (after?.ProgrammeId, after?.EntryIndex));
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

    /// <summary>No log line and no URL holds the token or a text of an entry, whatever the director answers.</summary>
    [Fact]
    public async Task Run_StatesAndFailures_LeakNoTokenAndNoTextAsync()
    {
        // Arrange
        string[] secrets = ["placeholder-control-token-of-the-tests", "First invented text.", "犬", "いぬ", "がいる。", "Invented credit"];
        using DirectorClientRig rig = new() { Answer = DirectorClientRig.Reply(NewsState) };
        await rig.StartAndSettleAsync();

        // Act
        rig.Answer = DirectorClientRig.Reply(PairState);
        await rig.StepAsync();
        rig.Answer = DirectorClientRig.Reply(PairState, HttpStatusCode.InternalServerError);
        await rig.StepUntilAsync(s_requestTimeout + s_requestTimeout);
        rig.Answer = DirectorClientRig.Reply(NewsState);
        await rig.StepAsync();

        // Assert
        Assert.Equal(2, rig.Log.Count);
        string[] written = [.. rig.Log, .. rig.Requests.Select(r => Uri.UnescapeDataString(r.Url.AbsoluteUri))];
        Assert.All(secrets, secret => Assert.DoesNotContain(written, line => line.Contains(secret, StringComparison.Ordinal)));
    }
}
