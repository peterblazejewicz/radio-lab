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
    /// A stop during the ident (the stopping token of SIGTERM) ends the <c>pw-play</c> child and records the ident <c>failed</c>,
    /// <c>shutdown</c>, although the token is cancelled; its two records are the only ones.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringAir_EndsChildAndRecordsEntryShutdownAsync()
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
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((0, AsRunOutcome.Failed, AsRunReason.Shutdown), (record.EntryIndex, record.Outcome, record.Reason));
        Assert.Equal([(0, AsRunEvent.Started), (0, AsRunEvent.Ended)], rig.AllRecords().Select(r => (r.EntryIndex ?? -1, r.Event)));
    }
}
