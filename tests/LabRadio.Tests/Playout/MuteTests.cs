// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Mute and playout on the scripted player: mute changes no player call, an entry played whole with mute on is <c>muted</c>, the
/// sink mute is applied again before each entry, and the end of mute's programme unmutes the sink.
/// </summary>
public sealed class MuteTests
{
    private const string NextProgrammeId = "2026-12-16";
    private const string OtherProgrammeId = "2026-12-14";
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>
    /// A programme aired with mute on from before air gives the same player calls at the same fake times, the same timers and the
    /// same hard-out skips as with mute off.
    /// </summary>
    [Fact]
    public async Task AirAsync_MuteOnFromBeforeAir_PlaysAsWithMuteOffAsync()
    {
        // Arrange
        using PlayoutRig off = PlayoutRig.Create(PlayoutRig.StartAt);
        using PlayoutRig on = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(40));
        await off.WriteAsync(order);
        await on.WriteAsync(order);
        await MuteBeforeAirAsync(on);

        // Act
        IReadOnlyList<TimeSpan> waitsOff = await off.AirAsync();
        IReadOnlyList<TimeSpan> waitsOn = await on.AirAsync();

        // Assert
        Assert.NotEmpty(off.Scripted.Plays);
        Assert.Equal(Calls(off), Calls(on));
        Assert.Equal(waitsOff, waitsOn);
        Assert.NotEmpty(Skips(off));
        Assert.Equal(Skips(off), Skips(on));
    }

    /// <summary>An entry that starts and ends with mute on gets one <c>ended</c> record <c>muted</c> with no reason.</summary>
    [Fact]
    public async Task AirAsync_EntryPlayedWholeWithMuteOn_IsRecordedMutedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        AsRunEntry ident = Assert.Single(rig.Records(), r => r.EntryIndex == 0);
        Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Muted, null), (ident.Event, ident.Outcome, ident.Reason));
    }

    /// <summary>An entry during which mute comes is <c>played</c>; the next entry, played whole with mute on, is <c>muted</c>.</summary>
    [Fact]
    public async Task AirAsync_MuteDuringAnEntry_RecordsThatEntryPlayedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(AsRunOutcome.Played, rig.Records()[0].Outcome);
        Assert.Equal(AsRunOutcome.Muted, rig.Records()[1].Outcome);
    }

    /// <summary>An entry during which <c>unmute</c> comes is <c>played</c>, and so are the entries after it.</summary>
    [Fact]
    public async Task AirAsync_UnmuteDuringAnEntry_RecordsThatEntryPlayedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(AsRunOutcome.Played, rig.Records()[0].Outcome);
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// An entry that starts with mute on, during which <c>unmute</c> and then <c>mute</c> come, is <c>played</c>: mute was not on
    /// throughout, though it is on at the entry's end.
    /// </summary>
    [Fact]
    public async Task AirAsync_UnmuteThenMuteDuringAnEntry_RecordsThatEntryPlayedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(AsRunOutcome.Played, rig.Records()[0].Outcome);
        Assert.Equal(AsRunOutcome.Muted, rig.Records()[1].Outcome);
    }

    /// <summary>A failed play with mute on keeps its outcome: <c>failed</c>, <c>player_failed</c>.</summary>
    [Fact]
    public async Task AirAsync_FailedEntryWithMuteOn_KeepsFailedPlayerFailedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (rig.Records()[0].Outcome, rig.Records()[0].Reason));
    }

    /// <summary>With mute on, one sink-mute call comes before each player call: each readiness probe and each entry.</summary>
    [Fact]
    public async Task AirAsync_MuteOn_AppliesTheSinkMuteBeforeEachPlayerCallAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(8, rig.Scripted.Plays.Count);
        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => (true, i)),
            rig.Scripted.SinkCalls.Skip(1).Select(c => (c.Muted, c.PlaysStarted)));
    }

    /// <summary>A sink mute that fails before an entry gives exactly one error line; the entry plays and is <c>muted</c>.</summary>
    [Fact]
    public async Task AirAsync_SinkMuteFailsBeforeAnEntry_LogsOneErrorAndRecordsTheEntryMutedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);

        // The call of the tool, the re-apply before the probe, then the failing re-apply before the ident.
        rig.Scripted.ScriptSinkMute(true, true, false);
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Single(rig.Errors.Messages);
        Assert.Equal(rig.AudioOf(order.Entries[0]), rig.Scripted.Plays[1].Path);
        Assert.Equal(AsRunOutcome.Muted, rig.Records()[0].Outcome);
    }

    /// <summary>
    /// <c>mute</c> during the preparation mutes the sink and writes no record; air starts at <c>start_at</c> with its probe and
    /// lead-in, and every entry gets one <c>muted</c> record with no programme-level record.
    /// </summary>
    [Fact]
    public async Task AirAsync_MutedFromThePreparation_RecordsEachEntryMutedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Preparing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<AsRunEntry> recordsAtMute = rig.Records();

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Empty(recordsAtMute);
        Assert.True(rig.Scripted.SinkCalls[0].Muted);
        Assert.Equal(TimeSpan.FromMinutes(15), waits[0]);
        Assert.Equal(PlayoutRig.StartAt, rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(TimeSpan.FromMilliseconds(700), rig.Scripted.Plays[1].LeadIn);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
    }

    /// <summary>
    /// The end of mute's programme makes one sink unmute call and removes the file before the next programme, whose entries are
    /// <c>played</c>.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MutedProgrammeEnds_UnmutesTheSinkAndRemovesTheFileAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);

        // Act
        await rig.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => Unmutes(rig).Count == 2));
        await rig.Mute.WaitForGateWorkAsync();
        bool fileAfterEnd = File.Exists(rig.Paths.Mute);
        bool onAfterEnd = rig.Mute.State.On;
        await AirNextProgrammeAsync(rig);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(fileAfterEnd);
        Assert.False(onAfterEnd);
        Assert.Equal(2, Unmutes(rig).Count);
        Assert.Equal(8, Unmutes(rig)[1].PlaysStarted);
        Assert.All(rig.Records(NextProgrammeId), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A sink unmute that fails at the programme's end gives one error line and is called again at the next entry boundary, the
    /// next programme's readiness probe, where it succeeds.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_UnmuteFailsAtTheProgrammesEnd_RetriesAtTheNextEntryBoundaryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);
        rig.Scripted.ScriptSinkUnmute(false);

        // Act
        await rig.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => Unmutes(rig).Count == 2));
        await rig.Mute.WaitForGateWorkAsync();
        int errorsAtEnd = rig.Errors.Messages.Count;
        await AirNextProgrammeAsync(rig);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, errorsAtEnd);
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([(true, 0), (false, 8), (true, 8)], Unmutes(rig).Select(c => (c.Succeeded, c.PlaysStarted)));
        Assert.Equal(16, rig.Scripted.Plays.Count);
    }

    /// <summary><c>mute</c> during the readiness probe runs the sink mute and leaves the probe running to its end.</summary>
    [Fact]
    public async Task AirAsync_MuteDuringTheProbe_LeavesTheProbeRunningAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.Script(ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(ScriptedResult.Held, rig.Scripted.Plays[0].Result);
        Assert.Equal((true, 1), (rig.Scripted.SinkCalls[0].Muted, rig.Scripted.SinkCalls[0].PlaysStarted));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
    }

    /// <summary>
    /// A programme that the preparation runner ends turns mute off at its gate release and unmutes the sink before the next
    /// programme's readiness probe.
    /// </summary>
    [Fact]
    public async Task Release_MutedProgrammeEndedInPreparation_UnmutesBeforeTheNextProbeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Gate.Hold(OtherProgrammeId, ProgrammePhase.Preparing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await rig.Log.RecordProgrammeSkipAsync(OtherProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        rig.Gate.Release();
        await Eventually.HoldsAsync(() => !rig.Mute.State.On);
        await rig.AirAsync();

        // Assert
        Assert.Equal([(true, 0), (false, 0)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>Another programme that holds the gate ends mute: the sink is unmuted before its probe and its entries are <c>played</c>.</summary>
    [Fact]
    public async Task AirAsync_AnotherProgrammeHoldsTheGate_EndsMuteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Gate.Hold(OtherProgrammeId, ProgrammePhase.Airing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.False(rig.Mute.State.On);
        Assert.Equal([(true, 0), (false, 0)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A file removal that fails at the programme's end gives one error line and is retried before the next programme airs.</summary>
    [Fact]
    public async Task Release_FileRemovalFailsAtTheProgrammesEnd_RetriesItAsync()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Gate.Hold(OtherProgrammeId, ProgrammePhase.Preparing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await rig.Log.RecordProgrammeSkipAsync(OtherProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        using (new FileStream(rig.Paths.Mute, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            rig.Gate.Release();
            await Eventually.HoldsAsync(() => rig.Errors.Messages.Count == 1);
        }

        bool fileAfterFailure = File.Exists(rig.Paths.Mute);
        await rig.AirAsync();

        // Assert
        Assert.True(fileAfterFailure);
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.Single(rig.Errors.Messages);
    }

    /// <summary>
    /// The preparation runner's release of a muted programme that has ended returns while the sink unmute still runs: the unmute is
    /// queued work, and it ends mute once the command ends.
    /// </summary>
    [Fact]
    public async Task Release_SinkCommandHeldAtTheProgrammesEnd_ReturnsBeforeTheCommandEndsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        rig.Gate.Hold(OtherProgrammeId, ProgrammePhase.Preparing);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await rig.Log.RecordProgrammeSkipAsync(OtherProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        rig.Scripted.HoldSinkCalls();

        // Act
        rig.Gate.Release();
        await rig.Scripted.WaitForHeldSinkCallAsync(TestContext.Current.CancellationToken);
        int unmutesWhileHeld = Unmutes(rig).Count;
        rig.Scripted.ReleaseSinkCalls();
        await rig.Mute.WaitForGateWorkAsync();

        // Assert
        Assert.Equal(0, unmutesWhileHeld);
        Assert.Equal([(true, true), (false, true)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.Succeeded)));
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));
    }

    private static async Task MuteBeforeAirAsync(PlayoutRig rig)
    {
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.WaitingToAir);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the service with the standard running order adopted and mutes during its held ident, then releases the ident; the
    /// probe and the ident are the first two plays, and start-up has made one sink unmute call.
    /// </summary>
    private static async Task StartMutedDuringIdentAsync(PlayoutRig rig)
    {
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut)).ConfigureAwait(false);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        rig.Scripted.ReleaseHeld();
    }

    /// <summary>Hands a next programme with the standard shape to playout and waits until each of its entries has a record.</summary>
    private static async Task AirNextProgrammeAsync(PlayoutRig rig)
    {
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = NextProgrammeId }).ConfigureAwait(false);
        rig.Service.Enqueue(NextProgrammeId);
        await rig.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => rig.Records(NextProgrammeId).Count == 7)).ConfigureAwait(false);
    }

    private static List<ScriptedSinkCall> Unmutes(PlayoutRig rig) => [.. rig.Scripted.SinkCalls.Where(c => !c.Muted)];

    private static IEnumerable<(string, double, double, TimeSpan, DateTimeOffset, DateTimeOffset)> Calls(PlayoutRig rig) =>
        rig.Scripted.Plays.Select(p => (Path.GetFileName(p.Path), p.Seconds, p.Volume, p.LeadIn, p.StartedAt, p.EndedAt));

    private static IEnumerable<(int?, AsRunReason?)> Skips(PlayoutRig rig) =>
        rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped).Select(r => (r.EntryIndex, r.Reason));
}
