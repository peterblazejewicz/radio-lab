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
    /// with the volume 10^(−6/20); one <c>ended</c> <c>played</c> record per entry; each <c>gap_after</c> waited.
    /// </summary>
    [Fact]
    [Skill("play_programme", typeof(PlayoutService))]
    public async Task AirAsync_ReadySink_PlaysLeadInThenEachUnitWholeWithGainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut, gainDb: -6);
        await rig.WriteAsync(order);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(8, plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal((0.7, TimeSpan.Zero, PlayoutRig.StartAt), (plays[0].Seconds, plays[0].LeadIn, plays[0].StartedAt));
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

    /// <summary>A unit that cannot end by the hard out (46.4 s needed, 46 s left) is skipped <c>hard_out</c>; the sign-off still plays.</summary>
    [Fact]
    public async Task AirAsync_UnitThatCannotEndByHardOut_SkipsItsEntriesWithHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(46));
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
    /// skipped, and so is every later news unit, although one alone (16.2 s) would fit.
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
        Assert.Empty(rig.Scripted.Plays);
        Assert.All(rig.Records().Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason)));
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>
    /// The lead-in is played again after an idle gap at the limit (2 s, equal included), planned gaps included, and not after a gap
    /// below it (1.9 s); every gap is waited.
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
            [s_leadIn, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, s_leadIn, TimeSpan.Zero, TimeSpan.Zero],
            rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
        Assert.Equal([s_gap, s_gap, s_gap, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1900), s_gap], waits);
    }

    /// <summary>A forward step of the wall clock during a gap below the limit does not make the lead-in due: the gap is elapsed time.</summary>
    [Fact]
    public async Task AirAsync_WallClockStepsForwardDuringGap_PlaysNoLeadInAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);

        // Act
        Task air = rig.Service.AirAsync(PlayoutRig.ProgrammeId, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        rig.Time.StepWallClock(TimeSpan.FromHours(1));
        rig.Time.Advance(s_gap);
        await rig.Time.AdvanceTimersUntilAsync(air);

        // Assert
        Assert.Equal([s_leadIn, .. Enumerable.Repeat(TimeSpan.Zero, 6)], rig.Scripted.Plays.Skip(1).Select(p => p.LeadIn));
    }

    /// <summary>A backward step of the wall clock during a gap at the limit (2 s) does not stop the lead-in from playing again.</summary>
    [Fact]
    public async Task AirAsync_WallClockStepsBackwardDuringGapAtLimit_PlaysLeadInAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut, gaps: [0.5, 0.5, 0.5, 2.0, 0.5, 0.5, 0]);
        await rig.WriteAsync(order);
        TimeSpan gapAtLimit = TimeSpan.FromSeconds(2);

        // Act
        Task air = rig.Service.AirAsync(PlayoutRig.ProgrammeId, TestContext.Current.CancellationToken);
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
            [s_leadIn, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, s_leadIn, TimeSpan.Zero, TimeSpan.Zero],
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

    /// <summary>When no content unit fits before the ident (39.7 s needed, 30 s left), one
    /// programme-level <c>hard_out</c> and nothing plays.</summary>
    [Fact]
    public async Task AirAsync_NoContentUnitFitsBeforeIdent_RecordsProgrammeHardOutAndPlaysNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(30));
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut), (record.EntryIndex, record.Kind, record.Outcome, record.Reason));
    }

    /// <summary>
    /// The fit is checked again after the probe passes: with 40 s left, the ident and the first news unit need 39.7 s with full play
    /// limits before the probe and 40.4 s after its 0.7 s, so one programme-level <c>hard_out</c> and the probe is the only play.
    /// </summary>
    [Fact]
    public async Task AirAsync_FitLostDuringProbe_RecordsProgrammeHardOutAndPlaysOnlyProbeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(40));
        await rig.WriteAsync(order);
        rig.Scripted.Script([ScriptedResult.Played, .. Enumerable.Repeat(ScriptedResult.PlayedAtLimit, 7)]);

        // Act
        await rig.AirAsync();

        // Assert
        ScriptedPlay probe = Assert.Single(rig.Scripted.Plays);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(probe.Path), StringComparison.Ordinal);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunReason.HardOut), (record.Kind, record.Reason));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700), record.At);
    }

    /// <summary>
    /// A failed probe is retried every probe interval while the ident and the first news unit fit (90 s): probes at 0 and
    /// 30 s; at 60 s nothing fits, so one programme-level <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_ProbeFails_RetriesEveryProbeIntervalThenRecordsSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(90));
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal([PlayoutRig.StartAt, PlayoutRig.StartAt + s_probeInterval], rig.Scripted.Plays.Select(p => p.StartedAt));
        Assert.Equal([s_probeInterval, s_probeInterval], waits);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunReason.SinkUnavailable), (record.Kind, record.Reason));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromSeconds(60), record.At);
    }

    /// <summary>
    /// After a failed entry playout probes before the next unit while some remaining unit fits (the third item, then the sign-off
    /// alone): probes at 20.4, 50.4 and 80.4 s; then nothing fits and the remaining entries are <c>skipped</c>, <c>sink_unavailable</c>.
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
        Assert.Equal([s_gap, s_gap, s_gap, s_gap, s_probeInterval, s_probeInterval, s_probeInterval], waits);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal(7, records.Count);
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[4].Outcome, records[4].Reason));
        Assert.All(records.Skip(5), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.SinkUnavailable), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// After a failed entry, when no remaining unit fits even before a probe, the remaining entries are <c>skipped</c>,
    /// <c>sink_unavailable</c>: the second item hangs from 20.4 s to its limit at 35.4 s; then the third item needs 16.2 s and
    /// the sign-off 8.7 s, both with the lead-in, and 43 s is the hard out. No probe follows.
    /// </summary>
    [Fact]
    public async Task AirAsync_EntryFailsAndNothingFits_SkipsRemainingEntriesWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(43));
        await rig.WriteAsync(order);
        rig.Scripted.Script(
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Played,
            ScriptedResult.Hang);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Equal(6, rig.Scripted.Plays.Count);
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(35400), rig.Scripted.Plays[^1].EndedAt);
        Assert.Equal([s_gap, s_gap, s_gap, s_gap], waits);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[4].Outcome, records[4].Reason));
        Assert.Equal([5, 6], records.Skip(5).Select(r => r.EntryIndex ?? -1));
        Assert.All(records.Skip(5), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.SinkUnavailable), (r.Outcome, r.Reason)));
    }

    /// <summary>A broken first news unit: the sign-off is <c>skipped</c> with the content skip's reason, <c>unit_incomplete</c>; no probe follows.</summary>
    [Fact]
    public async Task AirAsync_FirstNewsEntryFails_SkipsSignOffWithUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(3, rig.Scripted.Plays.Count);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[1].Outcome, records[1].Reason));
        Assert.All(records.Skip(2), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
        Assert.Equal((EntryKind.SignOff, 7), (records[^1].Kind, records.Count));
    }

    /// <summary>
    /// With the ident played earlier and the sink lost, the probe fails while the first news unit still fits; then the sign-off is
    /// <c>skipped</c> with the content skip's reason, <c>sink_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdentPlayedAndProbeFails_SkipsSignOffWithSinkUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromSeconds(60));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(100));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        rig.Scripted.Script(ScriptedResult.Failed);

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync();

        // Assert
        Assert.Single(rig.Scripted.Plays);
        Assert.Equal([s_probeInterval], waits);
        Assert.All(rig.Records().Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.SinkUnavailable), (r.Outcome, r.Reason)));
        Assert.Equal((EntryKind.SignOff, 7), (rig.Records()[^1].Kind, rig.Records().Count));
    }

    /// <summary>After a content unit played, a sign-off that does not fit (50.4 s needed, 45 s left) is <c>skipped</c>, <c>hard_out</c>.</summary>
    [Fact]
    public async Task AirAsync_SignOffDoesNotFitAfterContentPlayed_SkipsSignOffWithHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromSeconds(45),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Attribution, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(4, 2, EntryKind.SignOff, 25, 0),
            ]);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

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
    /// Air holds the gate as <c>waiting_to_air</c> from its start until <c>start_at</c>, then as <c>airing</c>, which it keeps
    /// to the end of the programme (playout's loop releases the gate after air).
    /// </summary>
    [Fact]
    public async Task AirAsync_BeforeStartAt_HoldsWaitingToAirThenAiringAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        Task air = rig.Service.AirAsync(PlayoutRig.ProgrammeId, TestContext.Current.CancellationToken);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        ProgrammeGateHolder? waiting = rig.Gate.Current;
        rig.Time.Advance(TimeSpan.FromMinutes(15));
        await rig.Time.AdvanceTimersUntilAsync(air);
        ProgrammeGateHolder? airing = rig.Gate.Current;

        // Assert
        Assert.Equal(new ProgrammeGateHolder(PlayoutRig.ProgrammeId, ProgrammePhase.WaitingToAir), waiting);
        Assert.Equal(new ProgrammeGateHolder(PlayoutRig.ProgrammeId, ProgrammePhase.Airing), airing);
        Assert.Equal(PlayoutRig.StartAt, rig.Scripted.Plays[0].StartedAt);
    }

    /// <summary>A programme adopted at start-up holds the gate as <c>waiting_to_air</c> while playout waits for its <c>start_at</c>.</summary>
    [Fact]
    public async Task StartAsync_AdoptedRunningOrderBeforeStartAt_HoldsWaitingToAirAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt - TimeSpan.FromMinutes(15));
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        ProgrammeGateHolder? holder = rig.Gate.Current;
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new ProgrammeGateHolder(PlayoutRig.ProgrammeId, ProgrammePhase.WaitingToAir), holder);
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
    /// without the wait for the start, and the programme never holds the gate.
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
        Assert.Null(rig.Gate.Current);
    }

    /// <summary>
    /// The start-up scan finds a running order that parses but is incomplete (no <c>start_at</c>): it is unreadable, so nothing airs,
    /// one programme-level <c>running_order_unreadable</c> record at the time of the read ends the programme, and the gate is free.
    /// </summary>
    [Fact]
    public async Task StartAsync_IncompleteRunningOrder_RecordsProgrammeUnreadableAndFreesTheGateAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(15)));
        string path = rig.Paths.RunningOrder(PlayoutRig.ProgrammeId);
        JsonObject json = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        json.Remove("start_at");
        await File.WriteAllTextAsync(path, json.ToJsonString(), TestContext.Current.CancellationToken);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// The start-up scan finds a running-order file that is not JSON: nothing airs, one programme-level <c>running_order_unreadable</c>
    /// record ends the programme, and the gate is free.
    /// </summary>
    [Fact]
    public async Task StartAsync_RunningOrderNotJson_RecordsProgrammeUnreadableAndFreesTheGateAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        await rig.WriteUnreadableOrderAsync();

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
    }

    /// <summary>A programme handed to playout whose running-order file is gone: nothing airs, one programme-level <c>running_order_unreadable</c>.</summary>
    [Fact]
    public async Task AirAsync_NoRunningOrderFile_RecordsProgrammeUnreadableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AssertUnreadable(rig, PlayoutRig.StartAt);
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

    /// <summary>With no running order to adopt, the programme gate is free as soon as playout has started, with no wait.</summary>
    [Fact]
    public async Task StartAsync_NoRunningOrder_GateIsFreeWhenStartReturnsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        bool taken = rig.Gate.TryTake();
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(taken);
    }

    /// <summary>The start-up scan finds a running order after its hard out with no as-run record: one programme-level <c>hard_out</c>.</summary>
    [Fact]
    public async Task StartAsync_RunningOrderFoundAfterHardOut_RecordsProgrammeHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1)));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Records().Count > 0);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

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
    /// The start-up scan finds a running order after its hard out with the ident and the date line played: the same records as on
    /// the channel path, nothing plays, and the programme gate is free when the scan ends.
    /// </summary>
    [Fact]
    public async Task StartAsync_RunningOrderWithRecordsFoundAfterHardOut_SkipsEachUnrecordedEntryAndFreesTheGateAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await rig.Log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        string[] earlier = await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(earlier, (await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken)).Take(2));
        Assert.Equal(s_afterHardOutWithIdentAndDateLine, rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason)));
    }

    /// <summary>A failed ident entry gives every remaining entry <c>skipped</c>, <c>ident_unavailable</c>: nothing airs without the ident.</summary>
    [Fact]
    public async Task AirAsync_IdentEntryFails_SkipsEveryRemainingEntryWithIdentUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(2, rig.Scripted.Plays.Count);
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[0].Outcome, records[0].Reason));
        Assert.Equal(7, records.Count);
        Assert.All(records.Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.IdentUnavailable), (r.Outcome, r.Reason)));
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
        const string ProgrammeId = "2026-12-15.7";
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

    private static void AssertUnreadable(PlayoutRig rig, DateTimeOffset readAt)
    {
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal(
            (EntryKind.Programme, null, AsRunOutcome.Skipped, AsRunReason.RunningOrderUnreadable, readAt),
            (record.Kind, record.EntryIndex, record.Outcome, record.Reason, record.ScheduledAt));
        Assert.Contains(PlayoutRig.ProgrammeId, rig.Reader.TerminalProgrammes().Keys);
    }
}
