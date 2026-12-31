// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Tests for playout with the scripted player and a fake clock. The
/// standard running order (seconds 3, 2, 2, 10, 10, 10, 3; gaps 0.5 s) with lead-in 0.7 s, margin 5 s, idle-gap limit 2 s and probe
/// interval 30 s. Times are whole milliseconds after the programme start.
/// </summary>
public sealed class PlayoutServiceTests
{
    private const string LeadInFilePrefix = "lead-in-";
    private static readonly TimeSpan s_leadIn = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_probeInterval = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>The records of the standard running order found after its hard out with the ident and the date line played.</summary>
    private static readonly (int? EntryIndex, AsRunOutcome? Outcome, AsRunReason? Reason)[] s_afterHardOutWithIdentAndDateLine =
    [
        (0, AsRunOutcome.Played, null),
        (1, AsRunOutcome.Played, null),
        (2, AsRunOutcome.Skipped, AsRunReason.HardOut),
        (3, AsRunOutcome.Skipped, AsRunReason.HardOut),
        (4, AsRunOutcome.Skipped, AsRunReason.HardOut),
        (5, AsRunOutcome.Skipped, AsRunReason.HardOut),
        (6, AsRunOutcome.Skipped, AsRunReason.HardOut),
    ];

    /// <summary>
    /// The probe (the lead-in alone) passes and writes no record; then the lead-in before the ident and each unit whole
    /// with the volume 10^(−6/20); one <c>ended</c> <c>played</c> record per entry; each <c>gap_after</c> waited. The block has one minute, so
    /// the sign-off follows at once.
    /// </summary>
    [Fact]
    [Skill("play_programme", typeof(BlockPlayer))]
    public async Task AirAsync_ReadySink_PlaysLeadInThenEachUnitWholeWithGainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(1), gainDb: -6);
        await rig.WriteAsync(order);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(8, plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal((0.7, 1.0, TimeSpan.Zero, PlayoutRig.StartAt), (plays[0].Seconds, plays[0].Volume, plays[0].LeadIn, plays[0].StartedAt));
        Assert.Equal(order.Entries.Select(rig.AudioOf), plays.Skip(1).Select(p => p.Path));
        Assert.All(plays.Skip(1), p => Assert.Equal(0.5011872336272722, p.Volume, 12));
        Assert.Equal([s_leadIn, .. Enumerable.Repeat(TimeSpan.Zero, 6)], plays.Skip(1).Select(p => p.LeadIn));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700), plays[1].StartedAt);
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700 + 700 + 3000 + 500), plays[2].StartedAt);
        Assert.Equal(Enumerable.Repeat(s_gap, 6), waits);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], records.Select(r => r.EntryIndex ?? -1));
        Assert.All(records, r => Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Played), (r.Event, r.Outcome)));
        Assert.All(records, r => Assert.Null(r.Reason));
        Assert.Equal(order.Entries.Select(e => e.Kind), records.Select(r => r.Kind));
        Assert.Equal(order.Entries.Select(e => e.RefIds), records.Select(r => r.RefIds));
        Assert.All(records, r => Assert.Equal(PlayoutRig.StartAt, r.ScheduledAt));
    }

    /// <summary>
    /// A unit that cannot end before the 8 s that the sign-off may take (46.4 s needed, 46 s left) is skipped <c>hard_out</c>; the sign-off
    /// plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_UnitThatCannotEndByHardOut_SkipsItsEntriesWithHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(54));
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Played],
            rig.Records().Select(r => r.Outcome));
        Assert.Equal(AsRunReason.HardOut, rig.Records()[5].Reason);
        Assert.DoesNotContain(rig.AudioOf(order.Entries[5]), rig.Scripted.Plays.Select(p => p.Path));
    }

    /// <summary>
    /// With the ident played in an earlier session and 20 s left, the first news unit (31.2 s with its lead-in) is
    /// skipped, and so is every later news unit, although one alone (16.2 s) would fit. The sign-off still airs.
    /// </summary>
    [Fact]
    public async Task AirAsync_FirstNewsUnitSkipped_SkipsEveryLaterNewsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromSeconds(60));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(80));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.All(rig.Records().Skip(1).Take(5), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason)));
        Assert.Equal((7, EntryKind.SignOff, AsRunOutcome.Played), (rig.Records().Count, rig.Records()[6].Kind, rig.Records()[6].Outcome));
    }

    /// <summary>
    /// The lead-in is played again after an idle gap at the limit (2 s, equal included), planned gaps included, and not after a gap
    /// below it (1.9 s); every gap is waited. The sign-off, which waits for the last minute of the block, has it too.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdleGapAtLimit_PlaysLeadInAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut, gaps: [0.5, 0.5, 0.5, 2.0, 1.9, 0.5, 0]);
        await rig.WriteAsync(order);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(
            [s_leadIn, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, s_leadIn, TimeSpan.Zero, s_leadIn],
            rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
        Assert.Equal([s_gap, s_gap, s_gap, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1900), s_gap], waits.Take(6));
    }

    /// <summary>
    /// A forward step of the wall clock during a gap below the limit does not make the lead-in due: the gap is elapsed time. It is due before
    /// the sign-off, which waits for the last minute.
    /// </summary>
    [Fact]
    public async Task AirAsync_WallClockStepsForwardDuringGap_PlaysNoLeadInAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);

        // Act
        Task air = rig.PlayAsync();
        await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        rig.Time.StepWallClock(TimeSpan.FromHours(1));
        rig.Time.Advance(s_gap);
        await rig.Time.AdvanceTimersUntilAsync(air);

        // Assert
        Assert.Equal([s_leadIn, .. Enumerable.Repeat(TimeSpan.Zero, 5), s_leadIn], rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
    }

    /// <summary>
    /// A backward step of the wall clock during a gap at the limit (2 s) does not stop the lead-in from playing again; the sign-off, after its
    /// wait, has it too.
    /// </summary>
    [Fact]
    public async Task AirAsync_WallClockStepsBackwardDuringGapAtLimit_PlaysLeadInAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut, gaps: [0.5, 0.5, 0.5, 2.0, 0.5, 0.5, 0]);
        await rig.WriteAsync(order);
        TimeSpan gapAtLimit = TimeSpan.FromSeconds(2);

        // Act
        Task air = rig.PlayAsync();
        for (int i = 0; i < 3; i++)
        {
            await rig.Time.AdvanceTimerAsync(s_gap);
        }

        await rig.Time.WaitForTimerAsync(gapAtLimit, TestContext.Current.CancellationToken);
        rig.Time.StepWallClock(TimeSpan.FromHours(-1));
        rig.Time.Advance(gapAtLimit);
        await rig.Time.AdvanceTimersUntilAsync(air);

        // Assert
        Assert.Equal(
            [s_leadIn, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, s_leadIn, TimeSpan.Zero, s_leadIn],
            rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
    }

    /// <summary>An idle-gap limit of 0 plays the lead-in before every entry.</summary>
    [Fact]
    public async Task AirAsync_IdleGapLimitOfZero_PlaysLeadInBeforeEveryEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, values => values[PlayoutSettings.IdleGapLimitKey] = "00:00:00");
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(Enumerable.Repeat(s_leadIn, 7), rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
    }

    /// <summary>
    /// When no content unit fits after the ident, and the sign-off neither (17.2 s needed, 15 s left), one programme-level <c>hard_out</c> and
    /// nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_NoContentUnitFitsBeforeIdent_RecordsProgrammeHardOutAndPlaysNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(15));
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut), (record.EntryIndex, record.Kind, record.Outcome, record.Reason));
    }

    /// <summary>
    /// The fit is checked again after the probe passes: with 40 s left before the 8 s of the sign-off, the ident and the first news unit need
    /// 39.7 s with full play limits before the probe and 40.4 s after its 0.7 s, so all content is <c>hard_out</c> and the ident and the
    /// sign-off air.
    /// </summary>
    [Fact]
    public async Task AirAsync_FitLostDuringProbe_LeavesTheContentOutAndSignsOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(48));
        await rig.WriteAsync(order);
        rig.Scripted.Script([ScriptedResult.Played, .. Enumerable.Repeat(ScriptedResult.PlayedAtLimit, 7)]);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(3, rig.Scripted.Plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(rig.Scripted.Plays[0].Path), StringComparison.Ordinal);
        Assert.Equal(
            [(1, AsRunReason.HardOut), (2, AsRunReason.HardOut), (3, AsRunReason.HardOut), (4, AsRunReason.HardOut), (5, AsRunReason.HardOut), (0, null), (6, null)],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700), rig.Records()[0].At);
    }

    /// <summary>
    /// A failed probe is retried every probe interval up to the end of the block (90 s), also at 60 s, when no news unit fits any more; then
    /// one programme-level <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_ProbeFails_RetriesEveryProbeIntervalThenRecordsSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(90));
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Failed, ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal([PlayoutRig.StartAt, PlayoutRig.StartAt + s_probeInterval, PlayoutRig.StartAt.AddSeconds(60)], rig.Scripted.Plays.Select(p => p.StartedAt));
        Assert.Equal([s_probeInterval, s_probeInterval, s_probeInterval], waits);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunReason.SinkUnavailable), (record.Kind, record.Reason));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromSeconds(90), record.At);
    }

    /// <summary>
    /// After a failed entry playout probes before the next unit while some remaining unit fits (the third item, then the sign-off
    /// alone): probes at 20.4, 50.4 and 80.4 s; at the end of the block the remaining entries are <c>skipped</c>, <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_EntryFailsAndProbesFail_SkipsRemainingEntriesWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(90));
        await rig.WriteAsync(order);
        rig.Scripted.Script(
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Failed,
            ScriptedResult.Failed,
            ScriptedResult.Failed,
            ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(
            [TimeSpan.FromMilliseconds(20400), TimeSpan.FromMilliseconds(50400), TimeSpan.FromMilliseconds(80400)],
            rig.Scripted.Plays.Skip(6).Select(p => p.StartedAt - PlayoutRig.StartAt));
        Assert.All(rig.Scripted.Plays.Skip(6), p => Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(p.Path), StringComparison.Ordinal));
        Assert.Equal([s_gap, s_gap, s_gap, s_gap, s_probeInterval, s_probeInterval, TimeSpan.FromMilliseconds(9600)], waits);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal(7, records.Count);
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[4].Outcome, records[4].Reason));
        Assert.All(records.Skip(5), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.SinkUnavailable), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// After a failed entry, when no remaining unit fits even before a probe, the remaining entry is <c>skipped</c>,
    /// <c>sink_unavailable</c>: the third item hangs from 30.9 s to its limit at 45.9 s; then the sign-off needs 8.7 s with the lead-in, and
    /// 54.5 s is the hard out. One probe follows all the same, and it fails.
    /// </summary>
    [Fact]
    public async Task AirAsync_EntryFailsAndNothingFits_SkipsRemainingEntriesWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(54500));
        await rig.WriteAsync(order);
        rig.Scripted.Script(
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Hang,
            ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(8, rig.Scripted.Plays.Count);
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(45900), rig.Scripted.Plays[6].EndedAt);
        Assert.Equal([s_gap, s_gap, s_gap, s_gap, s_gap, TimeSpan.FromMilliseconds(8600)], waits);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal(
            [(5, AsRunOutcome.Failed, AsRunReason.PlayerFailed), (6, AsRunOutcome.Skipped, AsRunReason.SinkUnavailable)],
            records.Skip(5).Select(r => (r.EntryIndex!.Value, r.Outcome!.Value, r.Reason)));
    }

    /// <summary>
    /// A broken first news unit: every later news unit is <c>skipped</c>, <c>unit_incomplete</c>. The sign-off airs all the same, after a new
    /// probe, in the last minute of the block.
    /// </summary>
    [Fact]
    public async Task AirAsync_FirstNewsEntryFails_SkipsTheLaterNewsAndSignsOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(5, rig.Scripted.Plays.Count);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[1].Outcome, records[1].Reason));
        Assert.All(records.Skip(2).Take(4), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
        Assert.Equal((EntryKind.SignOff, AsRunOutcome.Played, 7), (records[^1].Kind, records[^1].Outcome, records.Count));
        Assert.Equal(s_lateHardOut.AddSeconds(-60), rig.Scripted.Plays[4].StartedAt);
    }

    /// <summary>
    /// With the ident played earlier and the sink lost, the probes fail up to the end of the block, also when nothing fits any more; then the
    /// sign-off is <c>skipped</c> with the content skip's reason, <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdentPlayedAndProbeFails_SkipsSignOffWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromSeconds(60));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(100));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(2, rig.Scripted.Plays.Count);
        Assert.Equal([s_probeInterval, TimeSpan.FromSeconds(10)], waits);
        Assert.All(rig.Records().Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.SinkUnavailable), (r.Outcome, r.Reason)));
        Assert.Equal((EntryKind.SignOff, 7), (rig.Records()[^1].Kind, rig.Records().Count));
    }

    /// <summary>
    /// After a content unit played, a sign-off that does not fit, because the wall clock steps forward in the gap before it, is
    /// <c>skipped</c>, <c>hard_out</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_SignOffDoesNotFitAfterContentPlayed_SkipsSignOffWithHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromSeconds(75),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Attribution, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(4, 2, EntryKind.SignOff, 25, 0),
            ]);
        await rig.WriteAsync(order);

        // Act
        Task air = rig.PlayAsync();
        for (int gap = 0; gap < 3; gap++)
        {
            await rig.Time.AdvanceTimerAsync(s_gap);
        }

        await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        rig.Time.StepWallClock(TimeSpan.FromSeconds(30));
        rig.Time.Advance(s_gap);
        await rig.Time.AdvanceTimersUntilAsync(air);

        // Assert
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped],
            rig.Records().Select(r => r.Outcome));
        Assert.Equal(AsRunReason.HardOut, rig.Records()[4].Reason);
    }

    /// <summary>
    /// A play not ended by its limit (here the date line: no lead-in due, 2 s + 5 s margin) is ended and recorded <c>failed</c>,
    /// <c>player_failed</c>, at the limit; the rest of its unit is <c>skipped</c>, <c>unit_incomplete</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_PlayNotEndedByLimit_RecordsFailedAndSkipsRestOfUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Hang);

        // Act
        await rig.AirAsync();

        // Assert
        ScriptedPlay hung = rig.Scripted.Plays[2];
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(2 + 5)), (hung.LeadIn, hung.EndedAt - hung.StartedAt));
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[1].Outcome, records[1].Reason));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700 + 3700 + 500 + 7000), records[1].At);
        Assert.Equal([AsRunReason.UnitIncomplete, AsRunReason.UnitIncomplete], records.Skip(2).Take(2).Select(r => r.Reason));
    }

    /// <summary>Air waits for <c>start_at</c>: no probe runs before it, and the first entry follows the probe.</summary>
    [Fact]
    public async Task AirAsync_BeforeStartAt_WaitsForStartAtThenProbesAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(15), waits[0]);
        Assert.Equal(PlayoutRig.StartAt, rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700), rig.Scripted.Plays[1].StartedAt);
    }

    /// <summary>
    /// The player tells which block it has: from the wait for the planned start, then as started, and none once playout has stopped.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RunningOrderBeforeItsStart_ShowsTheBlockWaitingThenStartedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.Script(ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        PlayingBlock? waiting = rig.Player.Current;
        rig.Time.Advance(TimeSpan.FromMinutes(15));
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        PlayingBlock? started = rig.Player.Current;
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new PlayingBlock("2026-12-15T0700", HasStarted: false), waiting);
        Assert.Equal(new PlayingBlock("2026-12-15T0700", HasStarted: true), started);
        Assert.Null(rig.Player.Current);
    }

    /// <summary>Air starts at the later of <c>start_at</c> and ready: a probe that fails at the start and passes 30 s later starts the ident at 30.7 s.</summary>
    [Fact]
    public async Task AirAsync_ProbePassesLate_StartsAirWhenReadyAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Played);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(30000 + 700), rig.Scripted.Plays[2].StartedAt);
        Assert.Equal(rig.AudioOf(order.Entries[0]), rig.Scripted.Plays[2].Path);
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>A programme-level record wins over a running order of the same programme: nothing plays, no record is added.</summary>
    [Fact]
    public async Task AirAsync_ProgrammeLevelRecordExists_PlaysNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(AsRunReason.PreparationTimeout, Assert.Single(rig.Records()).Reason);
    }

    /// <summary>
    /// A programme with an <c>ended</c> record for every entry, found before its start: nothing plays, no record is added, playout ends
    /// without the wait for the start.
    /// </summary>
    [Fact]
    public async Task AirAsync_EveryEntryEnded_EndsWithNoWaitAndNoPlayAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(1));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        foreach (RunningOrderEntry entry in order.Entries)
        {
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        }

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Empty(waits);
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>
    /// The start finds a running order that parses but is incomplete (no <c>start_at</c>): it is unreadable, so nothing airs, one
    /// programme-level <c>running_order_unreadable</c> record at the time of the read ends the block, and playout goes on.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_IncompleteRunningOrder_RecordsProgrammeUnreadableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)));
        string path = rig.Paths.RunningOrder(PlayoutRig.ProgrammeId);
        JsonObject json = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        json.Remove("start_at");
        await File.WriteAllTextAsync(path, json.ToJsonString(), TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// The start finds a running-order file that is not JSON: nothing airs, one programme-level <c>running_order_unreadable</c> record ends
    /// the block, and playout goes on.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RunningOrderNotJson_RecordsProgrammeUnreadableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        await rig.WriteUnreadableOrderAsync();

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// A block without a running-order file, with no fill either: nothing airs, and no record says so, because the file can still come and its
    /// preparation records why there is none.
    /// </summary>
    [Fact]
    public async Task AirAsync_NoRunningOrderFile_AirsAndRecordsNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Empty(rig.AllRecords());
    }

    /// <summary>A unit of only a link has no kind: nothing airs, one programme-level <c>running_order_unreadable</c>.</summary>
    [Fact]
    public async Task AirAsync_UnitOfOnlyALink_RecordsProgrammeUnreadableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_lateHardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.SignOff, 3, 0),
            ]));

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt);
    }

    /// <summary>
    /// Two blocks one after the other: each gets its own records, with its planned start in each of them. The first one starts at that time. The
    /// second one, whose running order is there from the beginning, starts a minute early, with no new probe, because the first one has
    /// nothing more to play.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TwoBlocks_AirsEachWithItsOwnRecordsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(10), SetTwoBlocks);
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        RunningOrder order = PlayoutRig.Order(second);
        await rig.WriteAsync(order with { Entries = [.. order.Entries.Take(6)] });
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal([PlayoutRig.StartAt, second.AddSeconds(-60)], [rig.Scripted.Plays[0].StartedAt, rig.Scripted.Plays[7].StartedAt]);
        Assert.Equal(14, rig.Scripted.Plays.Count);
        foreach ((string id, DateTimeOffset startAt, int entries) in new[] { ("2026-12-15T0700", PlayoutRig.StartAt, 6), ("2026-12-15T0800", second, 7) })
        {
            IReadOnlyList<AsRunEntry> records = [.. rig.AllRecords(id).Where(r => r.Event != AsRunEvent.Silence)];
            Assert.Equal(Enumerable.Range(0, 2 * entries).Select(i => i / 2), records.Select(r => r.EntryIndex ?? -1));
            Assert.All(records, r => Assert.Equal(startAt, r.ScheduledAt));
            Assert.All(rig.Records(id), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        }
    }

    /// <summary>
    /// The timetable gives the order of air, not the order in which the running orders come: with that of the later block written first,
    /// playout waits for the earlier one, airs it at its planned start and then the later one, in the last minute of the first.
    /// </summary>
    /// <param name="playoutRuns">Whether playout runs when they are written, and looks after each; else it finds both at its start.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_RunningOrderOfTheLaterBlockComesFirst_AirsInTheOrderOfTheTimetableAsync(bool playoutRuns)
    {
        // Arrange
        TimeSpan toTheStart = TimeSpan.FromMinutes(10);
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(10), SetTwoBlocks);
        if (playoutRuns)
        {
            await rig.Service.StartAsync(TestContext.Current.CancellationToken);
            await rig.Time.WaitForTimerAsync(toTheStart, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });
        if (playoutRuns)
        {
            rig.Control.Signal();
            await rig.Time.WaitForTimerAsync(toTheStart, TestContext.Current.CancellationToken);
        }

        RunningOrder first = PlayoutRig.Order(second);
        await rig.WriteAsync(first with { Entries = [.. first.Entries.SkipLast(1)] });
        if (playoutRuns)
        {
            rig.Control.Signal();
        }
        else
        {
            await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        }

        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([PlayoutRig.StartAt, second.AddMinutes(-1)], [rig.Scripted.Plays[0].StartedAt, rig.Scripted.Plays[7].StartedAt]);
        Assert.Equal(14, rig.Scripted.Plays.Count);
        Assert.True(rig.Records()[^1].At < rig.AllRecords("2026-12-15T0800")[0].At);
        Assert.Equal([6, 7], [rig.Records().Count, rig.Records("2026-12-15T0800").Count]);
    }

    /// <summary>
    /// With nothing to play playout waits for the last minute of the block, then until the block has passed, also at a time between two
    /// milliseconds: a timer that ends in the last millisecond before them would only be set again.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TimeBetweenTwoMilliseconds_WaitsUntilTheBlockHasPassedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(0.4), SetTwoBlocks);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        TimeSpan first = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        rig.Time.Advance(first);
        TimeSpan second = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        rig.Time.Advance(second);
        TimeSpan third = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes((14 * 60) - 1)], [first, second, third]);
    }

    /// <summary>
    /// A block whose running order comes 20 minutes after its planned start airs then, whenever playout looks for it: before the first
    /// look, with no signal, as a start finds it; in the middle of a look, after playout has found no running order and before it waits;
    /// and while it waits.
    /// </summary>
    /// <param name="moment">When the running order is written.</param>
    [Theory]
    [InlineData("before the look")]
    [InlineData("in the look")]
    [InlineData("after the look")]
    public async Task ExecuteAsync_RunningOrderComesLate_AirsTheBlockAsync(string moment)
    {
        // Arrange
        DateTimeOffset now = PlayoutRig.StartAt + TimeSpan.FromMinutes(20);
        TimeSpan toTheLastMinute = TimeSpan.FromMinutes(39);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        order = order with { Entries = [.. order.Entries.SkipLast(1)] };
        using PlayoutRig rig = PlayoutRig.Create(now, SetTwoBlocks);
        if (moment == "before the look")
        {
            await rig.WriteAsync(order);
        }

        using TimerHold? look = moment == "in the look" ? rig.Time.HoldNextTimer(toTheLastMinute) : null;
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        if (moment != "before the look")
        {
            await rig.Time.WaitForTimerAsync(toTheLastMinute, TestContext.Current.CancellationToken);
            await rig.WriteAsync(order);
            rig.Control.Signal();
            look?.Dispose();
        }

        await rig.AdvanceUntilIdleAsync(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(now, rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(7, rig.Scripted.Plays.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A running order that comes when the block has passed is closed at once: one <c>hard_out</c> for the block, and nothing plays.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RunningOrderComesAfterTheEnd_RecordsHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(50), SetTwoBlocks);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(9));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(14) - TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        // Act
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1)));
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunReason.HardOut), (record.Kind, record.Reason));
    }

    /// <summary>
    /// Playout leaves a block alone while its preparation runs, also when its running order is on disk already, and airs it when the
    /// preparation has ended.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PreparationStillRuns_WaitsForItsEndAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.IsPreparing = id => id == PlayoutRig.ProgrammeId;
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes((15 * 60) - 1), TestContext.Current.CancellationToken);
        int before = rig.Scripted.Plays.Count;

        // Act
        rig.IsPreparing = _ => false;
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(8, rig.Scripted.Plays.Count);
    }

    /// <summary>
    /// The preparation ends while playout looks at the block and has just found it at work: the signal of that end is not lost, and the
    /// block airs at once.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PreparationEndsInTheLook_AirsTheBlockAtOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.IsPreparing = _ =>
        {
            rig.IsPreparing = _ => false;
            rig.Control.Signal();
            return true;
        };

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PlayoutRig.StartAt, rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(8, rig.Scripted.Plays.Count);
    }

    /// <summary>
    /// A block passes while playout looks at it: playout looks again and airs the next one, whose running order is there, and does not wait
    /// for the end of that one.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockPassesInTheLook_AirsTheNextOneAsync()
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(second - TimeSpan.FromSeconds(1), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(second));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });
        rig.IsPreparing = _ =>
        {
            rig.IsPreparing = _ => false;
            rig.Time.Advance(TimeSpan.FromSeconds(3));
            return true;
        };

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(AsRunReason.HardOut, Assert.Single(rig.Records()).Reason);
        Assert.Equal(second + TimeSpan.FromSeconds(2), rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(7, rig.Records("2026-12-15T0800").Count(r => r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>
    /// One record of a block cannot be written: the block goes on at once. A phrase whose <c>started</c> record is missing plays, an item whose
    /// <c>ended</c> record is missing has been cut and does not play again. The rest of the running order and the fill air up to the next block,
    /// or to the end of the development run, and the block holds its choices until its end.
    /// </summary>
    /// <param name="isRun">Whether the block is one of a development run.</param>
    /// <param name="record">The record that is missing: the first one of the ident, or the last one of the second item.</param>
    [Theory]
    [InlineData(false, "started")]
    [InlineData(false, "ended")]
    [InlineData(true, "ended")]
    public async Task ExecuteAsync_OneRecordCannotBeWritten_GoesOnWithTheBlockAtOnceAsync(bool isRun, string record)
    {
        // Arrange
        string id = isRun ? "2026-12-15.1" : PlayoutRig.ProgrammeId;
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(second - TimeSpan.FromSeconds(150), SetTwoBlocks);
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(rig.StateRoot, [.. Enumerable.Range(0, 40).Select(i => (9000001L + i, 5))]);
        RunningOrder order = IdentAndItems(id, second, 10, 10, 10);
        await rig.WriteAsync(order);
        await rig.WriteAsync(IdentAndItem("2026-12-15T0800", second, s_lateHardOut, itemSeconds: 10));
        if (isRun)
        {
            await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(id, length: TimeSpan.FromHours(1)));
        }

        bool heldBefore = await rig.Reservations.HasChoicesAsync(id, TestContext.Current.CancellationToken);
        FailRecordsAfter(rig, path => record == "started" ? Path.GetFileName(path).StartsWith(LeadInFilePrefix, StringComparison.Ordinal) : path == rig.AudioOf(order.Entries[2]));
        Func<string, ScriptedResult> play = rig.Scripted.Unscripted;
        bool isFirstFill = true;
        rig.Scripted.Unscripted = path =>
        {
            bool hold = isFirstFill && pairs.Any(p => rig.Paths.AudioFile(p.AudioKey) == path);
            isFirstFill &= !hold;
            return hold ? ScriptedResult.Held : play(path);
        };

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken));
        bool heldInTheFill = await rig.Reservations.HasChoicesAsync(id, TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(isRun ? second : s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith($"Playout of programme {id} failed.", Assert.Single(rig.PlayoutErrors), StringComparison.Ordinal);
        Assert.Equal(
            [(0, AsRunOutcome.Played), (1, AsRunOutcome.Played), (2, record == "ended" ? AsRunOutcome.Interrupted : AsRunOutcome.Played), (3, AsRunOutcome.Played)],
            rig.Records(id).Where(r => r.EntryIndex < 100000).Select(r => (r.EntryIndex!.Value, r.Outcome!.Value)));
        string[] content = [.. rig.AllRecords(id).Where(r => r.Event == AsRunEvent.Started).SelectMany(r => r.RefIds)];
        Assert.Equal(content.Distinct(), content);
        ScriptedPlay[] plays = [.. rig.Scripted.Plays.TakeWhile(p => p.StartedAt < second)];
        Assert.All(plays.Skip(1).Zip(plays), p => Assert.InRange(p.First.StartedAt - p.Second.EndedAt, TimeSpan.Zero, TimeSpan.FromSeconds(10)));
        Assert.True(plays[^1].EndedAt >= second.AddSeconds(-70));
        Assert.Equal((true, true, false), (heldBefore, heldInTheFill, await rig.Reservations.HasChoicesAsync(id, TestContext.Current.CancellationToken)));
        Assert.Null(rig.Control.DevelopmentRun);
    }

    /// <summary>
    /// No record can be written over the end of a block: after the first two tries, which come at once, playout tries once every 30 s, with one
    /// error line for each try, and plays nothing. When the log can be written again, the next block airs.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_NoRecordCanBeWritten_TriesOnceInEachProbeIntervalAsync()
    {
        // Arrange
        const string SecondId = "2026-12-15T0800";
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(second - TimeSpan.FromMinutes(2), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(second));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = SecondId, StartAt = second });
        Directory.CreateDirectory(rig.Paths.AsRun);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        for (int wait = 0; wait < 4; wait++)
        {
            await rig.Time.AdvanceTimerAsync(s_probeInterval);
        }

        await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
        string[] errors = [.. rig.PlayoutErrors];
        Directory.Delete(rig.Paths.AsRun);
        rig.Time.Advance(s_probeInterval);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert: two tries at 07:58:00.7 and one 30, 60 and 90 s later, the last records of the first block at 08:00:00.7, then the second block.
        Assert.Equal(
            [.. Enumerable.Repeat(PlayoutRig.ProgrammeId, 6), SecondId],
            errors.Select(e => e.Split(' ')[3]));
        Assert.Equal(errors, rig.PlayoutErrors);
        Assert.Empty(rig.Records());
        Assert.Equal(7, rig.Records(SecondId).Count(r => r.Outcome == AsRunOutcome.Played));
        Assert.Equal([second.AddMinutes(-2), second.AddMilliseconds(30700)], rig.Scripted.Plays.Take(2).Select(p => p.StartedAt));
        Assert.Equal(8, rig.Scripted.Plays.Count);
    }

    /// <summary>
    /// The records of two items after each other cannot be written. After the second failure playout waits for 30 s when it came less than 30 s
    /// after the first one, else the block goes on at once.
    /// </summary>
    /// <param name="seconds">The length of the second item, which begins with a lead-in of 0.7 s at the first failure, 14.9 s after the start.</param>
    /// <param name="startsAfter">The start of the third item, in milliseconds after that of the block.</param>
    [Theory]
    [InlineData(29.2, 74800)]
    [InlineData(29.3, 44900)]
    public async Task ExecuteAsync_SecondFailure_WaitsWhenItComesSoonAfterTheFirstAsync(double seconds, int startsAfter)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        RunningOrder order = IdentAndItems(PlayoutRig.ProgrammeId, second, 10, seconds, 10);
        await rig.WriteAsync(order);
        FailRecordsAfter(rig, path => path == rig.AudioOf(order.Entries[1]) || path == rig.AudioOf(order.Entries[2]));

        // Act
        await rig.RunUntilIdleAsync(second);

        // Assert
        Assert.Equal(2, rig.PlayoutErrors.Count);
        Assert.Equal(PlayoutRig.StartAt.AddMilliseconds(startsAfter), rig.Scripted.Plays[4].StartedAt);
        Assert.Equal(
            [(0, AsRunOutcome.Played), (1, AsRunOutcome.Interrupted), (2, AsRunOutcome.Interrupted), (3, AsRunOutcome.Played)],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Outcome!.Value)));
    }

    /// <summary>A change ends the wait after a second failure, also one that came while the block was on air: the block goes on at once.</summary>
    /// <param name="onAir">Whether the change comes while the second item is on air; else in the wait.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_ChangeAtASecondFailure_GoesOnAtOnceAsync(bool onAir)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        RunningOrder order = IdentAndItems(PlayoutRig.ProgrammeId, second, 10, 29.2, 10);
        await rig.WriteAsync(order);
        FailRecordsAfter(rig, path =>
        {
            bool isSecond = path == rig.AudioOf(order.Entries[2]);
            if (onAir && isSecond)
            {
                rig.Control.Signal();
            }

            return isSecond || path == rig.AudioOf(order.Entries[1]);
        });

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_gap);
        if (!onAir)
        {
            await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
            rig.Control.Signal();
        }

        await rig.AdvanceUntilIdleAsync(second);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, rig.PlayoutErrors.Count);
        Assert.Equal(PlayoutRig.StartAt.AddMilliseconds(44800), rig.Scripted.Plays[4].StartedAt);
    }

    /// <summary>The host stops while playout waits after a block that failed twice: playout ends without another look.</summary>
    [Fact]
    public async Task StopAsync_AfterABlockThatFailedTwice_EndsPlayoutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        Directory.CreateDirectory(rig.Paths.AsRun);
        int looks = 0;
        rig.IsPreparing = _ =>
        {
            looks++;
            return false;
        };
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
        int before = looks;

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(rig.Service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal((before, 2), (looks, rig.PlayoutErrors.Count));
    }

    /// <summary>
    /// The running order of a development run of one minute cannot be read up to its end: two tries at once, one after 30 s, and the one at the
    /// end ends the run. After the resume the block of the timetable airs.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DevelopmentRunFailsOverItsEnd_EndsTheRunAsync()
    {
        // Arrange
        const string Run = "2026-12-15.1";
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(1)) with { ProgrammeId = Run });
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(Run, length: TimeSpan.FromMinutes(1)));
        using FileStream locked = new(rig.Paths.RunningOrder(Run), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        BroadcastState? resumed = await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(BroadcastState.OnAir, resumed);
        Assert.Equal(Enumerable.Repeat(Run, 4), rig.PlayoutErrors.Select(e => e.Split(' ')[3]));
        Assert.Empty(rig.AllRecords(Run));
        Assert.Equal(PlayoutRig.StartAt.AddMinutes(1), rig.Scripted.Plays[0].StartedAt);
        Assert.Equal(7, rig.Records().Count(r => r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>
    /// The as-run log cannot be read when playout looks for the next block: one error line, and playout does not end. It looks again after the
    /// probe interval, or at a change before that, and airs the next block; the block that has aired does not air again.
    /// </summary>
    /// <param name="changes">Whether a change comes before the interval is over.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_AsRunLogUnreadableInALook_LooksAgainAsync(bool changes)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        RunningOrder order = PlayoutRig.Order(second);
        await rig.WriteAsync(order with { Entries = [.. order.Entries.SkipLast(1)] });
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(second);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });

        // Act
        TimeSpan wait;
        using (new FileStream(rig.Paths.AsRun, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            rig.Control.Signal();
            wait = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        }

        if (changes)
        {
            rig.Control.Signal();
        }
        else
        {
            rig.Time.Advance(wait);
        }

        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_probeInterval, wait);
        Assert.Equal("Look of playout failed (IOException).", Assert.Single(rig.Errors.Messages));
        Assert.Equal(14, rig.Scripted.Plays.Count);
        Assert.Equal([6, 7], new[] { PlayoutRig.ProgrammeId, "2026-12-15T0800" }.Select(id => rig.Records(id).Count(r => r.Outcome == AsRunOutcome.Played)));
    }

    /// <summary>
    /// The host stops while playout waits after a look that failed: playout ends without another look. A cancellation that is not the stop of
    /// the host is such a failure too.
    /// </summary>
    /// <param name="cancelled">Whether the look failed with a cancellation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopAsync_AfterALookThatFailed_EndsPlayoutAsync(bool cancelled)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        int looks = 0;
        rig.IsPreparing = _ =>
        {
            looks++;
            throw cancelled ? new OperationCanceledException() : new NotSupportedException();
        };
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        TimeSpan wait = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((s_probeInterval, 1), (wait, looks));
        Assert.True(rig.Service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(
            cancelled ? "Look of playout failed (OperationCanceledException)." : "Look of playout failed (NotSupportedException).",
            Assert.Single(rig.Errors.Messages));
    }

    /// <summary>A block of a development run that is still in preparation gets no fill: nothing airs before its running order is there.</summary>
    [Fact]
    public async Task ExecuteAsync_DevelopmentRunIsPrepared_AirsNothingAsync()
    {
        // Arrange
        const string Run = "2026-12-15.1";
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddMinutes(1));
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        rig.IsPreparing = id => id == Run;
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(Run));

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Empty(rig.AllRecords(Run));
    }

    /// <summary>
    /// While a development run is on, playout airs nothing but its running order; the block of now airs after the resume, with what is left of
    /// its time.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DevelopmentRun_AirsItBeforeTheBlockOfNowAsync()
    {
        // Arrange
        const string Run = "2026-12-15.1";
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = Run });
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(Run));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        int playsBeforeTheResume = rig.Scripted.Plays.Count;
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((8, 16), (playsBeforeTheResume, rig.Scripted.Plays.Count));
        Assert.Equal([7, 7], [rig.Records(Run).Count, rig.Records().Count]);
        Assert.True(rig.Records(Run)[^1].At <= rig.AllRecords()[0].At);
        Assert.Null(rig.Control.DevelopmentRun);
    }

    /// <summary>
    /// A development run does not start while the broadcast is on, whether playout waits with a block for its start or has none. In a pause
    /// playout lets the block go, and the run can start.
    /// </summary>
    /// <param name="written">Whether the running order of the block is written.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_BlockWaitsForItsStart_LeavesNoRoomForADevelopmentRunAsync(bool written)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(10));
        if (written)
        {
            await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        }

        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken);

        PlayingBlock? waiting = rig.Player.Current;

        // Act
        DevelopmentRun? onAir = await TryStartRunAsync(rig);
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Player.Current is null);
        DevelopmentRun? paused = await TryStartRunAsync(rig);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(written ? new PlayingBlock(PlayoutRig.ProgrammeId, HasStarted: false) : null, waiting);
        Assert.Null(onAir);
        Assert.NotNull(paused);
    }

    /// <summary>
    /// A block that its preparation has skipped is not over: fill can play up to its end, so a development run finds no room. There is none, so
    /// the next block, whose running order is there, starts in the last minute.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockOfNowWasSkipped_TheNextOneFollowsInItsLastMinuteAsync()
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(second - TimeSpan.FromMinutes(10), SetTwoBlocks);
        await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationFailed, TestContext.Current.CancellationToken);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = "2026-12-15T0800", StartAt = second });

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(9), TestContext.Current.CancellationToken);
        PlayingBlock? current = rig.Player.Current;
        DevelopmentRun? started = await TryStartRunAsync(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(9));
        await Eventually.HoldsAsync(() => rig.Player.Cue is not null);
        string? next = rig.Player.Cue?.Order.ProgrammeId;
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(current);
        Assert.Null(started);
        Assert.Equal(second.AddMinutes(-1), rig.Scripted.Plays[0].StartedAt);
        Assert.Equal("2026-12-15T0800", next);
    }

    /// <summary>The start finds the running order of a block that has passed, with no as-run record: one programme-level <c>hard_out</c>.</summary>
    [Fact]
    public async Task ExecuteAsync_BlockHasPassed_RecordsProgrammeHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1)));

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut), (record.Kind, record.Outcome, record.Reason));
    }

    /// <summary>
    /// A running order found after its hard out with the ident and the date line played: every further entry gets <c>hard_out</c>, the
    /// rest of that unit too, because nothing broke it; the earlier records stay, no programme-level record, nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_RunningOrderWithRecordsFoundAfterHardOut_SkipsEachUnrecordedEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await rig.Log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        string[] earlier = await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(earlier, (await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken)).Take(2));
        Assert.Equal(s_afterHardOutWithIdentAndDateLine, rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason)));
    }

    /// <summary>A running order found after its hard out with only a failed ident: every other entry gets <c>ident_unavailable</c>.</summary>
    [Fact]
    public async Task AirAsync_RunningOrderWithFailedIdentFoundAfterHardOut_SkipsEveryOtherEntryWithIdentUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Failed, AsRunReason.PlayerFailed, TestContext.Current.CancellationToken);
        string earlier = Assert.Single(await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken));
        (int? EntryIndex, AsRunOutcome? Outcome, AsRunReason? Reason)[] expected =
        [
            (0, AsRunOutcome.Failed, AsRunReason.PlayerFailed),
            (1, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            (2, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            (3, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            (4, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            (5, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
            (6, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
        ];

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(earlier, (await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken))[0]);
        Assert.Equal(expected, rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// The start finds the running order of a block that has passed with the ident and the date line played: each open entry gets its
    /// record, and nothing plays.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockWithRecordsHasPassed_SkipsEachUnrecordedEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2), SetTwoBlocks);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await rig.Log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        string[] earlier = await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(earlier, (await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken)).Take(2));
        Assert.Equal(s_afterHardOutWithIdentAndDateLine, rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A failed ident entry is tried again after a probe, as an entry of its own, up to the end of the block. When no try plays, every
    /// remaining entry is <c>skipped</c>, <c>ident_unavailable</c>: no synthetic voice airs without the ident.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdentEntryFails_SkipsEveryRemainingEntryWithIdentUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(1));
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(5, rig.Scripted.Plays.Count);
        ILookup<AsRunOutcome?, AsRunEntry> records = rig.Records().OrderBy(r => r.EntryIndex).ToLookup(r => r.Outcome);
        Assert.Equal([(0, AsRunReason.PlayerFailed), (100000, AsRunReason.PlayerFailed)], records[AsRunOutcome.Failed].Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.Equal(
            Enumerable.Range(1, 6).Select(index => (index, (AsRunReason?)AsRunReason.IdentUnavailable)),
            records[AsRunOutcome.Skipped].Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.Equal(8, rig.Records().Count);
    }

    /// <summary>
    /// A stop while the player runs the first news item, where the player returns false instead of throwing, records the item
    /// <c>failed</c>, <c>shutdown</c>, not <c>player_failed</c>, and nothing after it.
    /// </summary>
    [Fact]
    public async Task StopAsync_PlayerReturnsFalseOnStop_RecordsEntryShutdownAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.FalseOnStop);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForBlockedAsync(TestContext.Current.CancellationToken));

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, rig.Scripted.Plays.Count);
        AsRunEntry record = Assert.Single(rig.Records().Skip(3));
        Assert.Equal((3, AsRunOutcome.Failed, AsRunReason.Shutdown), (record.EntryIndex, record.Outcome, record.Reason));
    }

    /// <summary>The air of a programme is one <c>air_programme</c> activity on the director source, tagged with its <c>programme_id</c>.</summary>
    [Fact]
    public async Task AirAsync_OneProgramme_EmitsOneAirProgrammeActivityTaggedWithProgrammeIdAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15T0707";
        List<Activity> stopped = [];
        using ActivityListener listener = new()
        {
            ShouldListenTo = source => source.Name == "labradio.director",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (stopped)
                {
                    stopped.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut) with { ProgrammeId = ProgrammeId });

        // Act
        await rig.AirAsync(ProgrammeId);

        // Assert
        Activity[] mine;
        lock (stopped)
        {
            mine = [.. stopped.Where(a => a.GetTagItem("programme_id") as string == ProgrammeId)];
        }

        Activity air = Assert.Single(mine);
        Assert.Equal("air_programme", air.OperationName);
        Assert.Equal(7, rig.Records(ProgrammeId).Count);
    }

    /// <summary>
    /// The next block is ready: it starts when the last piece of the present one has ended, at most 60 s before its planned start and never
    /// earlier. It has no probe, and a lead-in only after a silence of 2 s or more.
    /// </summary>
    /// <param name="itemSeconds">The length of the last piece; it begins 4.9 s after the start of its block and has a gap of 0.5 s.</param>
    /// <param name="startsAfter">The start of the next block, in milliseconds after that of the first one.</param>
    /// <param name="leadIn">The lead-in of its ident in milliseconds.</param>
    [Theory]
    [InlineData(3564.6, 3570000, 0)]
    [InlineData(3534.7, 3540100, 0)]
    [InlineData(3534.6, 3540000, 0)]
    [InlineData(3534.5, 3540000, 0)]
    [InlineData(2994.6, 3540000, 700)]
    public async Task ExecuteAsync_NextBlockIsReady_StartsAtMost60SecondsEarlyAsync(double itemSeconds, int startsAfter, int leadIn)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await rig.WriteAsync(IdentAndItem(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, second, itemSeconds));
        await rig.WriteAsync(IdentAndItem("2026-12-15T0800", second, s_lateHardOut, itemSeconds: 10));

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal([true, false, false, false, false], rig.Scripted.Plays.Select(p => Path.GetFileName(p.Path).StartsWith(LeadInFilePrefix, StringComparison.Ordinal)));
        ScriptedPlay ident = rig.Scripted.Plays[3];
        Assert.Equal((PlayoutRig.StartAt + TimeSpan.FromMilliseconds(startsAfter), TimeSpan.FromMilliseconds(leadIn)), (ident.StartedAt, ident.LeadIn));
        Assert.All(rig.Records().Concat(rig.Records("2026-12-15T0800")), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// The blocks of a development run follow each other in the same way: the first one starts at its own time, the second one when the last
    /// piece of the first has ended, 30 s early, and the third one 60 s early, because the second has nothing more to play long before that. Only
    /// the first one has a probe.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ThreeBlocksOfADevelopmentRun_StartAtMost60SecondsEarlyAsync()
    {
        // Arrange
        string[] ids = ["2026-12-15.1", "2026-12-15.2", "2026-12-15.3"];
        TimeSpan length = TimeSpan.FromMinutes(10);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddMinutes(-2));
        RunBlock[] blocks = [.. ids.Select((id, i) => new RunBlock(id, PlayoutRig.StartAt + (i * length), PlayoutRig.StartAt + ((i + 1) * length)))];
        foreach (RunBlock block in blocks)
        {
            await rig.WriteAsync(IdentAndItem(block.Id, block.StartAt, block.EndAt, itemSeconds: block == blocks[0] ? 564.6 : 10));
        }

        await PlayoutRig.StartRunAsync(rig.Control, new DevelopmentRun(PlayoutRig.StartAt, Minutes: 10, FeedId: null, blocks));

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal([true, false, false, false, false, false, false], rig.Scripted.Plays.Select(p => Path.GetFileName(p.Path).StartsWith(LeadInFilePrefix, StringComparison.Ordinal)));
        Assert.Equal(
            [TimeSpan.Zero, new TimeSpan(0, 9, 30), new TimeSpan(0, 19, 0)],
            [.. ids.Select((_, i) => rig.Scripted.Plays[i == 0 ? 0 : (2 * i) + 1].StartedAt - PlayoutRig.StartAt)]);
        Assert.All(ids, id => Assert.Equal(2, rig.Records(id).Count(r => r.Outcome == AsRunOutcome.Played)));
        Assert.Null(rig.Control.DevelopmentRun);
    }

    /// <summary>
    /// The next block gets ready in the last minute of the present one, which has nothing left to play: it starts then. One that gets ready
    /// after its planned start begins at that moment.
    /// </summary>
    /// <param name="readyAfter">The time at which it is ready, in seconds after the start of the first block.</param>
    [Theory]
    [InlineData(3570)]
    [InlineData(3610)]
    public async Task ExecuteAsync_NextBlockGetsReadyLate_StartsThenAsync(int readyAfter)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        DateTimeOffset ready = PlayoutRig.StartAt + TimeSpan.FromSeconds(readyAfter);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await rig.WriteAsync(IdentAndItem(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, second, itemSeconds: 10));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(second);
        if (ready > second)
        {
            rig.Time.Advance(second - rig.Time.GetUtcNow());
            await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        }

        // Act
        rig.Time.Advance(ready - rig.Time.GetUtcNow());
        await rig.WriteAsync(IdentAndItem("2026-12-15T0800", second, s_lateHardOut, itemSeconds: 10));
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_lateHardOut);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, rig.Scripted.Plays.Count);
        Assert.Equal(ready, rig.Scripted.Plays[3].StartedAt);
    }

    /// <summary>
    /// Blocks with nothing to play are silent, with no ident. Only the last one says at its end that it is Lab Radio and signs off, once, at
    /// the earliest 60 s before the end, whether it has no running order, was given up, or has a running order of these two alone. With
    /// content it has the ident at its start and the same sign-off.
    /// </summary>
    /// <param name="last">What the last block has.</param>
    /// <param name="starts">The start of each play in the last block, in milliseconds after 21:59; the first one is the probe.</param>
    [Theory]
    [InlineData("no running order", 0, 700, 4400)]
    [InlineData("given up", 0, 700, 4400)]
    [InlineData("ident and sign-off", 0, 700, 4900)]
    [InlineData("content", 0)]
    public async Task ExecuteAsync_NothingToPlay_OnlyTheLastBlockSignsOffAsync(string last, params int[] starts)
    {
        // Arrange
        const string LastId = "2026-12-15T0800";
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        DateTimeOffset closing = s_lateHardOut - TimeSpan.FromSeconds(60);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio. That is the end of today's programme.");
        if (last == "given up")
        {
            await rig.Log.RecordProgrammeSkipAsync(LastId, second, AsRunReason.PreparationFailed, TestContext.Current.CancellationToken);
        }
        else if (last != "no running order")
        {
            RunningOrderEntry[] content = last == "content" ? [PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5)] : [];
            await rig.WriteAsync(new RunningOrder(LastId, second, s_lateHardOut, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), .. content, PlayoutRig.Entry(2, 2, EntryKind.SignOff, 3, 0)]));
        }

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.All(rig.AllRecords(), r => Assert.Equal(AsRunEvent.Silence, r.Event));
        Assert.Equal(starts.Select(ms => closing + TimeSpan.FromMilliseconds(ms)), rig.Scripted.Plays.Where(p => p.StartedAt >= closing).Select(p => p.StartedAt));
        EntryKind[] expected = last == "content" ? [EntryKind.Ident, EntryKind.NewsItem, EntryKind.SignOff] : [EntryKind.Ident, EntryKind.SignOff];
        AsRunEntry[] records = [.. rig.Records(LastId).Where(r => r.Kind != EntryKind.Programme)];
        Assert.Equal(expected, records.Select(r => r.Kind));
        Assert.All(records, r => Assert.Equal((AsRunOutcome.Played, false), (r.Outcome, r.Fill)));
        Assert.Equal(expected.Length + 1, rig.Scripted.Plays.Count);
    }

    /// <summary>The timetable has changed and the block is no longer the last one: the sign-off in its running order does not air.</summary>
    [Fact]
    public async Task ExecuteAsync_SignOffInABlockThatIsNotTheLast_DoesNotAirAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1)));

        // Act
        await rig.RunUntilIdleAsync(PlayoutRig.StartAt + TimeSpan.FromHours(1));

        // Assert
        Assert.Equal(7, rig.Scripted.Plays.Count);
        AsRunEntry signOff = rig.Records()[^1];
        Assert.Equal((6, AsRunOutcome.Skipped, AsRunReason.HardOut), (signOff.EntryIndex, signOff.Outcome, signOff.Reason));
    }

    /// <summary>
    /// The last block has content up to its end: what would leave no time for the sign-off does not play, and the sign-off airs, with its
    /// margin, before the end.
    /// </summary>
    /// <param name="secondsLeft">The time at the start of playout; the probe, the ident and the item take 15.4 s with their gaps, the sign-off at most 8 s.</param>
    /// <param name="itemPlays">Whether the second item, 15.5 s with its margin and gap, still fits.</param>
    [Theory]
    [InlineData(38.9, true)]
    [InlineData(38.8, false)]
    public async Task ExecuteAsync_LittleTimeInTheLastBlock_KeepsTheTimeOfTheSignOffAsync(double secondsLeft, bool itemPlays)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_lateHardOut - TimeSpan.FromSeconds(secondsLeft), SetTwoBlocks);
        await rig.WriteAsync(new RunningOrder(
            "2026-12-15T0800",
            PlayoutRig.StartAt + TimeSpan.FromHours(1),
            s_lateHardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(3, 3, EntryKind.SignOff, 3, 0),
            ]));

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal(
            [(0, null), (1, null), (2, itemPlays ? null : AsRunReason.HardOut), (3, null)],
            rig.Records("2026-12-15T0800").Select(r => (r.EntryIndex!.Value, r.Reason)));
    }

    /// <summary>
    /// The ident has no recording: no synthetic voice airs, the sign-off neither. The episode or the story airs without its link and the
    /// Japanese clips of the pairs one at a time without theirs, then a clip of the pool, also without its link; everything else, and a
    /// recording that is too long, gets its reason.
    /// </summary>
    /// <param name="recording">The kind of the recordings of a unit of their own.</param>
    [Theory]
    [InlineData(EntryKind.Episode)]
    [InlineData(EntryKind.Story)]
    public async Task ExecuteAsync_IdentHasNoRecording_AirsNoSyntheticVoiceAsync(EntryKind recording)
    {
        // Arrange
        DateTimeOffset end = PlayoutRig.StartAt + TimeSpan.FromMinutes(10);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, values => PlayoutRig.SetBlocks(values, "07:10", "07:00"));
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio. That is the end of today's programme.");
        await StateSeed.PhraseAsync(rig.StateRoot, "Now, one sentence in Japanese.");
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            end,
            [
                PlayoutRig.Entry(0, 0, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(1, 0, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(4, 1, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(5, 1, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(6, 1, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(7, 2, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(8, 2, recording, 60, 0.5),
                PlayoutRig.Entry(9, 3, recording, 1200, 0.5),
                PlayoutRig.Entry(10, 4, EntryKind.SignOff, 3, 0),
            ]));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(end);
        rig.Time.Advance(end - rig.Time.GetUtcNow());
        await rig.AdvanceUntilIdleAsync(PlayoutRig.StartAt.AddDays(1));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        int[] played = [3, 5, 8, 100000];
        Assert.Equal(played, rig.Records().Where(r => r.Outcome == AsRunOutcome.Played).Select(r => r.EntryIndex!.Value));
        Assert.Equal(5, rig.Scripted.Plays.Count);
        Assert.Equal([.. Enumerable.Range(0, 11), 100000], rig.Records().Select(r => r.EntryIndex!.Value).Order());
        Assert.All(rig.Records().Where(r => !played.Contains(r.EntryIndex!.Value)), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.IdentUnavailable), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// The player fails the ident twice and plays it at the third try. Before each new try one recording of a human airs. Once it has played
    /// the news comes next, then the rest, and the links air again.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_IdentPlaysAtTheThirdTry_TheNewsFollowsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
        await StateSeed.PhraseAsync(rig.StateRoot, "Now, one sentence in Japanese.");
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromHours(1),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(3, 2, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(4, 2, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(5, 2, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(6, 2, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(7, 3, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(8, 3, EntryKind.Episode, 60, 0.5),
            ]));
        rig.Scripted.Script(
            ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Played, ScriptedResult.Played);

        // Act
        await rig.RunUntilIdleAsync(PlayoutRig.StartAt + TimeSpan.FromHours(1));

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Failed, AsRunReason.PlayerFailed),
                (3, AsRunOutcome.Played, null),
                (2, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (4, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (100000, AsRunOutcome.Failed, AsRunReason.PlayerFailed),
                (5, AsRunOutcome.Played, null),
                (6, AsRunOutcome.Skipped, AsRunReason.IdentUnavailable),
                (100001, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Played, null),
                (7, AsRunOutcome.Played, null),
                (8, AsRunOutcome.Played, null),
                (100002, AsRunOutcome.Played, null),
                (100003, AsRunOutcome.Played, null),
            ],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Outcome!.Value, r.Reason)));
        Assert.Equal(
            [(EntryKind.Ident, false), (EntryKind.Ident, false), (EntryKind.Link, true), (EntryKind.PairJapanese, true)],
            rig.Records().Where(r => r.EntryIndex >= 100000).Select(r => (r.Kind, r.Fill)));
    }

    /// <summary>
    /// The running order has no ident and nothing but news, and the recording never comes: nothing airs, and each entry says that the ident
    /// was the cause, not one record for the block.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_OnlyNewsAndNoRecordingOfTheIdent_RecordsEachEntryIdentUnavailableAsync()
    {
        // Arrange
        DateTimeOffset end = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(end.AddMinutes(-3), SetTwoBlocks);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            end,
            [PlayoutRig.Entry(0, 0, EntryKind.DateLine, 2, 0.5), PlayoutRig.Entry(1, 0, EntryKind.NewsItem, 10, 0.5)]));

        // Act
        await rig.RunUntilIdleAsync(end);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([(0, AsRunReason.IdentUnavailable), (1, AsRunReason.IdentUnavailable)], rig.Records().Select(r => (r.EntryIndex ?? -1, r.Reason!.Value)));
    }

    /// <summary>
    /// The running order has no ident and nothing but news: playout is silent and looks for the recording every 30 s. When it is there, the
    /// ident airs from the fill order, and the news follows.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RecordingOfTheIdentComesLater_TheNewsFollowsItAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromHours(1),
            [PlayoutRig.Entry(0, 0, EntryKind.DateLine, 2, 0.5), PlayoutRig.Entry(1, 0, EntryKind.NewsItem, 10, 0.5)]));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_probeInterval);
        await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);

        // Act
        int before = rig.Scripted.Plays.Count;
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio calling, read by Kokoro, a synthetic voice.");
        rig.Time.Advance(s_probeInterval);
        await rig.AdvanceUntilIdleAsync(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, before);
        Assert.Equal([(100000, EntryKind.Ident), (0, EntryKind.DateLine), (1, EntryKind.NewsItem)], rig.Records().Select(r => (r.EntryIndex!.Value, r.Kind)));
        Assert.All(rig.Records(), r => Assert.Equal((AsRunOutcome.Played, false), (r.Outcome, r.Fill)));
        Assert.Equal(PlayoutRig.StartAt + (2 * s_probeInterval), rig.Scripted.Plays[0].StartedAt);
    }

    /// <summary>
    /// The sink is gone from the start of a block: playout probes it every 30 s, also when no unit fits any more, and goes on with the units
    /// that still fit, then with fill. The next block starts on time.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SinkComesBackInTheBlock_AirsWhatFitsThenFillAsync()
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            second,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.Episode, 1200, 0.5),
            ]));
        await rig.WriteAsync(IdentAndItem("2026-12-15T0800", second, s_lateHardOut, itemSeconds: 10));
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Failed, 100)]);

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal(Enumerable.Range(0, 101).Select(n => PlayoutRig.StartAt + (n * s_probeInterval)), rig.Scripted.Plays.Take(101).Select(p => p.StartedAt));
        Assert.Equal(
            [(0, null), (1, null), (2, AsRunReason.HardOut), (100000, null)],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.Equal(second - TimeSpan.FromSeconds(60), rig.Scripted.Plays[104].StartedAt);
        Assert.All(rig.Records("2026-12-15T0800"), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// The sink is gone over the end of a block: the probes go on into the next one, which starts when the sink is back. The first block gets
    /// one record for the block, or, when its ident had played, one for each entry that was left.
    /// </summary>
    /// <param name="begun">Whether the ident of the first block has played.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_SinkGoneOverTheEndOfABlock_ProbesOnInTheNextAsync(bool begun)
    {
        // Arrange
        DateTimeOffset second = PlayoutRig.StartAt + TimeSpan.FromHours(1);
        using PlayoutRig rig = PlayoutRig.Create(second - TimeSpan.FromMinutes(5), SetTwoBlocks);
        await rig.WriteAsync(IdentAndItem(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, second, itemSeconds: 10));
        await rig.WriteAsync(IdentAndItem("2026-12-15T0800", second, s_lateHardOut, itemSeconds: 10));
        rig.Scripted.Script([.. begun ? [ScriptedResult.Played, ScriptedResult.Played] : Array.Empty<ScriptedResult>(), .. Enumerable.Repeat(ScriptedResult.Failed, 20)]);

        // Act
        await rig.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal(
            begun
                ? [(0, AsRunOutcome.Played, null), (1, AsRunOutcome.Failed, AsRunReason.PlayerFailed)]
                : [(null, AsRunOutcome.Skipped, AsRunReason.SinkUnavailable)],
            rig.Records().Select(r => (r.EntryIndex, r.Outcome!.Value, r.Reason)));
        ScriptedPlay[] afterwards = [.. rig.Scripted.Plays.Where(p => p.StartedAt >= second)];
        Assert.Equal(second, afterwards[0].StartedAt);
        Assert.All(afterwards.SkipLast(3), p => Assert.Equal(ScriptedResult.Failed, p.Result));
        Assert.Equal([(0, AsRunOutcome.Played), (1, AsRunOutcome.Played)], rig.Records("2026-12-15T0800").Select(r => (r.EntryIndex!.Value, r.Outcome!.Value)));
    }

    /// <summary>A running order of the ident, 3 s, and one news item, each with a gap of 0.5 s.</summary>
    private static RunningOrder IdentAndItem(string id, DateTimeOffset startAt, DateTimeOffset end, double itemSeconds) =>
        new(id, startAt, end, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, itemSeconds, 0.5)]);

    /// <summary>A running order from 07:00 of the ident, 3 s, and news items, each one a unit and with a gap of 0.5 s.</summary>
    private static RunningOrder IdentAndItems(string id, DateTimeOffset end, params double[] seconds) =>
        new(id, PlayoutRig.StartAt, end, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), .. seconds.Select((s, i) => PlayoutRig.Entry(i + 1, i + 1, EntryKind.NewsItem, s, 0.5))]);

    /// <summary>Lets no record be written from the start of a play on, until playout looks for a block again.</summary>
    /// <param name="rig">The rig; its log is there from now on.</param>
    /// <param name="isIt">Whether it is such a play, by its audio file.</param>
    private static void FailRecordsAfter(PlayoutRig rig, Func<string, bool> isIt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.AsRun)!);
        File.WriteAllBytes(rig.Paths.AsRun, []);
        rig.Scripted.Unscripted = path =>
        {
            if (isIt(path))
            {
                File.SetAttributes(rig.Paths.AsRun, FileAttributes.ReadOnly);
            }

            return ScriptedResult.Played;
        };
        rig.IsPreparing = _ =>
        {
            File.SetAttributes(rig.Paths.AsRun, FileAttributes.Normal);
            return false;
        };
    }

    /// <summary>A timetable with a block from 07:00 to 08:00 and one from then to 22:00.</summary>
    private static void SetTwoBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00");

    private static void AssertUnreadable(PlayoutRig rig, DateTimeOffset readAt)
    {
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal(
            (EntryKind.Programme, null, AsRunOutcome.Skipped, AsRunReason.RunningOrderUnreadable, readAt),
            (record.Kind, record.EntryIndex, record.Outcome, record.Reason, record.ScheduledAt));
        Assert.Contains(PlayoutRig.ProgrammeId, rig.Index.TerminalProgrammes().Keys);
        Assert.Contains(rig.Warnings.Messages, m => m.StartsWith("The running order is unreadable; nothing of it airs.", StringComparison.Ordinal));
    }

    private static Task<DevelopmentRun?> TryStartRunAsync(PlayoutRig rig) =>
        rig.Control.TryStartRunAsync(() => Task.FromResult(PlayoutRig.Run("2026-12-15.1")), TestContext.Current.CancellationToken);
}
