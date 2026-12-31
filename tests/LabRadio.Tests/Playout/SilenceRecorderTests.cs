// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Tests for the records of the silences: what counts as one, where it starts and ends, to which block it belongs and which reason it has.
/// The blocks of a day start at 07:00, 08:00 and 09:00 UTC, the last one ends at 22:00. A test calls the recorder as playout does, and the
/// player moves the clock by the length of each entry.
/// </summary>
public sealed class SilenceRecorderTests
{
    private const string EarlierRunId = "2026-12-15.1";
    private const string RunId = "2026-12-15.2";
    private const string SecondRunId = "2026-12-15.3";
    private static readonly TimeSpan s_touchInterval = TimeSpan.FromSeconds(10);

    /// <summary>A gap of ten seconds between two sounds is no silence; a longer one is.</summary>
    /// <param name="milliseconds">The length of the gap.</param>
    /// <param name="expected">The records.</param>
    [Theory]
    [InlineData(500)]
    [InlineData(10_000)]
    [InlineData(10_001, "2026-12-15T0700 from 15T07:00:03 for 10.001 s: nothing_fits")]
    public async Task AirAsync_GapBetweenTwoSounds_RecordsOneOfMoreThanTenSecondsAsync(int milliseconds, params string[] expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 3);
        rig.Time.Advance(TimeSpan.FromMilliseconds(milliseconds));

        // Act
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(expected, Silences(rig));
    }

    /// <summary>
    /// The record has no entry index, no outcome, the start of the silence and its length. After an entry that ended in the time of the next
    /// block it belongs to that block, whose planned start it has.
    /// </summary>
    [Fact]
    [Skill("record_silence", typeof(SilenceRecorder))]
    public async Task AirAsync_SilenceEnds_WritesTheRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 59, 30));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 35);
        rig.Time.Advance(TimeSpan.FromSeconds(84.5));

        // Act
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(
            """{"programme_id":"2026-12-15T0800","entry_index":null,"event":"silence","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-15T08:00:00+00:00","at":"2026-12-15T08:00:05+00:00","outcome":null,"reason":"nothing_fits","seconds":84.5}""",
            Assert.Single(await File.ReadAllLinesAsync(rig.Paths.AsRun, TestContext.Current.CancellationToken), l => l.Contains("silence", StringComparison.Ordinal)));
    }

    /// <summary>A silence over the change of two blocks is one record, of the block in whose time it starts, and has none before it ends.</summary>
    [Fact]
    public async Task RecordPassedAsync_SilenceOverSeveralBlocks_IsOneRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 50));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);

        // Act
        await LookAsync(rig, recorder, At(8, 0));
        await LookAsync(rig, recorder, At(9, 0));
        IReadOnlyList<string> before = Silences(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(20));
        await AirAsync(rig, recorder);

        // Assert
        Assert.Empty(before);
        Assert.Equal(["2026-12-15T0700 from 15T07:51:00 for 5340 s: nothing_fits"], Silences(rig));
    }

    /// <summary>The reason is the first one that playout gives after the last sound; without one nothing fits.</summary>
    /// <param name="expected">The expected reason on the wire.</param>
    /// <param name="given">What playout gives, in order.</param>
    [Theory]
    [InlineData("nothing_fits")]
    [InlineData("nothing_fits", AsRunReason.NothingFits, AsRunReason.SinkUnavailable)]
    [InlineData("sink_unavailable", AsRunReason.SinkUnavailable, AsRunReason.NothingFits)]
    public async Task NothingPlays_ReasonChangesInTheSilence_KeepsTheFirstAsync(string expected, params AsRunReason[] given)
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);

        // Act
        foreach (AsRunReason reason in given)
        {
            recorder.NothingPlays(reason);
            rig.Time.Advance(TimeSpan.FromMinutes(1));
        }

        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await AirAsync(rig, recorder);

        // Assert
        Assert.EndsWith(": " + expected, Assert.Single(Silences(rig)), StringComparison.Ordinal);
    }

    /// <summary>A reason ends with its silence: at the next sound, and at the end of the broadcast day, also when it was too short for a record.</summary>
    /// <param name="endsWithTheDay">Whether the day ends the first silence; else a sound does.</param>
    /// <param name="expected">The last record.</param>
    [Theory]
    [InlineData(false, "2026-12-15T0900 from 15T21:59:58 for 300 s: nothing_fits")]
    [InlineData(true, "2026-12-16T0700 from 16T07:00:00 for 300 s: nothing_fits")]
    public async Task NothingPlays_NextSilence_DoesNotKeepTheReasonAsync(bool endsWithTheDay, string expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 59, 52), values => PlayoutRig.SetBlocks(values, endsWithTheDay ? "22:00" : "23:00", "07:00", "08:00", "09:00"));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 1);
        recorder.NothingPlays(AsRunReason.SinkUnavailable);

        // Act
        if (endsWithTheDay)
        {
            await LookAsync(rig, recorder, At(22, 0));
            AdvanceTo(rig, At(7, 5, day: 16));
        }
        else
        {
            rig.Time.Advance(TimeSpan.FromSeconds(4));
            await AirAsync(rig, recorder, seconds: 1);
            rig.Time.Advance(TimeSpan.FromMinutes(5));
        }

        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal([expected], Silences(rig));
    }

    /// <summary>
    /// A silence that is a pause from its start, or from its first seconds, has the reason of the pause, whatever comes after it. A pause that
    /// comes into a silence does not change its reason.
    /// </summary>
    /// <param name="pausedAfter">The seconds from the last sound to the pause; negative for one that lets the entry on air end.</param>
    /// <param name="expected">The expected reason on the wire.</param>
    [Theory]
    [InlineData(-30, "paused")]
    [InlineData(9, "paused")]
    [InlineData(10, "sink_unavailable")]
    public async Task AirAsync_PauseInTheSilence_IsTheReasonWhenItCameFirstAsync(int pausedAfter, string expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        TaskCompletionSource<bool> entry = new();
        Task<bool> air = recorder.AirAsync(() => entry.Task);
        rig.Time.Advance(TimeSpan.FromSeconds(-Math.Min(pausedAfter, 0)));
        if (pausedAfter < 0)
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
            rig.Time.Advance(TimeSpan.FromSeconds(-pausedAfter));
        }

        entry.SetResult(true);
        await air.ConfigureAwait(true);

        // Act
        if (pausedAfter >= 0)
        {
            rig.Time.Advance(TimeSpan.FromSeconds(pausedAfter));
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        recorder.NothingPlays(AsRunReason.SinkUnavailable);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await AirAsync(rig, recorder);

        // Assert
        Assert.EndsWith(": " + expected, Assert.Single(Silences(rig)), StringComparison.Ordinal);
    }

    /// <summary>A pause over several days gives one record for each broadcast day, from the last sound or the start of the day to its end or the next sound.</summary>
    [Fact]
    public async Task RecordPassedAsync_PauseOverSeveralDays_IsOneRecordForEachDayAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(20, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        foreach (int day in (int[])[15, 16])
        {
            await LookAsync(rig, recorder, At(22, 0, day: day));
        }

        AdvanceTo(rig, At(9, 0, day: 17));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(
            [
                "2026-12-15T0900 from 15T20:01:00 for 7140 s: paused",
                "2026-12-16T0700 from 16T07:00:00 for 54000 s: paused",
                "2026-12-17T0700 from 17T07:00:00 for 7200 s: paused",
            ],
            Silences(rig));
    }

    /// <summary>
    /// A director that did not run gives one record for each broadcast day of that time, those of the days that have passed at its first look.
    /// A silence that begins after its start has another reason. A much older programme in the log changes nothing.
    /// </summary>
    /// <param name="startHour">The hour of the start, two days later.</param>
    /// <param name="ofTheDay">The record of the day of the start.</param>
    [Theory]
    [InlineData(6, "2026-12-17T0700 from 17T07:00:00 for 10800 s: sink_unavailable")]
    [InlineData(9, "2026-12-17T0700 from 17T07:00:00 for 10800 s: not_running")]
    public async Task RecordPassedAsync_DirectorWasOffForDays_IsOneRecordForEachDayAsync(int startHour, string ofTheDay)
    {
        // Arrange
        using PlayoutRig rig = Create(At(8, 30));
        DateTimeOffset longAgo = At(7, 0).AddDays(-20);
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip("2026-11-25T0700", longAgo, AsRunReason.HardOut, longAgo));
        await AirAsync(rig, Recorder(rig), seconds: 60);
        using PlayoutRig restarted = rig.Restart(At(startHour, 0, day: 17));
        SilenceRecorder recorder = Recorder(restarted);

        // Act
        await recorder.RecordPassedAsync();
        IReadOnlyList<string> atTheStart = Silences(restarted);
        AdvanceTo(restarted, At(9, 30, day: 17));
        recorder.NothingPlays(AsRunReason.SinkUnavailable);
        AdvanceTo(restarted, At(10, 0, day: 17));
        await AirAsync(restarted, recorder);

        // Assert
        string[] passed = ["2026-12-15T0800 from 15T08:31:00 for 48540 s: not_running", "2026-12-16T0700 from 16T07:00:00 for 54000 s: not_running"];
        Assert.Equal(passed, atTheStart);
        Assert.Equal([.. passed, ofTheDay], Silences(restarted));
    }

    /// <summary>
    /// When every whole record is too old to be kept, the days after the last one with a record were silent; how much of that day was is not
    /// known, so it gets none.
    /// </summary>
    [Fact]
    public async Task RecordPassedAsync_LastSoundTooOldToBeKept_RecordsTheDaysAfterItAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 0, day: 4));
        TaskCompletionSource<bool> episode = new();
        Task<bool> air = Recorder(rig).AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(21, 0, 10, day: 4));
        episode.SetResult(true);
        await air.ConfigureAwait(true);
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip("2026-12-04T0900", At(9, 0, day: 4), AsRunReason.HardOut, At(21, 30, day: 4)));
        using PlayoutRig restarted = rig.Restart(At(6, 0, day: 13));

        // Act
        await Recorder(restarted).RecordPassedAsync();

        // Assert
        Assert.Equal(
            [.. Enumerable.Range(5, 8).Select(d => string.Create(CultureInfo.InvariantCulture, $"2026-12-{d:00}T0700 from {d:00}T07:00:00 for 54000 s: not_running"))],
            Silences(restarted));
    }

    /// <summary>With no record at all nothing has aired before, so a silence starts with the first start of the director, at the earliest with the day.</summary>
    /// <param name="startHour">The hour of the start.</param>
    /// <param name="expected">The record.</param>
    [Theory]
    [InlineData(6, "2026-12-15T0700 from 15T07:00:00 for 9000 s: sink_unavailable")]
    [InlineData(9, "2026-12-15T0900 from 15T09:00:00 for 1800 s: sink_unavailable")]
    public async Task AirAsync_FirstStartOfAll_CountsFromTheStartAsync(int startHour, string expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(startHour, 0));
        SilenceRecorder recorder = Recorder(rig);
        await recorder.RecordPassedAsync();
        AdvanceTo(rig, At(9, 10));
        recorder.NothingPlays(AsRunReason.SinkUnavailable);
        AdvanceTo(rig, At(9, 30));

        // Act
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal([expected], Silences(rig));
    }

    /// <summary>
    /// The end of the broadcast day ends a silence that lasts: at a look just before it there is no record. The night has none, and neither a
    /// later look nor a start of the director in the night writes the record again.
    /// </summary>
    /// <param name="isRestarted">Whether the director starts again in the night.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordPassedAsync_EndOfTheDay_EndsTheSilenceOnceAsync(bool isRestarted)
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 59));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 30);

        // Act
        await LookAsync(rig, recorder, At(21, 59, 59));
        IReadOnlyList<string> before = Silences(rig);
        await LookAsync(rig, recorder, At(22, 0));
        AdvanceTo(rig, At(23, 0));
        using PlayoutRig night = rig.Restart(At(23, 0));
        (PlayoutRig next, SilenceRecorder after) = isRestarted ? (night, Recorder(night)) : (rig, recorder);
        await after.RecordPassedAsync();
        AdvanceTo(next, At(7, 0, 10, day: 16));
        await AirAsync(next, after);

        // Assert
        Assert.Empty(before);
        Assert.Equal(["2026-12-15T0900 from 15T21:59:30 for 30 s: nothing_fits"], Silences(rig));
    }

    /// <summary>The broadcast days are local ones: 22:30 UTC is 07:30 of the next day in Asia/Tokyo.</summary>
    [Fact]
    public async Task AirAsync_LocalDayIsNotTheUtcDay_TakesTheBlocksOfTheLocalDayAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(22, 30, day: 14), values =>
        {
            SetBlocks(values);
            values[ProgrammeSettings.TimeZoneKey] = "Asia/Tokyo";
        });
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(["2026-12-15T0700 from 14T22:31:00 for 60 s: nothing_fits"], Silences(rig));
    }

    /// <summary>With an empty timetable and no development run nothing is broadcast, so there is no silence, whatever the pause and a restart are.</summary>
    /// <param name="isPaused">Whether the broadcast is paused.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AirAsync_EmptyTimetable_RecordsNothingAsync(bool isPaused)
    {
        // Arrange
        using PlayoutRig rig = Create(At(8, 0), SetNoBlocks);
        await AirAsync(rig, Recorder(rig), EarlierRunId);
        if (isPaused)
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        using PlayoutRig restarted = rig.Restart(At(12, 0));
        await restarted.Control.StartAsync(TestContext.Current.CancellationToken);
        SilenceRecorder recorder = Recorder(restarted);

        // Act
        await LookAsync(restarted, recorder, At(22, 0));
        await LookAsync(restarted, recorder, At(8, 0, day: 17));
        await AirAsync(restarted, recorder, EarlierRunId);

        // Assert
        Assert.Empty(Silences(rig));
    }

    /// <summary>
    /// A development run with an empty timetable: the wait before its first entry is no silence of its own, a gap after that is one of the
    /// block of the run in whose time it starts, and its end ends a silence. A pause is never the reason, because the run airs in it.
    /// </summary>
    /// <param name="isPaused">Whether the broadcast is paused.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AirAsync_DevelopmentRunWithAnEmptyTimetable_RecordsFromItsFirstEntryAsync(bool isPaused)
    {
        // Arrange
        using PlayoutRig rig = Create(At(9, 0), SetNoBlocks);
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, EarlierRunId);
        AdvanceTo(rig, At(10, 0));
        if (isPaused)
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        await StartRunAsync(rig);

        // Act
        await LookAsync(rig, recorder, At(10, 0, 40));
        await AirAsync(rig, recorder, RunId, seconds: 20);
        IReadOnlyList<string> afterTheFirst = Silences(rig);
        AdvanceTo(rig, At(10, 9));
        await AirAsync(rig, recorder, RunId, seconds: 120);
        await LookAsync(rig, recorder, At(10, 20));

        // Assert
        Assert.Empty(afterTheFirst);
        Assert.Equal(
            ["2026-12-15.2 from 15T10:01:00 for 480 s: nothing_fits", "2026-12-15.3 from 15T10:11:00 for 540 s: nothing_fits"],
            Silences(rig));
    }

    /// <summary>
    /// A first entry of a development run that fails ends the wait before it: the silence starts with that entry, also when more of them fail
    /// and after a restart.
    /// </summary>
    /// <param name="isRestarted">Whether the director starts again after the entry.</param>
    /// <param name="reason">The expected reason on the wire.</param>
    [Theory]
    [InlineData(false, "nothing_fits")]
    [InlineData(true, "not_running")]
    public async Task AirAsync_FirstEntryOfARunFails_RecordsFromThatEntryAsync(bool isRestarted, string reason)
    {
        // Arrange
        using PlayoutRig rig = Create(At(10, 0), SetNoBlocks);
        SilenceRecorder recorder = Recorder(rig);
        await recorder.RecordPassedAsync();
        await StartRunAsync(rig);
        AdvanceTo(rig, At(10, 1));
        await AirAsync(rig, recorder, RunId, result: ScriptedResult.Hang);
        AdvanceTo(rig, At(10, 3));
        await AirAsync(rig, recorder, RunId, result: ScriptedResult.Failed);
        using PlayoutRig restarted = rig.Restart(At(10, 5));
        await restarted.Control.StartAsync(TestContext.Current.CancellationToken);
        AdvanceTo(rig, At(10, 5));

        // Act
        await (isRestarted ? AirAsync(restarted, Recorder(restarted), RunId) : AirAsync(rig, recorder, RunId)).ConfigureAwait(true);

        // Assert
        Assert.Equal([$"2026-12-15.2 from 15T10:01:00 for 240 s: {reason}"], Silences(rig));
    }

    /// <summary>
    /// In a pause of the broadcast the wait before the first sound of a development run is part of the silence of the pause, also when its first
    /// entry fails. What is silent after that belongs to the run until its end, and then to the pause again.
    /// </summary>
    /// <param name="end">The minute at which the run ends: with its last sound, in the silence after it, with its last block or late.</param>
    /// <param name="expected">The records after its last sound.</param>
    [Theory]
    [InlineData(15, "2026-12-15T0900 from 15T10:15:00 for 2700 s: paused")]
    [InlineData(17, "2026-12-15.3 from 15T10:15:00 for 120 s: nothing_fits", "2026-12-15T0900 from 15T10:17:00 for 2580 s: paused")]
    [InlineData(20, "2026-12-15.3 from 15T10:15:00 for 300 s: nothing_fits", "2026-12-15T0900 from 15T10:20:00 for 2400 s: paused")]
    [InlineData(25, "2026-12-15.3 from 15T10:15:00 for 300 s: nothing_fits", "2026-12-15T0900 from 15T10:20:00 for 2400 s: paused")]
    public async Task AirAsync_DevelopmentRunInAPause_DividesTheSilenceOfThePauseAsync(int end, params string[] expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(9, 29));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        AdvanceTo(rig, At(10, 0));
        await StartRunAsync(rig);

        // Act
        await LookAsync(rig, recorder, At(10, 0, 20));
        await AirAsync(rig, recorder, RunId, result: ScriptedResult.Failed);
        await LookAsync(rig, recorder, At(10, 0, 40));
        await AirAsync(rig, recorder, RunId, seconds: 20);
        AdvanceTo(rig, At(10, 14));
        await AirAsync(rig, recorder, SecondRunId, seconds: 60);
        AdvanceTo(rig, At(10, end));
        rig.Control.EndRunBlock(RunId);
        rig.Control.EndRunBlock(SecondRunId);
        await recorder.RecordPassedAsync();
        await LookAsync(rig, recorder, At(11, 0));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(
            [
                "2026-12-15T0900 from 15T09:30:00 for 1840 s: paused",
                "2026-12-15.2 from 15T10:01:00 for 780 s: nothing_fits",
                .. expected,
            ],
            Silences(rig));
    }

    /// <summary>
    /// While an entry is on air the file of it is touched every ten seconds, so a crash or a stop in a long episode starts the silence at the
    /// last touch, and the record that the next start writes for the episode does not move it.
    /// </summary>
    /// <param name="outcome">The outcome of the record that the entry gets later.</param>
    /// <param name="reason">Its reason.</param>
    [Theory]
    [InlineData(AsRunOutcome.Interrupted, null)]
    [InlineData(AsRunOutcome.Failed, AsRunReason.Shutdown)]
    public async Task AirAsync_CrashInALongEpisode_StartsTheSilenceAtTheLastTouchAsync(AsRunOutcome outcome, AsRunReason? reason)
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        RunningOrder order = Order("2026-12-15T0700");
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);
        TaskCompletionSource<bool> episode = new();
        Task<bool> air = recorder.AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 1, 10));
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 1, 20));
        rig.Time.Advance(TimeSpan.FromSeconds(7));

        // Act
        using PlayoutRig restarted = rig.Restart(At(7, 20));
        await restarted.Log.RecordEntryAsync(order, order.Entries[0], outcome, reason, TestContext.Current.CancellationToken);
        await AirAsync(restarted, Recorder(restarted));

        // Assert
        episode.SetResult(true);
        await air.ConfigureAwait(true);
        Assert.Equal(["2026-12-15T0700 from 15T07:01:20 for 1120 s: not_running"], Silences(rig));
    }

    /// <summary>After a crash behind an entry that played the silence starts at the end of that entry, also when an earlier one was touched.</summary>
    [Fact]
    public async Task AirAsync_CrashAfterAPlayedEntry_StartsTheSilenceAtItsEndAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        TaskCompletionSource<bool> episode = new();
        Task<bool> air = recorder.AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 0, 10));
        episode.SetResult(true);
        await air.ConfigureAwait(true);
        await AirAsync(rig, recorder, seconds: 5);
        await AirAsync(rig, recorder, seconds: 5, result: ScriptedResult.Failed);
        using PlayoutRig restarted = rig.Restart(At(7, 1, 15));

        // Act
        await AirAsync(restarted, Recorder(restarted));

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:00:15 for 60 s: not_running"], Silences(rig));
    }

    /// <summary>The silence before a long entry is recorded while the entry is on air, up to its start, so a crash in the entry does not lose it.</summary>
    [Fact]
    public async Task AirAsync_LongEntryAfterASilence_RecordsItWhileTheEntryIsOnAirAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        TaskCompletionSource<bool> episode = new();

        // Act
        Task<bool> air = recorder.AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 2, 10));
        IReadOnlyList<string> onAir = Silences(rig);
        episode.SetResult(true);
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:01:00 for 60 s: nothing_fits"], onAir);
        Assert.Equal(onAir, Silences(rig));
    }

    /// <summary>An entry that fails at once makes no sound: the silence goes on over it and is one record.</summary>
    [Fact]
    public async Task AirAsync_EntryFailsAtOnce_DoesNotEndTheSilenceAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);
        rig.Time.Advance(TimeSpan.FromSeconds(20));

        // Act
        await AirAsync(rig, recorder, result: ScriptedResult.Failed);
        rig.Time.Advance(TimeSpan.FromSeconds(20));
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:01:00 for 40 s: nothing_fits"], Silences(rig));
    }

    /// <summary>
    /// An entry that was on air for at least ten seconds and then fails made a sound until then, as when the sink goes in the middle of an
    /// episode. When the player throws, the last touch is the end of the sound.
    /// </summary>
    /// <param name="throws">Whether the player throws.</param>
    /// <param name="expected">The record.</param>
    [Theory]
    [InlineData(false, "2026-12-15T0700 from 15T07:00:27 for 60 s: nothing_fits")]
    [InlineData(true, "2026-12-15T0700 from 15T07:00:20 for 67 s: nothing_fits")]
    public async Task AirAsync_EntryFailsInItsMiddle_StartsTheSilenceThereAsync(bool throws, string expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        TaskCompletionSource<bool> episode = new();
        Task<bool> air = recorder.AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 0, 20));
        rig.Time.Advance(TimeSpan.FromSeconds(7));

        // Act
        if (throws)
        {
            episode.SetException(new IOException("The player does not start."));
            await Assert.ThrowsAsync<IOException>(() => air);
        }
        else
        {
            episode.SetResult(false);
            Assert.False(await air.ConfigureAwait(true));
        }

        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal([expected], Silences(rig));
    }

    /// <summary>A step of the wall clock during a silence does not change its length, and the next silence has the times of the new wall clock.</summary>
    [Fact]
    public async Task AirAsync_WallClockStepsInTheSilence_KeepsTheLengthAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        SilenceRecorder recorder = Recorder(rig);
        await AirAsync(rig, recorder, seconds: 60);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        rig.Time.StepWallClock(TimeSpan.FromMinutes(30));
        await AirAsync(rig, recorder, seconds: 60);
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await AirAsync(rig, recorder);

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:01:00 for 300 s: nothing_fits", "2026-12-15T0700 from 15T07:37:00 for 60 s: nothing_fits"], Silences(rig));
    }

    /// <summary>A record that cannot be written is logged and ends nothing. That of a day that has passed is written at the next look.</summary>
    [Fact]
    public async Task RecordPassedAsync_RecordCannotBeWritten_WritesItAtTheNextLookAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 58));
        ListLoggerProvider logs = new(LogLevel.Error);
        SilenceRecorder recorder = Recorder(rig, logs);
        await AirAsync(rig, recorder, seconds: 60);
        rig.Time.Advance(TimeSpan.FromSeconds(11));

        // Act
        bool played;
        using (new FileStream(rig.Paths.AsRun, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            played = await recorder.AirAsync(() => Task.FromResult(true));
            await LookAsync(rig, recorder, At(22, 0));
        }

        await recorder.RecordPassedAsync();
        await recorder.RecordPassedAsync();

        // Assert
        Assert.True(played);
        Assert.Equal(["2026-12-15T0900 from 15T21:59:11 for 49 s: nothing_fits"], Silences(rig));
        Assert.Equal(["Silence not recorded (IOException).", "Silence not recorded (IOException)."], logs.Messages);
    }

    /// <summary>A log that cannot be read at the first look is read at the next one, so the time before the start is not lost.</summary>
    [Fact]
    public async Task RecordPassedAsync_LogCannotBeRead_ReadsItAtTheNextLookAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(8, 0));
        await AirAsync(rig, Recorder(rig), seconds: 60);
        using PlayoutRig restarted = rig.Restart(At(9, 1));
        ListLoggerProvider logs = new(LogLevel.Error);
        SilenceRecorder recorder = Recorder(restarted, logs: logs);

        // Act
        using (new FileStream(rig.Paths.AsRun, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await recorder.RecordPassedAsync();
        }

        await AirAsync(restarted, recorder);

        // Assert
        Assert.Equal(["Silence not recorded (IOException)."], logs.Messages);
        Assert.Equal(["2026-12-15T0800 from 15T08:01:00 for 3600 s: not_running"], Silences(rig));
    }

    /// <summary>When the log cannot be read until after the next sound, only the silence before that is lost.</summary>
    [Fact]
    public async Task AirAsync_LogCannotBeReadBeforeTheSound_RecordsTheNextSilenceAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(8, 0));
        await AirAsync(rig, Recorder(rig), seconds: 60);
        using PlayoutRig restarted = rig.Restart(At(9, 1));
        ListLoggerProvider logs = new(LogLevel.Error);
        SilenceRecorder recorder = Recorder(restarted, logs: logs);

        // Act
        bool played;
        using (new FileStream(rig.Paths.AsRun, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            played = await recorder.AirAsync(() => Task.FromResult(true));
        }

        restarted.Time.Advance(TimeSpan.FromMinutes(1));
        await AirAsync(restarted, recorder);

        // Assert
        Assert.True(played);
        Assert.Equal(["Silence not recorded (IOException)."], logs.Messages);
        Assert.Equal(["2026-12-15T0900 from 15T09:01:00 for 60 s: nothing_fits"], Silences(rig));
    }

    /// <summary>A touch that fails is logged and does not end the entry.</summary>
    [Fact]
    public async Task AirAsync_FileCannotBeTouched_PlaysOnAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        Directory.CreateDirectory(rig.Paths.OnAir);
        ListLoggerProvider logs = new(LogLevel.Warning);
        SilenceRecorder recorder = Recorder(rig, logs: logs);
        TaskCompletionSource<bool> episode = new();

        // Act
        Task<bool> air = recorder.AirAsync(() => episode.Task);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await rig.Time.WaitForTimerAsync(s_touchInterval, TestContext.Current.CancellationToken);
        episode.SetResult(true);
        bool played = await air.ConfigureAwait(true);

        // Assert
        Assert.True(played);
        Assert.Equal(["Write time of the file on-air not set (UnauthorizedAccessException)."], logs.Messages);
    }

    /// <summary>
    /// Playout has nothing for the rest of a block: one record from the end of its last entry to the first entry of the next block, which
    /// starts in the last minute. The gap of half a second gives none, and the silence that lasts at the end has none yet. While nothing plays,
    /// the player has no block and no cue.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_NothingFits_RecordsTheSilenceUpToTheNextBlockAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        await rig.WriteAsync(OneItem("2026-12-15T0800", At(8, 0), At(9, 0)));

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(At(7, 59));
        (PlayingBlock? block, PlayoutCue? cue) = (rig.Player.Current, rig.Player.Cue);
        rig.Time.Advance(At(7, 59) - rig.Time.GetUtcNow());
        await rig.AdvanceUntilIdleAsync(At(9, 0));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(block);
        Assert.Null(cue);
        Assert.Equal(["2026-12-15T0700 from 15T07:00:14 for 3525.1 s: nothing_fits"], Silences(rig));
        Assert.Equal(4, rig.Records().Concat(rig.Records("2026-12-15T0800")).Count(r => r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>
    /// The sink is gone for a minute: the silence goes from the last entry that played to the next one. The probes, also the one that
    /// answers, make no sound.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SinkIsGone_RecordsTheSilenceUpToTheNextEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        await rig.WriteAsync(new RunningOrder("2026-12-15T0700", At(7, 0), At(8, 0), [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.Episode, 20, 0.5), PlayoutRig.Entry(2, 2, EntryKind.Episode, 60, 0.5)]));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Failed, ScriptedResult.Failed);

        // Act
        await rig.RunUntilIdleAsync(At(8, 0));

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:00:04 for 61.2 s: sink_unavailable"], Silences(rig));
    }

    /// <summary>
    /// A block waits with nothing to play, then its running order comes and the sink does not answer: the reason is that nothing fitted,
    /// because that came first.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SinkIsGoneAfterAWait_KeepsTheReasonOfTheWaitAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        rig.IsPreparing = _ => true;
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Failed);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(At(7, 59));

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        rig.IsPreparing = _ => false;
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(At(8, 0));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:00:00 for 360.7 s: nothing_fits"], Silences(rig));
    }

    /// <summary>
    /// A block has nothing more to play in its last minute, the next one starts at once and the sink does not answer: the reason is the sink,
    /// because there was no wait before it.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SinkIsGoneAtTheChangeOfTheBlock_IsTheReasonAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 59, 20));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        await rig.WriteAsync(OneItem("2026-12-15T0800", At(8, 0), At(9, 0)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Failed);

        // Act
        await rig.RunUntilIdleAsync(At(9, 0));

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:59:34 for 61.2 s: sink_unavailable"], Silences(rig));
    }

    /// <summary>The day ends in silence: what is silent before and after the sign-off is recorded, and the second record ends with the day.</summary>
    [Fact]
    public async Task ExecuteAsync_EndOfTheDay_RecordsTheSilencesAroundTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 58));
        RunningOrder order = OneItem("2026-12-15T0900", At(9, 0), At(22, 0));
        await rig.WriteAsync(order with { Entries = [.. order.Entries, PlayoutRig.Entry(2, 2, EntryKind.SignOff, 3, 0)] });

        // Act
        await rig.RunUntilIdleAsync(At(7, 0, day: 16));

        // Assert
        Assert.Equal(
            ["2026-12-15T0900 from 15T21:58:14 for 45.1 s: nothing_fits", "2026-12-15T0900 from 15T21:59:03 for 56.3 s: nothing_fits"],
            Silences(rig));
    }

    /// <summary>A pause that lasts to the end of the day: playout looks at that moment and records it.</summary>
    [Fact]
    public async Task ExecuteAsync_PauseToTheEndOfTheDay_RecordsItAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(21, 50));
        await rig.WriteAsync(OneItem("2026-12-15T0900", At(9, 0), At(22, 0)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(At(22, 0));
        AdvanceTo(rig, At(22, 0));
        await rig.AdvanceUntilIdleAsync(At(8, 0, day: 16));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["2026-12-15T0900 from 15T21:50:14 for 585.1 s: paused"], Silences(rig));
    }

    /// <summary>The director crashes in an episode: the next start records the silence from the last touch of the file to its first entry.</summary>
    [Fact]
    public async Task ExecuteAsync_RestartAfterACrashInAnEpisode_RecordsTheSilenceFromTheLastTouchAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        await rig.WriteAsync(new RunningOrder("2026-12-15T0700", At(7, 0), At(8, 0), [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.Episode, 1200, 0.5), PlayoutRig.Entry(2, 2, EntryKind.Episode, 60, 0.5)]));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_touchInterval);
        await TouchedAsync(rig, At(7, 0, 14).AddMilliseconds(900));

        // Act
        using PlayoutRig restarted = rig.RestartOnCopy(At(7, 10));
        await restarted.RunUntilIdleAsync(At(8, 0));

        // Assert
        Assert.Equal(["2026-12-15T0700 from 15T07:00:14 for 585.8 s: not_running"], Silences(restarted));
    }

    /// <summary>
    /// The end of a development run ends a silence, with an empty timetable too: when playout has nothing more for its last block, and when the
    /// preparation gives that block up while nothing plays. The last block begins at 10:09, 60 s early, so the silence after it starts in the
    /// time of the first one too.
    /// </summary>
    /// <param name="isPrepared">Whether the last block has its running order; else its preparation ends it at 10:12.</param>
    /// <param name="expected">The records.</param>
    [Theory]
    [InlineData(true, "2026-12-15.2 from 15T10:00:14 for 525.1 s: nothing_fits", "2026-12-15.2 from 15T10:09:14 for 585.8 s: nothing_fits")]
    [InlineData(false, "2026-12-15.2 from 15T10:00:14 for 705.1 s: nothing_fits")]
    public async Task ExecuteAsync_DevelopmentRunEndsInASilence_RecordsItAsync(bool isPrepared, params string[] expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At(10, 0), SetNoBlocks);
        await rig.WriteAsync(OneItem(RunId, At(10, 0), At(10, 10)));
        if (isPrepared)
        {
            await rig.WriteAsync(OneItem(SecondRunId, At(10, 10), At(10, 20)));
        }

        await StartRunAsync(rig);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(isPrepared ? At(10, 19) : At(10, 10));
        AdvanceTo(rig, isPrepared ? At(10, 19) : At(10, 12));
        if (!isPrepared)
        {
            rig.Control.EndRunBlock(SecondRunId);
        }

        await Eventually.HoldsAsync(() => rig.Control.DevelopmentRun is null && Silences(rig).Count == expected.Length);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, Silences(rig));
    }

    /// <summary>A block with a silence in its time has not aired and has not ended: its running order airs.</summary>
    [Fact]
    public async Task ExecuteAsync_BlockHasASilence_AirsItsRunningOrderAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 30));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.Silence("2026-12-15T0700", At(7, 0)));

        // Act
        await rig.RunUntilIdleAsync(At(8, 0));

        // Assert
        Assert.Equal([(0, AsRunOutcome.Played), (1, AsRunOutcome.Played)], rig.Records().Select(r => (r.EntryIndex, r.Outcome!.Value)));
    }

    /// <summary>
    /// A block that has passed with a silence and nothing else gets the one record of a block that did not air, also when the silence is too old
    /// to be kept whole.
    /// </summary>
    /// <param name="day">The day of the start.</param>
    [Theory]
    [InlineData(15)]
    [InlineData(24)]
    public async Task ExecuteAsync_PassedBlockHasASilenceOnly_GetsItsRecordAsync(int day)
    {
        // Arrange
        using PlayoutRig rig = Create(At(9, 30, day: day));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.Silence("2026-12-15T0700", At(7, 0)));

        // Act
        await rig.RunUntilIdleAsync(At(22, 0, day: day));

        // Assert
        Assert.Equal(AsRunReason.HardOut, Assert.Contains("2026-12-15T0700", rig.Index.TerminalProgrammes()));
    }

    /// <summary>
    /// The first look reads the log before it writes: the record that it gives a block which passed while nothing ran does not hide how long that
    /// was, when all other records are too old to be kept whole.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockPassedWhileNothingRan_RecordsTheSilenceOfEachDayAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(9, 30, day: 24));
        await rig.WriteAsync(OneItem("2026-12-23T0700", At(7, 0, day: 23), At(8, 0, day: 23)));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip("2026-12-15T0700", At(7, 0), AsRunReason.HardOut, At(8, 0)));

        // Act
        await rig.RunUntilIdleAsync(At(22, 0, day: 24));

        // Assert
        Assert.Equal(Enumerable.Range(16, 8).Select(day => $"2026-12-{day}T0700 from {day}T07:00:00 for 54000 s: not_running"), Silences(rig));
        Assert.Equal(AsRunReason.HardOut, Assert.Contains("2026-12-23T0700", rig.Index.TerminalProgrammes()));
    }

    /// <summary>A silence does not begin a block: playout takes the first one that is open, not the later one that has the silence.</summary>
    [Fact]
    public async Task ExecuteAsync_LaterBlockHasASilence_AirsTheFirstOneFirstAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At(7, 0));
        await rig.WriteAsync(OneItem("2026-12-15T0700", At(7, 0), At(8, 0)));
        await rig.WriteAsync(OneItem("2026-12-15T0800", At(8, 0), At(9, 0)));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.Silence("2026-12-15T0800", At(8, 0)));

        // Act
        await rig.RunUntilIdleAsync(At(9, 0));

        // Assert
        Assert.Equal([(0, AsRunOutcome.Played), (1, AsRunOutcome.Played)], rig.Records().Select(r => (r.EntryIndex, r.Outcome!.Value)));
    }

    private static DateTimeOffset At(int hour, int minute, int second = 0, int day = 15) => new(2026, 12, day, hour, minute, second, TimeSpan.Zero);

    private static void SetBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00", "09:00");

    private static void SetNoBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00");

    private static PlayoutRig Create(DateTimeOffset now, Action<Dictionary<string, string?>>? adjust = null) => PlayoutRig.Create(now, adjust ?? SetBlocks);

    private static SilenceRecorder Recorder(PlayoutRig rig, ListLoggerProvider? logs = null) =>
        new(
            rig.Index,
            rig.Log,
            rig.Timetable,
            rig.Clock,
            rig.Control,
            rig.Paths,
            rig.Time,
            logs is null ? NullLogger<SilenceRecorder>.Instance : new LoggerFactory([logs]).CreateLogger<SilenceRecorder>());

    private static void AdvanceTo(PlayoutRig rig, DateTimeOffset at) => rig.Time.Advance(at - rig.Time.GetUtcNow());

    /// <summary>A look of playout at a time, when nothing sounds.</summary>
    private static Task LookAsync(PlayoutRig rig, SilenceRecorder recorder, DateTimeOffset at)
    {
        AdvanceTo(rig, at);
        return recorder.RecordPassedAsync();
    }

    /// <summary>Airs one entry with its two records, as playout does.</summary>
    private static async Task AirAsync(PlayoutRig rig, SilenceRecorder recorder, string blockId = "2026-12-15T0700", double seconds = 3, ScriptedResult result = ScriptedResult.Played)
    {
        RunningOrder order = Order(blockId);
        rig.Scripted.Script(result);
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken).ConfigureAwait(false);
        bool played = await recorder.AirAsync(() => rig.Scripted.PlayAsync("entry.wav", seconds, 1, TimeSpan.Zero, TestContext.Current.CancellationToken)).ConfigureAwait(false);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], played ? AsRunOutcome.Played : AsRunOutcome.Failed, played ? null : AsRunReason.PlayerFailed, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>A running order of the ident and one news item; with the probe and the lead-in, 0.7 s each, it ends 14.9 s after its start.</summary>
    private static RunningOrder OneItem(string blockId, DateTimeOffset start, DateTimeOffset end) =>
        new(blockId, start, end, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5)]);

    private static RunningOrder Order(string blockId) => new(blockId, At(7, 0), At(22, 0), [PlayoutRig.Entry(0, 0, EntryKind.Episode, 3, 0)]);

    /// <summary>Starts a development run of two blocks of ten minutes, the first one from now on.</summary>
    private static async Task StartRunAsync(PlayoutRig rig)
    {
        DateTimeOffset now = rig.Time.GetUtcNow();
        DevelopmentRun run = new(now, Minutes: 10, FeedId: null, [new RunBlock(RunId, now, now.AddMinutes(10)), new RunBlock(SecondRunId, now.AddMinutes(10), now.AddMinutes(20))]);
        Assert.NotNull(await rig.Control.TryStartRunAsync(() => Task.FromResult(run), TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    /// <summary>Waits until the file of the entry on air, which is always empty, has a write time.</summary>
    private static Task TouchedAsync(PlayoutRig rig, DateTimeOffset at) =>
        Eventually.HoldsAsync(() => new FileInfo(rig.Paths.OnAir) is { Exists: true, Length: 0 } file && file.LastWriteTimeUtc == at.UtcDateTime);

    /// <summary>Each silence of the log as one line: its block, its start, its length and its reason.</summary>
    private static IReadOnlyList<string> Silences(PlayoutRig rig) =>
    [
        .. JsonLines.Read<AsRunEntry>(rig.Paths.AsRun, NullLogger.Instance)
            .Where(r => r.Event == AsRunEvent.Silence)
            .Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.ProgrammeId} from {r.At:dd'T'HH:mm:ss} for {r.Seconds} s: {RecordJson.NameOf(r.Reason!.Value)}")),
    ];
}
