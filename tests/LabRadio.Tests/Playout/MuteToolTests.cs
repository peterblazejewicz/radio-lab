// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Playout;

/// <summary>
/// The <c>mute</c> and <c>unmute</c> tools over MCP against the director host, with the PipeWire player over a fake process runner:
/// the adopted standard running order airs at its start, and the ident's <c>pw-play</c> start hangs, so each call comes during an
/// entry. Start-up has already unmuted the sink once (no mute file) before any call.
/// </summary>
public sealed class MuteToolTests
{
    private const string MuteTool = "mute";
    private const string UnmuteTool = "unmute";
    private const string SinkControlFailedReply = """{"schema_version":5,"error":"sink_control_failed"}""";
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);

    /// <summary><c>mute</c> during an entry has run the sink mute when it replies, and the entry's player keeps running.</summary>
    [Fact]
    public async Task Mute_DuringAnEntry_MutesTheSinkAndLeavesThePlayerRunningAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.False(reply.IsError);
        JsonElement structured = reply.Structured!.Value;
        Assert.Equal(5, structured.GetProperty("schema_version").GetInt32());
        Assert.Equal("muted", structured.GetProperty("outcome").GetString());
        Assert.True(structured.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal("2026-12-15", structured.GetProperty("mute").GetProperty("programme_id").GetString());
        Assert.Equal(["set-mute", "47", "1"], runner.SinkStarts[^1].Arguments);
        Assert.Equal(2, runner.SinkStarts.Count);
        Assert.False(runner.Starts[^1].Token.IsCancellationRequested);
    }

    /// <summary>
    /// <c>unmute</c> during an entry has run the sink unmute when it replies; the entry plays on to its end with no new start of the
    /// player and is recorded <c>played</c>.
    /// </summary>
    [Fact]
    public async Task Unmute_DuringAnEntry_UnmutesTheSinkAndTheEntryEndsNormallyAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.HangUntil(release.Task));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync(MuteTool);

        // Act
        McpReply reply = await client.CallAsync(UnmuteTool);
        int startsAtUnmute = runner.Starts.Count;
        release.SetResult();
        await Eventually.HoldsAsync(() => Records(host).Count == 2);

        // Assert
        Assert.Equal("unmuted", reply.Structured!.Value.GetProperty("outcome").GetString());
        Assert.False(reply.Structured.Value.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal(["set-mute", "47", "0"], runner.SinkStarts[^1].Arguments);
        Assert.Equal(3, runner.SinkStarts.Count);
        Assert.Equal(startsAtUnmute, runner.Starts.Count);
        Assert.Equal([(AsRunEvent.Started, null), (AsRunEvent.Ended, AsRunOutcome.Played)], Records(host).Select(r => (r.Event, r.Outcome)));
    }

    /// <summary>A second <c>mute</c> replies <c>already_muted</c>, runs no command, adds no record to that of the ident on air and leaves the file as it was.</summary>
    [Fact]
    public async Task Mute_WhileMuted_ChangesNothingAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync(MuteTool);
        string muteFile = new StateRootPaths(host.StateRoot).Mute;
        byte[] fileBefore = await File.ReadAllBytesAsync(muteFile, TestContext.Current.CancellationToken);
        int sinkStartsBefore = runner.SinkStarts.Count;

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("already_muted", reply.Structured!.Value.GetProperty("outcome").GetString());
        Assert.True(reply.Structured.Value.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal(sinkStartsBefore, runner.SinkStarts.Count);
        Assert.Equal([AsRunEvent.Started], Records(host).Select(r => r.Event));
        Assert.Equal(fileBefore, await File.ReadAllBytesAsync(muteFile, TestContext.Current.CancellationToken));
    }

    /// <summary><c>unmute</c> while off replies <c>not_muted</c>, runs no command and writes no file.</summary>
    [Fact]
    public async Task Unmute_WhileNotMuted_ChangesNothingAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        int sinkStartsBefore = runner.SinkStarts.Count;

        // Act
        McpReply reply = await client.CallAsync(UnmuteTool);

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("not_muted", reply.Structured!.Value.GetProperty("outcome").GetString());
        Assert.False(reply.Structured.Value.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal(sinkStartsBefore, runner.SinkStarts.Count);
        Assert.False(File.Exists(new StateRootPaths(host.StateRoot).Mute));
    }

    /// <summary>With no programme in progress, <c>mute</c> replies <c>nothing_to_mute</c>, runs no command and leaves mute off.</summary>
    [Fact]
    public async Task Mute_NoProgrammeInProgress_RepliesNothingToMuteAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, runner, new FakeTimeProvider(PlayoutRig.StartAt));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        int sinkStartsBefore = runner.SinkStarts.Count;

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("nothing_to_mute", reply.Structured!.Value.GetProperty("outcome").GetString());
        Assert.False(reply.Structured.Value.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal(sinkStartsBefore, runner.SinkStarts.Count);
        Assert.False(host.Services.GetRequiredService<MuteControl>().State.On);
        Assert.False(File.Exists(new StateRootPaths(host.StateRoot).Mute));
    }

    /// <summary>
    /// While <c>status</c> shows a running order that no one holds as waiting to air, <c>mute</c> mutes the sink for the rest of the
    /// broadcast day: a mute belongs to the day, not to a block on air.
    /// </summary>
    [Fact]
    public async Task Mute_UnheldRunningOrderWaitingToAir_MutesForTheDayAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StationRig.StartUnheldPastHardOutAsync(runner);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        McpReply status = await client.CallAsync("status");
        Assert.Equal("waiting_to_air", status.Structured!.Value.GetProperty("programme").GetProperty("phase").GetString());
        int sinkStartsBefore = runner.SinkStarts.Count;

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("""{"schema_version":5,"outcome":"muted","mute":{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T09:00:00+00:00"}}""", reply.Text);
        Assert.Equal(sinkStartsBefore + 1, runner.SinkStarts.Count);
    }

    /// <summary>A sink mute that exits 1 gives the error <c>sink_control_failed</c>; mute stays off and no file is written.</summary>
    [Fact]
    public async Task Mute_SinkCommandFails_RepliesSinkControlFailedAndStaysOffAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        runner.SinkExitWith(1);

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(SinkControlFailedReply, reply.Structured!.Value.GetRawText());
        Assert.False(host.Services.GetRequiredService<MuteControl>().State.On);
        Assert.False(File.Exists(new StateRootPaths(host.StateRoot).Mute));
    }

    /// <summary>A sink unmute that exits 1 gives the error <c>sink_control_failed</c>; mute stays on and the file is kept.</summary>
    [Fact]
    public async Task Unmute_SinkCommandFails_RepliesSinkControlFailedAndStaysOnAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync(MuteTool);
        runner.SinkExitWith(1);

        // Act
        McpReply reply = await client.CallAsync(UnmuteTool);

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(SinkControlFailedReply, reply.Structured!.Value.GetRawText());
        Assert.True(host.Services.GetRequiredService<MuteControl>().State.On);
        Assert.True(File.Exists(new StateRootPaths(host.StateRoot).Mute));
    }

    /// <summary>
    /// A mute file that cannot be written gives the error <c>state_not_saved</c> with the reply fields: mute is on and the sink is
    /// muted.
    /// </summary>
    [Fact]
    public async Task Mute_FileWriteFails_RepliesStateNotSavedWithTheStateAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // A folder where the file should be: the rename into place fails.
        Directory.CreateDirectory(new StateRootPaths(host.StateRoot).Mute);

        // Act
        McpReply reply = await client.CallAsync(MuteTool);

        // Assert
        Assert.True(reply.IsError);
        JsonElement structured = reply.Structured!.Value;
        Assert.Equal(5, structured.GetProperty("schema_version").GetInt32());
        Assert.Equal("state_not_saved", structured.GetProperty("error").GetString());
        Assert.Equal("muted", structured.GetProperty("outcome").GetString());
        Assert.True(structured.GetProperty("mute").GetProperty("on").GetBoolean());
        Assert.Equal(["set-mute", "47", "1"], runner.SinkStarts[^1].Arguments);
    }

    /// <summary>The development trigger while muted is refused as busy: the block that is muted is on air.</summary>
    [Fact]
    public async Task DevelopmentTrigger_WhileMuted_RepliesBusyAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StartAiringAsync(runner, r => r.Hang());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        await client.CallAsync(MuteTool);

        // Act
        using HttpResponseMessage response = await host.PostAsync(DevelopmentTrigger.Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("\"busy\"", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.True(host.Services.GetRequiredService<MuteControl>().State.On);
    }

    /// <summary>
    /// Starts a director whose state root holds the standard running order at its start: the probe and the ident's lead-in exit 0,
    /// and the ident's own start is scripted by <paramref name="ident"/>. Returns when that start has begun.
    /// </summary>
    private static async Task<DirectorTestHost> StartAiringAsync(FakeAudioPlayer runner, Action<FakeAudioPlayer> ident)
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-mute-tool-").FullName;
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, s_speech);
        DirectorTestHost.AddDayBlock(values);
        await StateSeed.RunningOrderAsync(stateRoot, PlayoutRig.Order(s_hardOut)).ConfigureAwait(false);
        runner.ExitWith(0);
        runner.ExitWith(0);
        ident(runner);
        DirectorTestHost host = await DirectorTestHost.StartAsync(values, runner, new FakeTimeProvider(PlayoutRig.StartAt)).ConfigureAwait(false);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return host;
    }

    private static IReadOnlyList<AsRunEntry> Records(DirectorTestHost host) =>
        host.Services.GetRequiredService<AsRunIndex>().RecordsOf(PlayoutRig.ProgrammeId);
}
