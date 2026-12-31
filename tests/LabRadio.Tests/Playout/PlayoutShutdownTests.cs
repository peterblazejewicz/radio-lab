// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>Shutdown of playout during air, through the PipeWire player and a fake process runner.</summary>
public sealed class PlayoutShutdownTests
{
    /// <summary>
    /// A stop during the ident (the stopping token of SIGTERM) ends the <c>pw-play</c> child and leaves the ident with its
    /// <c>started</c> record alone, so it can play again at the next start.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringTheIdent_EndsChildAndWritesNoEndedRecordAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.ExitWith(0);
        runner.Hang();
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, runner: runner);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, runner.Starts.Count);
        Assert.True(runner.Starts[2].Token.IsCancellationRequested);
        Assert.Equal([(0, AsRunEvent.Started)], rig.AllRecords().Select(r => (r.EntryIndex ?? -1, r.Event)));
    }

    /// <summary>
    /// A stop during the ident, where the player returns false instead of throwing, is no player failure: the ident gets no
    /// <c>ended</c> record and no later entry any record.
    /// </summary>
    [Fact]
    public async Task StopAsync_PlayerReturnsFalseDuringTheIdent_WritesNoEndedRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.FalseOnStop);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForBlockedAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([(0, AsRunEvent.Started)], rig.AllRecords().Select(r => (r.EntryIndex ?? -1, r.Event)));
    }

    /// <summary>
    /// A stop that comes while the probe before the ident ends well: the ident does not begin and has no <c>started</c> record, so it does not
    /// count as cut at the next start.
    /// </summary>
    [Fact]
    public async Task StopAsync_AsTheProbeEnds_LeavesNoStartedRecordAsync()
    {
        // Arrange
        TimeSpan toTheStart = TimeSpan.FromMinutes(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - toTheStart);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)));
        List<Task> stops = [];
        rig.Scripted.Unscripted = _ =>
        {
            stops.Add(rig.Service.StopAsync(TestContext.Current.CancellationToken));
            return ScriptedResult.Played;
        };
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(toTheStart, TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(toTheStart);
        await rig.Service.ExecuteTask!.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        await Assert.Single(stops);
        Assert.Single(rig.Scripted.Plays);
        Assert.Empty(rig.AllRecords());
    }
}
