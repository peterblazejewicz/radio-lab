// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Station;

/// <summary>
/// Tests for the current-programme resolver over a hand-written state root, with a timetable of two blocks, 07:00 to 08:00 and 08:00 to
/// 22:00 UTC: the block that playout has first, then the newest running order of the local day, then the state of the block of now.
/// </summary>
public sealed class CurrentProgrammeTests
{
    private const string FirstId = "2026-12-15T0700";
    private const string SecondId = "2026-12-15T0800";
    private static readonly DateTimeOffset s_first = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_second = new(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_onAirEnd = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The block that playout has is current, first while it waits for its planned start and then on air, also when the running order of
    /// the next block is written already.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_PlayoutHasABlock_IsCurrentBeforeTheNewerRunningOrderAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddMinutes(-15));
        await rig.WriteAsync(Order(FirstId, s_first));
        await rig.WriteAsync(Order(SecondId, s_second));
        rig.Scripted.Script(ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        CurrentProgrammeResolver resolver = Resolver(rig);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        CurrentProgramme waiting = await resolver.ResolveAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(15));
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        CurrentProgramme started = await resolver.ResolveAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((ProgrammeDayState.Current, FirstId, StatusPhase.WaitingToAir), (waiting.State, waiting.ProgrammeId, waiting.Phase));
        Assert.Equal((ProgrammeDayState.Current, FirstId, StatusPhase.Airing), (started.State, started.ProgrammeId, started.Phase));
        Assert.Equal(FirstId, started.Order!.ProgrammeId);
        Assert.Equal((s_first, s_first.AddHours(1)), (started.StartAt, started.HardOutAt));
    }

    /// <summary>
    /// Among the running orders of the day with no block-level record, those of development runs too, the one that starts last is current; a
    /// later one with a block-level record and one of another day do not count.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_SeveralRunningOrders_TakesTheLatestStartWithoutABlockLevelRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddHours(4));
        await rig.WriteAsync(Order(FirstId, s_first));
        await rig.WriteAsync(Order("2026-12-15.1", s_first.AddHours(2)));
        await rig.WriteAsync(Order(SecondId, s_first.AddHours(3)));
        await rig.WriteAsync(Order("2026-12-16T0700", s_first.AddDays(1)));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip(SecondId, s_first.AddHours(3), AsRunReason.SinkUnavailable, s_first.AddHours(3)));

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal("2026-12-15.1", current.ProgrammeId);
        Assert.Equal(StatusPhase.WaitingToAir, current.Phase);
        Assert.Equal(s_first.AddHours(2), current.StartAt);
    }

    /// <summary>A current block whose every entry has a record has ended.</summary>
    [Fact]
    public async Task ResolveAsync_EveryEntryRecorded_IsEndedAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddMinutes(30));
        RunningOrder order = Order(FirstId, s_first);
        await rig.WriteAsync(order);
        await StationRig.RecordsAsync(rig.StateRoot, [.. order.Entries.Select(e => StationRig.Played(order, e.Index, s_first))]);

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal(FirstId, current.ProgrammeId);
        Assert.Equal(StatusPhase.Ended, current.Phase);
    }

    /// <summary>
    /// Nothing to name: no running order and no as-run record yet, or an empty timetable, whatever the log has of earlier days.
    /// </summary>
    /// <param name="emptyTimetable">Whether the timetable is empty and the log has a record; else both are the other way round.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_NothingAiredOrNothingPlanned_NamesNoProgrammeAsync(bool emptyTimetable)
    {
        // Arrange
        using PlayoutRig rig = emptyTimetable ? PlayoutRig.Create(s_first, values => PlayoutRig.SetBlocks(values, "22:00")) : Create(s_first);
        if (emptyTimetable)
        {
            await StationRig.RecordsAsync(rig.StateRoot, StationRig.EarlierDay());
        }

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.BeforeFirstProgramme, null, null, null, null, null, null, null), current);
    }

    /// <summary>A log that has only silences names no programme, because nothing has aired or ended; one other record of the same block changes that.</summary>
    /// <param name="hasOtherRecord">Whether the block has one.</param>
    /// <param name="state">The expected state.</param>
    [Theory]
    [InlineData(false, (int)ProgrammeDayState.BeforeFirstProgramme)]
    [InlineData(true, (int)ProgrammeDayState.NextProgramme)]
    public async Task ResolveAsync_OnlySilencesInTheLog_NamesNoProgrammeAsync(bool hasOtherRecord, int state)
    {
        // Arrange
        using PlayoutRig rig = Create(s_second);
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.Silence(FirstId, s_first));
        if (hasOtherRecord)
        {
            await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip(FirstId, s_first, AsRunReason.HardOut, s_second));
        }

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((ProgrammeDayState)state, current.State);
    }

    /// <summary>A log whose only record of a programme is too old to be kept whole still has an earlier programme.</summary>
    [Fact]
    public async Task ResolveAsync_OnlyAnOldRecordInTheLog_IsTheNextProgrammeAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first);
        DateTimeOffset longAgo = s_first.AddDays(-20);
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip("2026-11-25T0700", longAgo, AsRunReason.HardOut, longAgo));

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((ProgrammeDayState.NextProgramme, FirstId), (current.State, current.ProgrammeId));
    }

    /// <summary>A silence in the time of the block of now, before any of it aired, neither skips the block nor ends it.</summary>
    /// <param name="withRunningOrder">Whether the running order of the block was written.</param>
    /// <param name="phase">The expected phase.</param>
    [Theory]
    [InlineData(false, (int)StatusPhase.NotPrepared)]
    [InlineData(true, (int)StatusPhase.WaitingToAir)]
    public async Task ResolveAsync_SilenceOfTheBlockOfNow_IsStillToAirAsync(bool withRunningOrder, int phase)
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(30));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.EarlierDay(), StationRig.Silence(SecondId, s_second));
        if (withRunningOrder)
        {
            await rig.WriteAsync(Order(SecondId, s_second));
        }

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SecondId, (StatusPhase)phase), (current.ProgrammeId, current.Phase));
    }

    /// <summary>
    /// The block of now with a block-level record is skipped, with its reason, its planned start and its end, also when its running order
    /// was written.
    /// </summary>
    /// <param name="withRunningOrder">Whether the running order of the block was written.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_BlockLevelRecordOfTheBlockOfNow_IsSkippedAsync(bool withRunningOrder)
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddHours(3));
        if (withRunningOrder)
        {
            await rig.WriteAsync(Order(SecondId, s_second));
        }

        await StationRig.RecordsAsync(rig.StateRoot, StationRig.ProgrammeSkip(SecondId, s_second, AsRunReason.WorkflowFailed, s_second));

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.SkippedDay, SecondId, null, StatusPhase.Skipped, AsRunReason.WorkflowFailed, s_second, s_onAirEnd, null), current);
    }

    /// <summary>The block of now whose preparation runs is in preparation, with its planned start and its end.</summary>
    [Fact]
    public async Task ResolveAsync_BlockInPreparation_IsInPreparationWithItsTimesAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddMinutes(-10));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.EarlierDay());
        rig.IsPreparing = id => id == FirstId;

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.InPreparation, FirstId, null, StatusPhase.Preparing, null, s_first, s_second, null), current);
    }

    /// <summary>In a running director the preparation runner tells what is in preparation: here the block whose writer call hangs.</summary>
    [Fact]
    public async Task ResolveAsync_PreparationOfTheDirectorRuns_IsInPreparationAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        await StationRig.RecordsAsync(rig.Host.StateRoot, StationRig.EarlierDay());
        rig.Model.Script(ModelStep.Hang);
        Task run = rig.PrepareScheduledAsync();
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        CurrentProgramme current = await rig.Services.GetRequiredService<CurrentProgrammeResolver>().ResolveAsync(TestContext.Current.CancellationToken);
        await rig.Host.StopAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        Assert.Equal((ProgrammeDayState.InPreparation, FirstId, StatusPhase.Preparing), (current.State, current.ProgrammeId, current.Phase));
    }

    /// <summary>
    /// Nothing of the block of now: it is the next programme, not prepared, with its planned start and its end. Before the first block of
    /// the day that is the first one, in the time of the second block that one, and after the end of the day the first one of the next day.
    /// </summary>
    /// <param name="now">Now.</param>
    /// <param name="id">The block.</param>
    /// <param name="startAt">Its planned start.</param>
    /// <param name="hardOutAt">Its end.</param>
    [Theory]
    [InlineData("2026-12-15T06:00:00+00:00", FirstId, "2026-12-15T07:00:00+00:00", "2026-12-15T08:00:00+00:00")]
    [InlineData("2026-12-15T07:59:59+00:00", FirstId, "2026-12-15T07:00:00+00:00", "2026-12-15T08:00:00+00:00")]
    [InlineData("2026-12-15T08:00:00+00:00", SecondId, "2026-12-15T08:00:00+00:00", "2026-12-15T22:00:00+00:00")]
    [InlineData("2026-12-15T22:00:00+00:00", "2026-12-16T0700", "2026-12-16T07:00:00+00:00", "2026-12-16T08:00:00+00:00")]
    public async Task ResolveAsync_NothingOfTheBlock_IsTheNextProgrammeWithItsTimesAsync(string now, string id, string startAt, string hardOutAt)
    {
        // Arrange
        using PlayoutRig rig = Create(Instant(now));
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.EarlierDay());

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.NextProgramme, id, null, StatusPhase.NotPrepared, null, Instant(startAt), Instant(hardOutAt), null), current);
    }

    /// <summary>
    /// The day is the local one: at 23:00 UTC it is the 16th in Asia/Tokyo, so a running order of the 15th is of an earlier day, and one of
    /// the 16th is of this day.
    /// </summary>
    /// <param name="written">The block with a running order.</param>
    /// <param name="isOfTheDay">Whether that is the block of now.</param>
    [Theory]
    [InlineData("2026-12-15T0800", false)]
    [InlineData("2026-12-16T0800", true)]
    public async Task ResolveAsync_LocalDayIsNotTheUtcDay_TakesTheRunningOrdersOfTheLocalDayAsync(string written, bool isOfTheDay)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(new DateTimeOffset(2026, 12, 15, 23, 0, 0, TimeSpan.Zero), values =>
        {
            SetTwoBlocks(values);
            values[ProgrammeSettings.TimeZoneKey] = "Asia/Tokyo";
        });
        await rig.WriteAsync(Order(written, s_first));

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(isOfTheDay ? ProgrammeDayState.Current : ProgrammeDayState.NextProgramme, current.State);
        Assert.Equal("2026-12-16T0800", current.ProgrammeId);
    }

    /// <summary>
    /// A running order that playout does not have, with an entry without a record and no block-level record, waits to air, also past its
    /// hard out.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_OpenRunningOrderPastItsHardOut_IsWaitingToAirAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_first.AddHours(2));
        RunningOrder order = Order(FirstId, s_first);
        await rig.WriteAsync(order);
        await StationRig.RecordsAsync(rig.StateRoot, StationRig.Played(order, 0, s_first));

        // Act
        CurrentProgramme current = await Resolver(rig).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((ProgrammeDayState.Current, FirstId, StatusPhase.WaitingToAir), (current.State, current.ProgrammeId, current.Phase));
        Assert.Equal(s_first.AddHours(1), current.HardOutAt);
    }

    private static DateTimeOffset Instant(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static RunningOrder Order(string id, DateTimeOffset startAt) =>
        PlayoutRig.Order(startAt + TimeSpan.FromHours(1)) with { ProgrammeId = id, StartAt = startAt };

    private static void SetTwoBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00");

    private static PlayoutRig Create(DateTimeOffset now) => PlayoutRig.Create(now, SetTwoBlocks);

    private static CurrentProgrammeResolver Resolver(PlayoutRig rig) =>
        new(rig.Player, id => rig.IsPreparing(id), new RunningOrderStore(rig.Paths), rig.Index, new SegmentSummaryStore(rig.Paths), rig.Timetable, rig.Clock, rig.Time);
}
