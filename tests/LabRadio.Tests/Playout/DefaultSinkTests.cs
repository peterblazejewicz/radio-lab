// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Playout;

/// <summary>
/// The check of the default audio sink before each change of its mute, with the PipeWire player over a fake process runner: a default sink
/// that is not the sink of playout, or that cannot be read, is not changed. Each failed check gives one warning line and then the error
/// line of the failed command; a change that the director makes by itself is tried again at the next entry boundary.
/// </summary>
public sealed class DefaultSinkTests
{
    private const string OtherSink = "test.other-sink:0";
    private const string OtherSinkWarning = "The default audio sink is not the sink of playout; its mute was not changed.";
    private const string UnreadableWarning = "The default audio sink could not be read; its mute was not changed.";
    private const string MuteError = "The sink mute command failed.";
    private const string UnmuteError = "The sink unmute command failed.";

    /// <summary>
    /// A call while another sink is the default, also one whose name begins with that of playout or is its beginning: the call fails, the
    /// sink and the mute state stay, and no line names a sink.
    /// </summary>
    /// <param name="defaultSink">The node name of the default sink.</param>
    [Theory]
    [InlineData(OtherSink)]
    [InlineData("test.speaker-sink:0.monitor")]
    [InlineData("test.speaker-sink")]
    [InlineData("Test.speaker-sink:0")]
    public async Task MuteAsync_OtherDefaultSink_ChangesNothingAsync(string defaultSink)
    {
        // Arrange
        FakeAudioPlayer runner = new() { DefaultSinkName = defaultSink };
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("sink_control_failed", change.Outcome);
        Assert.False(rig.Mute.State.On);
        Assert.Empty(runner.SinkStarts);
        Assert.Equal([OtherSinkWarning, MuteError], rig.Warnings.Messages);
        Assert.Equal([MuteError], rig.Errors.Messages);
    }

    /// <summary>A call over MCP while another sink is the default gives <c>sink_control_failed</c>, with the warning before the error line.</summary>
    [Fact]
    public async Task Mute_OtherDefaultSinkOverMcp_RepliesSinkControlFailedAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await StationRig.StartAiringAsync(runner, new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 0);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        int sinkStartsBefore = runner.SinkStarts.Count;
        runner.DefaultSinkName = OtherSink;

        // Act
        McpReply reply = await client.CallAsync("mute");

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal("""{"schema_version":3,"error":"sink_control_failed"}""", reply.Structured!.Value.GetRawText());
        Assert.False(host.Services.GetRequiredService<MuteControl>().State.On);
        Assert.Equal(sinkStartsBefore, runner.SinkStarts.Count);
        Assert.Equal([OtherSinkWarning, MuteError], host.Logs.Messages.Where(m => m is OtherSinkWarning or UnreadableWarning or MuteError));
    }

    /// <summary>
    /// The muted programme ends while another sink is the default: mute is off and that sink is not unmuted. The unmute comes at the next
    /// entry boundary, once the default is the sink of playout again.
    /// </summary>
    [Fact]
    public async Task Release_OtherDefaultSinkAtTheEndOfTheProgramme_UnmutesAtTheNextEntryBoundaryAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Preparing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        runner.DefaultSinkName = OtherSink;

        // Act
        rig.Gate.Release();
        await rig.Mute.WaitForGateWorkAsync();
        bool onAfterTheEnd = rig.Mute.State.On;
        int startsAfterTheEnd = runner.SinkStarts.Count;
        runner.DefaultSinkName = DirectorTestHost.SinkName;
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(onAfterTheEnd);
        Assert.Equal(1, startsAfterTheEnd);
        Assert.Equal([["set-mute", "47", "1"], ["set-mute", "47", "0"]], runner.SinkStarts.Select(s => s.Arguments));
        Assert.Equal([OtherSinkWarning, UnmuteError], rig.Warnings.Messages);
        Assert.Equal([UnmuteError], rig.Errors.Messages);
    }

    /// <summary>
    /// Another sink is the default when mute is applied again before an entry: that sink is not muted and mute stays on. The mute comes at
    /// the next entry boundary, once the default is the sink of playout again.
    /// </summary>
    [Fact]
    public async Task BeforeEntryAsync_OtherDefaultSinkWithMuteOn_MutesAtTheNextEntryBoundaryAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        runner.DefaultSinkName = OtherSink;

        // Act
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);
        int startsAtTheEntry = runner.SinkStarts.Count;
        bool onAtTheEntry = rig.Mute.State.On;
        runner.DefaultSinkName = DirectorTestHost.SinkName;
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((1, true), (startsAtTheEntry, onAtTheEntry));
        Assert.Equal([["set-mute", "47", "1"], ["set-mute", "47", "1"]], runner.SinkStarts.Select(s => s.Arguments));
        Assert.Equal([OtherSinkWarning, MuteError], rig.Warnings.Messages);
        Assert.Equal([MuteError], rig.Errors.Messages);
    }

    /// <summary>
    /// Another sink is the default at start-up: neither the mute of a programme that has not ended nor the unmute without a mute file
    /// changes it. The change comes at the next entry boundary, once the default is the sink of playout again.
    /// </summary>
    /// <param name="muted">Whether the state root holds the mute file of a programme that has not ended.</param>
    /// <param name="value">The value of the change at the entry boundary.</param>
    /// <param name="error">The error line at start-up.</param>
    [Theory]
    [InlineData(true, "1", MuteError)]
    [InlineData(false, "0", UnmuteError)]
    public async Task StartUpAsync_OtherDefaultSink_ChangesTheSinkAtTheNextEntryBoundaryAsync(bool muted, string value, string error)
    {
        // Arrange
        FakeAudioPlayer runner = new() { DefaultSinkName = OtherSink };
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        if (muted)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
            await File.WriteAllTextAsync(rig.Paths.Mute, """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""", TestContext.Current.CancellationToken);
        }

        // Act
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
        int startsAtStartUp = runner.SinkStarts.Count;
        runner.DefaultSinkName = DirectorTestHost.SinkName;
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, startsAtStartUp);
        Assert.Equal(muted, rig.Mute.State.On);
        Assert.Equal(["set-mute", "47", value], Assert.Single(runner.SinkStarts).Arguments);
        Assert.Equal([OtherSinkWarning, error], rig.Warnings.Messages);
        Assert.Equal([error], rig.Errors.Messages);
    }

    /// <summary>
    /// The default sink cannot be read: the program exits with a code, prints no node name, no id or an id that is not in the first line,
    /// cannot start, or is killed at the time-out. The call fails and nothing is changed.
    /// </summary>
    /// <param name="form">The form of the failure.</param>
    [Theory]
    [InlineData("exit_code")]
    [InlineData("no_node_name")]
    [InlineData("no_id")]
    [InlineData("id_not_first")]
    [InlineData("no_output")]
    [InlineData("no_start")]
    [InlineData("hangs")]
    public async Task MuteAsync_DefaultSinkNotReadable_ChangesNothingAsync(string form)
    {
        // Arrange
        string whole = FakeAudioPlayer.InspectOutput(DirectorTestHost.SinkName);
        FakeAudioPlayer runner = new();
        runner.Inspect(form switch
        {
            "exit_code" => _ => Task.FromResult((1, whole)),
            "no_node_name" => _ => Task.FromResult((0, "id 47, type PipeWire:Interface:Node\n  * node.nick = \"test.speaker-sink:0\"\n")),
            "no_id" => _ => Task.FromResult((0, whole.Replace("id 47", "id -", StringComparison.Ordinal))),
            "id_not_first" => _ => Task.FromResult((0, "another line\n" + whole)),
            "no_output" => _ => Task.FromResult((0, string.Empty)),
            "no_start" => _ => throw new System.ComponentModel.Win32Exception("The program cannot start."),
            _ => HangAsync,
        });
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        Task<MuteChange> call = rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        if (form == "hangs")
        {
            await Eventually.HoldsAsync(() => runner.InspectStarts.Count == 1);
            rig.Time.Advance(DirectorTestHost.SinkControlTimeout);
        }

        MuteChange change = await call.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("sink_control_failed", change.Outcome);
        Assert.False(rig.Mute.State.On);
        Assert.Empty(runner.SinkStarts);
        Assert.Equal([UnreadableWarning, MuteError], rig.Warnings.Messages);
        Assert.Equal([MuteError], rig.Errors.Messages);
    }

    /// <summary>The node name is read with the mark of a printed property before it and without one.</summary>
    /// <param name="line">The line of the node name.</param>
    [Theory]
    [InlineData("  * node.name = \"test.speaker-sink:0\"")]
    [InlineData("    node.name = \"test.speaker-sink:0\"")]
    public async Task MuteAsync_NodeNameLineOfThePlayoutSink_MutesTheSinkByItsIdAsync(string line)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Inspect(_ => Task.FromResult((0, "id 163, type PipeWire:Interface:Node\n    client.id = \"31\"\n" + line + "\n")));
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("muted", change.Outcome);
        Assert.Equal(["set-mute", "163", "1"], Assert.Single(runner.SinkStarts).Arguments);
        Assert.Empty(rig.Warnings.Messages);
    }

    /// <summary>A checked sink whose change fails gives the error line only.</summary>
    [Fact]
    public async Task MuteAsync_CommandFailsAfterTheCheck_LogsTheErrorLineOnlyAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.SinkExitWith(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("sink_control_failed", change.Outcome);
        Assert.Single(runner.SinkStarts);
        Assert.Equal([MuteError], rig.Warnings.Messages);
    }

    /// <summary>
    /// The check and the change share one time-out: a check that takes 3 of the 7 seconds leaves 4 for the change, which is then killed.
    /// </summary>
    [Fact]
    public async Task MuteAsync_SlowCheckThenHangingCommand_EndsAtTheOneTimeoutAsync()
    {
        // Arrange
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAudioPlayer runner = new();
        runner.Inspect(async token =>
        {
            await read.Task.WaitAsync(token).ConfigureAwait(false);
            return (0, FakeAudioPlayer.InspectOutput(DirectorTestHost.SinkName));
        });
        runner.SinkHang();
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        Task<MuteChange> call = rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runner.InspectStarts.Count == 1);
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        read.SetResult();
        await Eventually.HoldsAsync(() => runner.SinkStarts.Count == 1);
        rig.Time.Advance(TimeSpan.FromSeconds(4) - TimeSpan.FromTicks(1));
        bool killedEarly = runner.SinkStarts[0].Token.IsCancellationRequested;
        rig.Time.Advance(TimeSpan.FromTicks(1));
        MuteChange change = await call.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(killedEarly);
        Assert.Equal("sink_control_failed", change.Outcome);
        Assert.Equal([MuteError], rig.Warnings.Messages);
    }

    private static async Task<(int ExitCode, string Output)> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        return (0, string.Empty);
    }
}
