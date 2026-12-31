// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Mute and playout on the scripted player: mute changes no player call and no record, so an entry played with mute on is
/// <c>played</c>; the sink mute is applied again before each entry. Mute lasts over a change of block, and the end of the broadcast day
/// or of the development run that it belongs to unmutes the sink.
/// </summary>
public sealed class MuteTests
{
    private const string RunId = "2026-12-15.1";
    private const string NextDayId = "2026-12-16T0700";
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

    /// <summary>An entry that starts and ends with mute on gets one <c>ended</c> record <c>played</c> with no reason.</summary>
    [Fact]
    public async Task AirAsync_EntryPlayedWholeWithMuteOn_IsRecordedPlayedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        AsRunEntry ident = Assert.Single(rig.Records(), r => r.EntryIndex == 0);
        Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Played, null), (ident.Event, ident.Outcome, ident.Reason));
    }

    /// <summary>An entry during which mute comes is <c>played</c>, and so is the next entry, played whole with mute on.</summary>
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
        Assert.Equal(AsRunOutcome.Played, rig.Records()[1].Outcome);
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

    /// <summary>A sink mute that fails before an entry gives exactly one error line; the entry plays and is <c>played</c>.</summary>
    [Fact]
    public async Task AirAsync_SinkMuteFailsBeforeAnEntry_LogsOneErrorAndRecordsTheEntryPlayedAsync()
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
        Assert.Equal(AsRunOutcome.Played, rig.Records()[0].Outcome);
    }

    /// <summary>
    /// <c>mute</c> during the preparation mutes the sink and writes no record; air starts at <c>start_at</c> with its probe and
    /// lead-in, and every entry gets the record it gets without mute, <c>played</c>, with no programme-level record.
    /// </summary>
    [Fact]
    public async Task AirAsync_MuteOnFromThePreparation_RecordsEachEntryPlayedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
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
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// Mute lasts over the change to the next block: the sink stays muted before each of its player calls, nothing unmutes it, and the
    /// mute file stays.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MutedBlockEnds_StaysMutedInTheNextBlockAsync()
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });
        await StartMutedDuringIdentAsync(rig);

        // Act
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal((true, "2026-12-15"), (rig.Mute.State.On, rig.Mute.State.ProgrammeId));
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.Equal([(false, 0)], Unmutes(rig).Select(c => (c.Muted, c.PlaysStarted)));
        Assert.Equal(Enumerable.Range(7, 7), rig.Scripted.SinkCalls.Where(c => c.Muted && c.PlaysStarted >= 7).Select(c => c.PlaysStarted));
        Assert.All(rig.Records("2026-12-15T0800"), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Mute ends with the broadcast day, hours after the last play: one sink unmute call at 22:00, and the mute file goes. The first block
    /// of the next day airs with the sound on.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BroadcastDayEnds_UnmutesTheSinkAndRemovesTheFileAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        bool onBeforeTheEnd = rig.Mute.State.On;

        // Act
        await EndDayAsync(rig);
        (bool On, bool File, DateTimeOffset? At) atTheEnd = (rig.Mute.State.On, File.Exists(rig.Paths.Mute), rig.Mute.State.ChangedAt);
        await AirNextDayAsync(rig);

        // Assert
        Assert.True(onBeforeTheEnd);
        Assert.Equal((false, false, s_lateHardOut), atTheEnd);
        Assert.Equal([0, 8], Unmutes(rig).Select(c => c.PlaysStarted));
        Assert.DoesNotContain(rig.Scripted.SinkCalls, c => c.Muted && c.PlaysStarted >= 8);
        Assert.All(rig.Records(NextDayId), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A sink unmute that fails at the end of the broadcast day gives one error line and is called again, with success, before the first
    /// player call of the next day.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_UnmuteFailsAtTheEndOfTheDay_RetriesBeforeTheNextPlayAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        rig.Scripted.ScriptSinkUnmute(false);

        // Act
        await EndDayAsync(rig);
        int errorsAtTheEnd = rig.Errors.Messages.Count;
        await AirNextDayAsync(rig);

        // Assert
        Assert.Equal(1, errorsAtTheEnd);
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([(true, 0), (false, 8), (true, 8)], Unmutes(rig).Select(c => (c.Succeeded, c.PlaysStarted)));
        Assert.Equal(16, rig.Scripted.Plays.Count);
    }

    /// <summary>
    /// A sink command that throws at the end of the broadcast day gives one error line and does not stop playout: it is called again before
    /// the first player call of the next day.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_UnmuteThrowsAtTheEndOfTheDay_AirsTheNextDayAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        rig.Scripted.SinkFault = new NotSupportedException();

        // Act
        await EndDayAsync(rig);
        rig.Scripted.SinkFault = null;
        await AirNextDayAsync(rig);

        // Assert
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([(true, 0), (true, 8)], Unmutes(rig).Select(c => (c.Succeeded, c.PlaysStarted)));
        Assert.Equal(16, rig.Scripted.Plays.Count);
    }

    /// <summary>
    /// A file removal that fails at the end of the broadcast day gives one error line and is tried again when playout looks for the next
    /// block.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_FileRemovalFailsAtTheEndOfTheDay_RetriesItAsync()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await StartMutedDuringIdentAsync(rig);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);

        // Act
        using (new FileStream(rig.Paths.Mute, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await EndDayAsync(rig);
        }

        bool fileAfterFailure = File.Exists(rig.Paths.Mute);
        await AirNextDayAsync(rig);

        // Assert
        Assert.True(fileAfterFailure);
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.Single(rig.Errors.Messages);
    }

    /// <summary>
    /// The mute of a development run belongs to that run: it ends with the run, and the block of now airs with the sound on after the resume.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DevelopmentRunEnds_EndsItsMuteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = RunId });
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId));
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act: the start of playout applies the mute file.
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(("muted", RunId), (change.Outcome, change.State.ProgrammeId));
        Assert.Equal((false, 8), (Assert.Single(Unmutes(rig)).Muted, Unmutes(rig)[0].PlaysStarted));
        Assert.Equal([RunId, PlayoutRig.ProgrammeId], new[] { RunId, PlayoutRig.ProgrammeId }.Where(id => rig.Records(id).Count == 7));
        Assert.DoesNotContain(rig.Scripted.SinkCalls, c => c.Muted && c.PlaysStarted >= 8);
        Assert.False(File.Exists(rig.Paths.Mute));
    }

    /// <summary>
    /// Mute whose broadcast day is over, before playout has seen it, is ended by the next call: <c>mute</c> has nothing to mute then, and
    /// <c>unmute</c> finds mute off. The sink is unmuted once and the file goes.
    /// </summary>
    /// <param name="mute">Whether the call is <c>mute</c>.</param>
    /// <param name="outcome">Its outcome.</param>
    [Theory]
    [InlineData(true, "nothing_to_mute")]
    [InlineData(false, "not_muted")]
    public async Task MuteAsync_DayOfTheMuteIsOver_EndsItFirstAsync(bool mute, string outcome)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await MuteBeforeAirAsync(rig);
        rig.Time.Advance(TimeSpan.FromHours(15));

        // Act
        MuteChange change = mute ? await rig.Mute.MuteAsync(TestContext.Current.CancellationToken) : await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((outcome, false), (change.Outcome, change.State.On));
        Assert.Equal([true, false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.False(File.Exists(rig.Paths.Mute));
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
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>The mute of a development run that has ended does not reach a block: the sink is unmuted before the probe of the block.</summary>
    [Fact]
    public async Task AirAsync_MuteOfAnEndedRun_UnmutesBeforeTheProbeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId));
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Control.EndRunBlock(RunId);
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([(true, 0), (false, 0)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    private static async Task MuteBeforeAirAsync(PlayoutRig rig)
    {
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.Equal("muted", change.Outcome);
    }

    /// <summary>
    /// Starts the service with the standard running order written and mutes during its held ident, then releases the ident; the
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

    /// <summary>
    /// Advances idle playout to the end of the day, 22:00, and waits until it has looked for the next block: it then waits for the start of
    /// the block of the next day.
    /// </summary>
    private static async Task EndDayAsync(PlayoutRig rig)
    {
        rig.Time.Advance(s_lateHardOut - rig.Time.GetUtcNow());
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(9), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes a running order with the standard shape for the block of the next day, airs it, and stops playout.</summary>
    private static async Task AirNextDayAsync(PlayoutRig rig)
    {
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut.AddDays(1)) with { ProgrammeId = NextDayId, StartAt = PlayoutRig.StartAt.AddDays(1) }).ConfigureAwait(false);
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_lateHardOut.AddDays(1)).ConfigureAwait(false);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static List<ScriptedSinkCall> Unmutes(PlayoutRig rig) => [.. rig.Scripted.SinkCalls.Where(c => !c.Muted)];

    private static IEnumerable<(string, double, double, TimeSpan, DateTimeOffset, DateTimeOffset)> Calls(PlayoutRig rig) =>
        rig.Scripted.Plays.Select(p => (Path.GetFileName(p.Path), p.Seconds, p.Volume, p.LeadIn, p.StartedAt, p.EndedAt));

    private static IEnumerable<(int?, AsRunReason?)> Skips(PlayoutRig rig) =>
        rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped).Select(r => (r.EntryIndex, r.Reason));
}
