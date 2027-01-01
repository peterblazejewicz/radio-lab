// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Station;

/// <summary>
/// Tests for what the station shows of a day, over a hand-written state root: the state and the reason of each block, the block of now, the
/// next start, the time filled and the time silent. The timetable has three blocks, from 07:00, 08:00 and 09:00 UTC; the last one ends at 22:00.
/// </summary>
public sealed class StationDayTests
{
    private const string FirstId = "2026-12-15T0700";
    private const string SecondId = "2026-12-15T0800";
    private const string LastId = "2026-12-15T0900";
    private const string RunId = "2026-12-15.1";
    private const string SecondRunId = "2026-12-15.2";
    private const int FillIndex = RunningOrder.FillIndexBase;

    /// <summary>
    /// Each state of a block by what there is of it, in the time of the block and after it: begun on air, begun and passed, filled without a
    /// running order, written, in preparation or with a checkpoint of one, and nothing. A block that was given up is not in preparation.
    /// </summary>
    /// <param name="now">The time of day.</param>
    /// <param name="expected">The state of the block from 08:00.</param>
    /// <param name="has">What there is of it.</param>
    [Theory]
    [InlineData("06:30", "planned")]
    [InlineData("08:30", "planned")]
    [InlineData("08:30", "planned", "silence")]
    [InlineData("06:30", "planned", "checkpoint", "given_up")]
    [InlineData("06:30", "in_preparation", "preparing")]
    [InlineData("06:30", "in_preparation", "checkpoint")]
    [InlineData("06:30", "ready", "order")]
    [InlineData("06:30", "ready", "order", "checkpoint")]
    [InlineData("08:30", "ready", "order")]
    [InlineData("08:30", "on_air", "order", "entry")]
    [InlineData("08:30", "on_air", "preparing", "fill")]
    [InlineData("08:59", "on_air", "order", "entry", "fill")]
    [InlineData("09:00", "ended", "order", "entry", "fill")]
    [InlineData("09:00", "ended", "order")]
    [InlineData("09:00", "ended", "entry")]
    [InlineData("09:00", "ended", "lost_fill")]
    [InlineData("09:00", "ended")]
    [InlineData("09:00", "filled", "fill")]
    public async Task ReadAsync_WhatThereIsOfABlock_GivesItsStateAsync(string now, string expected, params string[] has)
    {
        // Arrange
        using PlayoutRig rig = Create(At(now));
        await SeedAsync(rig, has);

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal([FirstId, SecondId, LastId], day.Blocks.Select(b => b.Block.Id));
        Assert.Equal(expected, StateOf(day, SecondId));
    }

    /// <summary>
    /// The reason of the block-level record stands beside the state, whatever that is: one that was given up before its time is planned, or
    /// ready when its running order was written, and one that was bridged by fill is filled. The reason of a later silence is not that of the
    /// block.
    /// </summary>
    /// <param name="now">The time of day.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">The state.</param>
    /// <param name="has">What there is of the block beside its record.</param>
    [Theory]
    [InlineData("06:30", AsRunReason.PreparationFailed, "planned")]
    [InlineData("08:30", AsRunReason.WorkflowFailed, "planned")]
    [InlineData("08:30", AsRunReason.HardOut, "ready", "order")]
    [InlineData("08:30", AsRunReason.PreparationTimeout, "on_air", "fill")]
    [InlineData("09:00", AsRunReason.PreparationTimeout, "filled", "fill")]
    [InlineData("09:00", AsRunReason.MissedSlot, "ended")]
    [InlineData("09:00", AsRunReason.Paused, "ended", "order")]
    public async Task ReadAsync_BlockLevelRecord_GivesItsReasonBesideTheStateAsync(string now, AsRunReason reason, string expected, params string[] has)
    {
        // Arrange
        using PlayoutRig rig = Create(At(now));
        await SeedAsync(rig, has);
        await StationRig.RecordsAsync(
            rig.StateRoot,
            StationRig.ProgrammeSkip(SecondId, At("08:00"), reason, At(now)),
            StationRig.Silence(FirstId, At("07:00")) with { Reason = AsRunReason.NothingFits },
            StationRig.Silence(SecondId, At("08:00")) with { Reason = AsRunReason.NothingFits });

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(expected, StateOf(day, SecondId));
        Assert.Equal(reason, Assert.Single(day.Blocks, b => b.Block.Id == SecondId).Reason);
        Assert.All(day.Blocks.Where(b => b.Block.Id != SecondId), b => Assert.Null(b.Reason));
    }

    /// <summary>A block that began before its planned start is on air; the one before it has ended, though its time has not passed.</summary>
    [Fact]
    public async Task ReadAsync_NextBlockHasBegunEarly_HasEndedTheOneBeforeItAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("07:59"));
        await StationRig.RecordsAsync(rig.StateRoot, Started(FirstId, 0, "07:00"), Started(SecondId, 0, "07:59"));

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(["ended", "on_air", "planned"], States(day.Blocks));
        Assert.Equal(SecondId, day.OfNow!.Block.Id);
        Assert.Equal(At("09:00"), day.NextStart);
    }

    /// <summary>
    /// A block is on air from the moment when playout begins it, before its first record and until playout has let go of it. While playout
    /// only waits for its start it is ready.
    /// </summary>
    [Fact]
    public async Task ReadAsync_PlayoutHasTheBlock_IsOnAirFromItsBeginningAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("06:45"));
        await rig.WriteAsync(Order(FirstId, At("07:00")));
        rig.Scripted.Script(ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        DayState waiting = await ReadAsync(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(15));
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        DayState begun = await ReadAsync(rig);
        IReadOnlyList<AsRunEntry> records = rig.AllRecords(FirstId);
        rig.Time.Advance(TimeSpan.FromHours(1));
        DayState late = await ReadAsync(rig);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["ready", "planned", "planned"], States(waiting.Blocks));
        Assert.Null(waiting.OfNow);
        Assert.Empty(records);
        Assert.Equal(["on_air", "planned", "planned"], States(begun.Blocks));
        Assert.Equal(FirstId, begun.OfNow!.Block.Id);
        Assert.Equal(["on_air", "planned", "planned"], States(late.Blocks));
        Assert.Equal(FirstId, late.OfNow!.Block.Id);
    }

    /// <summary>
    /// When playout has no block, the block of now is the one whose time it is, given up or late, with nothing of it; never the one that aired
    /// before it nor the one after it that is ready.
    /// </summary>
    /// <param name="isGivenUp">Whether it was given up; else it is late.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_BlockOfNowIsLateOrGivenUp_StandsBeforeTheOthersAsync(bool isGivenUp)
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:30"));
        await rig.WriteAsync(Order(FirstId, At("07:00")));
        await rig.WriteAsync(Order(LastId, At("09:00")));
        await StationRig.RecordsAsync(rig.StateRoot, Started(FirstId, 0, "07:00"));
        if (isGivenUp)
        {
            await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip(SecondId, At("08:00"), AsRunReason.WorkflowFailed, At("08:00")));
        }

        rig.IsPreparing = id => !isGivenUp && id == SecondId;

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(["ended", isGivenUp ? "planned" : "in_preparation", "ready"], States(day.Blocks));
        Assert.Equal((SecondId, isGivenUp ? AsRunReason.WorkflowFailed : null), (day.OfNow!.Block.Id, day.OfNow.Reason));
        Assert.Equal(At("09:00"), day.NextStart);
    }

    /// <summary>Between two broadcast days there is no block of now, and the next start is that of the first block of the local day that comes.</summary>
    /// <param name="now">Now.</param>
    /// <param name="zone">The time zone of the timetable.</param>
    /// <param name="blockId">The first block of the day of now.</param>
    /// <param name="nextStart">The next start.</param>
    [Theory]
    [InlineData("2026-12-15T06:59:59Z", "UTC", "2026-12-15T0700", "2026-12-15T07:00:00Z")]
    [InlineData("2026-12-15T22:00:00Z", "UTC", "2026-12-15T0700", "2026-12-16T07:00:00Z")]
    [InlineData("2026-12-15T21:30:00Z", "Asia/Tokyo", "2026-12-16T0700", "2026-12-15T22:00:00Z")]
    public async Task ReadAsync_BeforeTheFirstOrAfterTheLastBlock_GivesTheNextStartAsync(string now, string zone, string blockId, string nextStart)
    {
        // Arrange
        using PlayoutRig rig = Create(Instant(now), values => values[ProgrammeSettings.TimeZoneKey] = zone);

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(blockId, day.Blocks[0].Block.Id);
        Assert.Null(day.OfNow);
        Assert.Equal(Instant(nextStart), day.NextStart);
    }

    /// <summary>In the time of a block the next start is that of the one after it.</summary>
    [Fact]
    public async Task ReadAsync_TimeOfABlock_IsItsBlockOfNowAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:00"));

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(["ended", "planned", "planned"], States(day.Blocks));
        Assert.Equal(SecondId, day.OfNow!.Block.Id);
        Assert.Equal(At("09:00"), day.NextStart);
    }

    /// <summary>An empty timetable has no blocks, no next start and no silence, paused or not, whatever the log has of an earlier timetable.</summary>
    /// <param name="isPaused">Whether the broadcast is paused.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_EmptyTimetable_HasNothingPlannedAsync(bool isPaused)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(At("08:30"), SetNoBlocks);
        await StationRig.RecordsAsync(rig.StateRoot, Started(FirstId, 0, "07:00"), StationRig.Silence(SecondId, At("08:00")));
        await rig.WriteAsync(Order(FirstId, At("07:00")));
        await rig.Silences.RecordPassedAsync();
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        if (isPaused)
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Empty(day.Blocks);
        Assert.Empty(day.Run);
        Assert.Null(day.OfNow);
        Assert.Null(day.NextStart);
        Assert.Equal((isPaused, TimeSpan.Zero), (day.IsPaused, day.Silent));
    }

    /// <summary>In a pause no start is next, and each block keeps its state: the one that has begun goes on after it.</summary>
    [Fact]
    public async Task ReadAsync_Paused_HasNoNextStartAndKeepsTheStatesAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:30"));
        await StationRig.RecordsAsync(rig.StateRoot, Started(SecondId, 0, "08:00"));
        await rig.WriteAsync(Order(LastId, At("09:00")));
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        DayState day = await ReadAsync(rig);
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        DayState resumed = await ReadAsync(rig);

        // Assert
        Assert.True(day.IsPaused);
        Assert.Null(day.NextStart);
        Assert.Equal(["ended", "on_air", "ready"], States(day.Blocks));
        Assert.False(resumed.IsPaused);
        Assert.Equal(At("09:00"), resumed.NextStart);
    }

    /// <summary>
    /// The block of a development run is the block of now, before its start and on air, in the place of the block of the day that a pause
    /// holds; the blocks of the day keep their list. Without a timetable the run is not paused.
    /// </summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_DevelopmentRun_HasItsBlockAsTheBlockOfNowAsync(bool hasTimetable)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(At("08:30"), hasTimetable ? SetBlocks : SetNoBlocks);
        DevelopmentRun run = new(At("08:30"), Minutes: 10, FeedId: null, [new RunBlock(RunId, At("08:40"), At("08:50")), new RunBlock(SecondRunId, At("08:50"), At("09:00"))]);
        await StationRig.RecordsAsync(rig.StateRoot, Started(SecondId, 0, "08:00"));
        if (hasTimetable)
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        Assert.NotNull(await rig.Control.TryStartRunAsync(() => Task.FromResult(run), TestContext.Current.CancellationToken));

        // Act
        DayState before = await ReadAsync(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(19));
        await StationRig.RecordsAsync(rig.StateRoot, Started(RunId, 0, "08:40"), Started(SecondRunId, 0, "08:49"));
        DayState second = await ReadAsync(rig);

        // Assert
        Assert.Equal(["planned", "planned"], States(before.Run));
        Assert.Equal(RunId, before.OfNow!.Block.Id);
        Assert.Equal(["ended", "on_air"], States(second.Run));
        Assert.Equal(SecondRunId, second.OfNow!.Block.Id);
        Assert.Equal(hasTimetable ? ["ended", "on_air", "planned"] : [], States(second.Blocks));
        Assert.Equal(hasTimetable, second.IsPaused);
        Assert.Null(second.NextStart);
    }

    /// <summary>The time filled is that of the fill that played, planned and at run time, from the start of each entry to its end; content that was planned, a fill that was cut and one whose start is not in the log do not count.</summary>
    [Fact]
    public async Task ReadAsync_FillPlayed_GivesTheTimeFilledOfEachBlockAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:30"));
        await StationRig.RecordsAsync(
            rig.StateRoot,
            Started(FirstId, 0, "07:00"),
            Ended(FirstId, 0, "07:10"),
            Started(FirstId, 1, "07:10", fill: true),
            Ended(FirstId, 1, "07:35", fill: true),
            Started(FirstId, FillIndex, "07:35", fill: true),
            Ended(FirstId, FillIndex, "07:37", AsRunOutcome.Interrupted, fill: true),
            Started(FirstId, FillIndex + 1, "07:40", fill: true),
            Started(FirstId, FillIndex + 1, "07:50", fill: true),
            Ended(FirstId, FillIndex + 1, "07:55", fill: true),
            Ended(SecondId, FillIndex, "08:10", fill: true),
            Started(SecondId, FillIndex + 1, "08:20", fill: true));

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal([TimeSpan.FromMinutes(30), TimeSpan.Zero, TimeSpan.Zero], day.Blocks.Select(b => b.Filled));
    }

    /// <summary>The time silent is that of the records of the day, not of another day nor of a development run.</summary>
    [Fact]
    public async Task ReadAsync_SilenceRecords_GiveTheTimeSilentOfTheDayAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:30"));
        await StationRig.RecordsAsync(
            rig.StateRoot,
            StationRig.Silence("2026-12-14T0900", At("09:00").AddDays(-1)),
            StationRig.Silence(FirstId, At("07:10")),
            StationRig.Silence(RunId, At("07:30")),
            StationRig.Silence(SecondId, At("08:00")) with { Seconds = 84.5 });

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1284.5), day.Silent);
    }

    /// <summary>
    /// A silence that still lasts counts from the end of the last sound, or from the first planned start when that is later, until now or the
    /// end of the last block; ten seconds are none.
    /// </summary>
    /// <param name="soundEnd">The end of the last sound.</param>
    /// <param name="now">Now.</param>
    /// <param name="seconds">The expected time silent.</param>
    [Theory]
    [InlineData("07:20:00", "07:20:10", 0)]
    [InlineData("07:20:00", "07:20:11", 11)]
    [InlineData("07:20:00", "08:20:00", 3600)]
    [InlineData("06:20:00", "06:59:59", 0)]
    [InlineData("06:20:00", "07:01:00", 60)]
    [InlineData("21:59:00", "22:30:00", 60)]
    public async Task ReadAsync_SilenceStillLasts_CountsFromTheLastSoundAsync(string soundEnd, string now, int seconds)
    {
        // Arrange
        using PlayoutRig rig = Create(At(soundEnd).AddSeconds(-3));
        await AirAsync(rig, FirstId);
        rig.Time.Advance(At(now) - At(soundEnd));

        // Act
        DayState day = await ReadAsync(rig);

        // Assert
        Assert.DoesNotContain(rig.AllRecords(FirstId), r => r.Event == AsRunEvent.Silence);
        Assert.Equal(TimeSpan.FromSeconds(seconds), day.Silent);
    }

    /// <summary>
    /// The silence ends at the start of the next entry: it does not grow in the first seconds of that entry, which has no record of the
    /// silence yet, and it is counted once when it has one. An entry that fails before it is known to sound ends nothing.
    /// </summary>
    /// <param name="result">What becomes of the entry.</param>
    /// <param name="after">The expected time silent 30 seconds after the entry has ended.</param>
    [Theory]
    [InlineData((int)ScriptedResult.Held, 330)]
    [InlineData((int)ScriptedResult.FalseOnStop, 335)]
    public async Task ReadAsync_EntryStartsAfterASilence_CountsTheSilenceUntilItsStartAsync(int result, int after)
    {
        // Arrange
        using PlayoutRig rig = Create(At("07:19:57"));
        await AirAsync(rig, FirstId);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        using CancellationTokenSource stop = new();
        Task<bool> entry = AirAsync(rig, FirstId, (ScriptedResult)result, seconds: 5, stop.Token);
        Task isOnAir = (ScriptedResult)result == ScriptedResult.Held ? rig.Scripted.WaitForHeldAsync(stop.Token) : rig.Scripted.WaitForBlockedAsync(stop.Token);
        await isOnAir.WaitAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(5));

        // Act
        DayState during = await ReadAsync(rig);
        rig.Scripted.ReleaseHeld();
        await stop.CancelAsync();
        await entry.WaitAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        DayState ended = await ReadAsync(rig);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(5), during.Silent);
        Assert.Equal(TimeSpan.FromSeconds(after), ended.Silent);
    }

    /// <summary>A silence of a development run, from its first sound on, is none of the day; before that the day is silent. A start-up that has not looked at the log yet knows of none.</summary>
    [Fact]
    public async Task ReadAsync_DevelopmentRunIsSilent_IsNoSilenceOfTheDayAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(At("07:29:57"));
        DayState unknown = await ReadAsync(rig);
        await AirAsync(rig, FirstId);
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId, At("07:35"), TimeSpan.FromMinutes(20)));
        rig.Time.Advance(TimeSpan.FromMinutes(5));

        // Act
        DayState before = await ReadAsync(rig);
        await AirAsync(rig, RunId);
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        DayState during = await ReadAsync(rig);

        // Assert
        Assert.Equal(TimeSpan.Zero, unknown.Silent);
        Assert.Equal(TimeSpan.FromMinutes(5), before.Silent);
        Assert.Equal(TimeSpan.FromMinutes(5), during.Silent);
    }

    /// <summary>What a block airs is its running order with the entries of its fill order after it; one of the two alone, or none, when the other is missing or cannot be read.</summary>
    /// <param name="order">The running order: <c>written</c>, <c>missing</c> or <c>damaged</c>.</param>
    /// <param name="fill">The fill order, likewise.</param>
    /// <param name="expected">The indexes of the entries; null for no running order.</param>
    [Theory]
    [InlineData("written", "written", new[] { 0, 1, FillIndex, FillIndex + 1 })]
    [InlineData("written", "missing", new[] { 0, 1 })]
    [InlineData("written", "damaged", new[] { 0, 1 })]
    [InlineData("missing", "written", new[] { FillIndex, FillIndex + 1 })]
    [InlineData("damaged", "written", new[] { FillIndex, FillIndex + 1 })]
    [InlineData("damaged", "damaged", null)]
    [InlineData("missing", "missing", null)]
    public async Task ReadOrderAsync_RunningOrderAndFillOrder_GivesTheEntriesOfBothAsync(string order, string fill, int[]? expected)
    {
        // Arrange
        using PlayoutRig rig = Create(At("08:30"));
        RunningOrderStore store = new(rig.Paths);
        await rig.WriteAsync(Order(SecondId, At("08:00")));
        await store.AddFillAsync(rig.Timetable.BlocksOf(new DateOnly(2026, 12, 15))[1], [[Fill(EntryKind.Link), Fill(EntryKind.Episode)]], TestContext.Current.CancellationToken);
        foreach ((string file, string form) in new[] { (rig.Paths.RunningOrder(SecondId), order), (rig.Paths.FillOrder(SecondId), fill) })
        {
            if (form == "damaged")
            {
                await File.WriteAllTextAsync(file, "not json", TestContext.Current.CancellationToken);
            }
            else if (form == "missing")
            {
                File.Delete(file);
            }
        }

        // Act
        RunningOrder? read = await Station(rig).ReadOrderAsync(SecondId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, read?.Entries.Select(e => e.Index));
    }

    /// <summary>In a running director the preparation runner tells what is in preparation: here the block whose writer call hangs.</summary>
    [Fact]
    public async Task ReadAsync_PreparationOfTheDirectorRuns_IsInPreparationAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        Task run = rig.PrepareScheduledAsync();
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        DayState day = await rig.Services.GetRequiredService<StationDay>().ReadAsync(TestContext.Current.CancellationToken);
        await rig.Host.StopAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        Assert.Equal("in_preparation", StateOf(day, FirstId));
    }

    /// <summary>Writes what a test names of the block from 08:00.</summary>
    private static async Task SeedAsync(PlayoutRig rig, string[] has)
    {
        rig.IsPreparing = id => has.Contains("preparing") && id == SecondId;
        foreach (string part in has)
        {
            switch (part)
            {
                case "order":
                    await rig.WriteAsync(Order(SecondId, At("08:00"))).ConfigureAwait(false);
                    break;
                case "checkpoint":
                    await Checkpoints(rig).CreateCheckpointAsync(SecondId, JsonSerializer.SerializeToElement(0)).ConfigureAwait(false);
                    break;
                case "given_up":
                    await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip(SecondId, At("08:00"), AsRunReason.WorkflowFailed, At("06:00"))).ConfigureAwait(false);
                    break;
                case "silence":
                    await StationRig.RecordsAsync(rig.StateRoot, StationRig.Silence(SecondId, At("08:00"))).ConfigureAwait(false);
                    break;
                case "entry":
                    await StationRig.RecordsAsync(rig.StateRoot, Started(SecondId, 0, "08:00"), Ended(SecondId, 0, "08:05")).ConfigureAwait(false);
                    break;
                case "fill":
                    await StationRig.RecordsAsync(rig.StateRoot, Started(SecondId, FillIndex, "08:10", fill: true), Ended(SecondId, FillIndex, "08:20", fill: true)).ConfigureAwait(false);
                    break;
                case "lost_fill":
                    await StationRig.RecordsAsync(rig.StateRoot, Started(SecondId, FillIndex, "08:10", fill: true), Ended(SecondId, FillIndex, "08:10", AsRunOutcome.Failed, fill: true)).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>Airs one entry with its two records, as playout does.</summary>
    private static async Task<bool> AirAsync(PlayoutRig rig, string blockId, ScriptedResult result = ScriptedResult.Played, double seconds = 3, CancellationToken? stop = null)
    {
        RunningOrder order = Order(blockId, At("07:00"));
        rig.Scripted.Script(result);
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken).ConfigureAwait(false);
        bool played = await rig.Silences.AirAsync(() => rig.Scripted.PlayAsync("entry.wav", seconds, 1, TimeSpan.Zero, result == ScriptedResult.FalseOnStop ? stop!.Value : TestContext.Current.CancellationToken)).ConfigureAwait(false);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], played ? AsRunOutcome.Played : AsRunOutcome.Failed, played ? null : AsRunReason.PlayerFailed, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return played;
    }

    private static AsRunEntry Started(string id, int index, string at, bool fill = false) =>
        new(id, index, AsRunEvent.Started, EntryKind.Episode, [], At(at), At(at), null, null, Fill: fill);

    private static AsRunEntry Ended(string id, int index, string at, AsRunOutcome outcome = AsRunOutcome.Played, bool fill = false) =>
        new(id, index, AsRunEvent.Ended, EntryKind.Episode, [], At(at), At(at), outcome, null, Fill: fill);

    private static RunningOrder Order(string id, DateTimeOffset startAt) =>
        new(id, startAt, startAt.AddHours(1), [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.Episode, 3, 0)]);

    private static RunningOrderEntry Fill(EntryKind kind) => PlayoutRig.Entry(0, 0, kind, 3, 0) with { Fill = true };

    private static string StateOf(DayState day, string id) => RecordJson.NameOf(Assert.Single(day.Blocks, b => b.Block.Id == id).State);

    private static string[] States(IReadOnlyList<DayBlock> blocks) => [.. blocks.Select(b => RecordJson.NameOf(b.State))];

    /// <summary>A time of the broadcast day, <c>HH:mm</c> or <c>HH:mm:ss</c>.</summary>
    private static DateTimeOffset At(string time) => Instant("2026-12-15T" + time + "Z");

    private static DateTimeOffset Instant(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static void SetBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00", "09:00");

    private static void SetNoBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00");

    private static PlayoutRig Create(DateTimeOffset now, Action<Dictionary<string, string?>>? adjust = null) =>
        PlayoutRig.Create(now, values =>
        {
            SetBlocks(values);
            adjust?.Invoke(values);
        });

    private static CheckpointStore Checkpoints(PlayoutRig rig) => new(rig.Paths, NullLogger<CheckpointStore>.Instance);

    private static StationDay Station(PlayoutRig rig) =>
        new(rig.Player, id => rig.IsPreparing(id), new RunningOrderStore(rig.Paths), Checkpoints(rig), rig.Index, rig.Silences, rig.Timetable, rig.Control, rig.Clock, rig.Time);

    private static Task<DayState> ReadAsync(PlayoutRig rig) => Station(rig).ReadAsync(TestContext.Current.CancellationToken);
}
