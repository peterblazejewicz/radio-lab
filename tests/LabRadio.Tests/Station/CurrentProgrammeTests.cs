// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>
/// Tests for the current-programme resolver over a hand-written state root, with the slot of the test configuration (07:00 to
/// 22:00 UTC): the gate holder first, then the newest running order of the on-air day, then the day states.
/// </summary>
public sealed class CurrentProgrammeTests : IDisposable
{
    private static readonly DateTimeOffset s_slot = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_onAirEnd = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-current-").FullName;
    private readonly ProgrammeGate _gate = new();

    /// <summary>The programme that holds the gate with a running order is current past 00:00 UTC, also when the new day has a running order.</summary>
    [Fact]
    public async Task ResolveAsync_GateHolderPastMidnight_IsCurrentAsync()
    {
        // Arrange
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-15", s_slot));
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-16", s_slot.AddDays(1)));
        this._gate.Hold("2026-12-15", ProgrammePhase.Airing);

        // Act
        CurrentProgramme current = await this.Create(new DateTimeOffset(2026, 12, 16, 0, 30, 0, TimeSpan.Zero)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal("2026-12-15", current.ProgrammeId);
        Assert.Equal(StatusPhase.Airing, current.Phase);
        Assert.Equal("2026-12-15", current.Order!.ProgrammeId);
    }

    /// <summary>
    /// Among the running orders of the day's ids with no programme-level record, the one that starts last is current; a later one with a
    /// programme-level record and one of another day do not count.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_SeveralRunningOrders_TakesTheLatestStartWithoutAProgrammeLevelRecordAsync()
    {
        // Arrange
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-15", s_slot));
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-15.1", s_slot.AddHours(2)));
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-15.2", s_slot.AddHours(3)));
        await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-16", s_slot.AddDays(1)));
        await StationRig.RecordsAsync(this._stateRoot, StationRig.ProgrammeSkip("2026-12-15.2", s_slot.AddHours(3), AsRunReason.SinkUnavailable, s_slot.AddHours(3)));

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddHours(4)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal("2026-12-15.1", current.ProgrammeId);
        Assert.Equal(StatusPhase.WaitingToAir, current.Phase);
        Assert.Equal(s_slot.AddHours(2), current.StartAt);
    }

    /// <summary>A current programme whose every entry has a record has ended.</summary>
    [Fact]
    public async Task ResolveAsync_EveryEntryRecorded_IsEndedAsync()
    {
        // Arrange
        RunningOrder order = Order("2026-12-15", s_slot);
        await StateSeed.RunningOrderAsync(this._stateRoot, order);
        await StationRig.RecordsAsync(this._stateRoot, [.. order.Entries.Select(e => StationRig.Played(order, e.Index, s_slot))]);

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddHours(2)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal(StatusPhase.Ended, current.Phase);
    }

    /// <summary>No running order and no as-run record: before the first programme, with nothing else set.</summary>
    [Fact]
    public async Task ResolveAsync_EmptyStateRoot_IsBeforeTheFirstProgrammeAsync()
    {
        // Arrange
        CurrentProgrammeResolver resolver = this.Create(s_slot);

        // Act
        CurrentProgramme current = await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.BeforeFirstProgramme, null, null, null, null, null, null, null), current);
    }

    /// <summary>
    /// The day's scheduled programme with a programme-level record is a skipped day with its reason and the slot, also when its running
    /// order was written.
    /// </summary>
    /// <param name="withRunningOrder">Whether the running order of the day was written.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_ProgrammeLevelRecordOfTheDay_IsASkippedDayAsync(bool withRunningOrder)
    {
        // Arrange
        if (withRunningOrder)
        {
            await StateSeed.RunningOrderAsync(this._stateRoot, Order("2026-12-15", s_slot));
        }

        await StationRig.RecordsAsync(this._stateRoot, StationRig.ProgrammeSkip("2026-12-15", s_slot, AsRunReason.MissedSlot, s_slot));

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddHours(3)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.SkippedDay, "2026-12-15", null, StatusPhase.Skipped, AsRunReason.MissedSlot, s_slot, s_onAirEnd, null), current);
    }

    /// <summary>The gate held for the preparation of the day's scheduled programme gives the state in preparation, with the slot.</summary>
    [Fact]
    public async Task ResolveAsync_DayInPreparation_IsInPreparationWithTheSlotAsync()
    {
        // Arrange
        await StationRig.RecordsAsync(this._stateRoot, StationRig.EarlierDay());
        this._gate.Hold("2026-12-15", ProgrammePhase.Preparing);

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddMinutes(-10)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.InPreparation, "2026-12-15", null, StatusPhase.Preparing, null, s_slot, s_onAirEnd, null), current);
    }

    /// <summary>An earlier day's record and nothing of the day: the next programme, not prepared, with the slot.</summary>
    [Fact]
    public async Task ResolveAsync_NothingOfTheDay_IsTheNextProgrammeWithTheSlotAsync()
    {
        // Arrange
        await StationRig.RecordsAsync(this._stateRoot, StationRig.EarlierDay());

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddHours(-1)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new CurrentProgramme(ProgrammeDayState.NextProgramme, "2026-12-15", null, StatusPhase.NotPrepared, null, s_slot, s_onAirEnd, null), current);
    }

    /// <summary>
    /// A running order that no one holds, with an entry without a record and no programme-level record, waits to air, also past its
    /// hard out.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_UnheldOrderPastItsHardOut_IsWaitingToAirAsync()
    {
        // Arrange
        RunningOrder order = Order("2026-12-15", s_slot);
        await StateSeed.RunningOrderAsync(this._stateRoot, order);
        await StationRig.RecordsAsync(this._stateRoot, StationRig.Played(order, 0, s_slot));

        // Act
        CurrentProgramme current = await this.Create(s_slot.AddHours(2)).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeDayState.Current, current.State);
        Assert.Equal("2026-12-15", current.ProgrammeId);
        Assert.Equal(StatusPhase.WaitingToAir, current.Phase);
        Assert.Equal(s_slot.AddHours(1), current.HardOutAt);
    }

    /// <summary>
    /// In a zone where the local day at now is not the day of the on-air day's slot, the slot comes from the local day before or after:
    /// Asia/Tokyo with the slot at 07:00 (the next local day), America/New_York with the slot at 21:00 (the local day before).
    /// </summary>
    /// <param name="zone">The time zone of the programme clock.</param>
    /// <param name="slotTime">The local slot time.</param>
    /// <param name="now">Now, in UTC.</param>
    /// <param name="startAt">The expected start of the slot.</param>
    /// <param name="hardOutAt">The expected end of the slot.</param>
    [Theory]
    [InlineData("Asia/Tokyo", "07:00", "2026-12-15T10:00:00+00:00", "2026-12-15T22:00:00+00:00", "2026-12-16T13:00:00+00:00")]
    [InlineData("America/New_York", "21:00", "2026-12-15T12:00:00+00:00", "2026-12-15T02:00:00+00:00", "2026-12-15T03:00:00+00:00")]
    public async Task ResolveAsync_LocalDayIsNotTheSlotDay_TakesTheSlotOfTheOnAirDayAsync(string zone, string slotTime, string now, string startAt, string hardOutAt)
    {
        // Arrange
        await StationRig.RecordsAsync(this._stateRoot, StationRig.EarlierDay());

        // Act
        CurrentProgramme current = await this.Create(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture), values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = zone;
            values[ProgrammeSettings.SlotTimeKey] = slotTime;
        }).ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new CurrentProgramme(
                ProgrammeDayState.NextProgramme,
                "2026-12-15",
                null,
                StatusPhase.NotPrepared,
                null,
                DateTimeOffset.Parse(startAt, CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(hardOutAt, CultureInfo.InvariantCulture),
                null),
            current);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._gate.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    private static RunningOrder Order(string programmeId, DateTimeOffset startAt) =>
        PlayoutRig.Order(startAt + TimeSpan.FromHours(1)) with { ProgrammeId = programmeId, StartAt = startAt };

    private CurrentProgrammeResolver Create(DateTimeOffset now, Action<Dictionary<string, string?>>? change = null)
    {
        StateRootPaths paths = new(this._stateRoot);
        return new CurrentProgrammeResolver(
            this._gate,
            new RunningOrderStore(paths),
            new AsRunIndex(paths, new FakeTimeProvider(now), NullLogger<AsRunIndex>.Instance),
            new SegmentSummaryStore(paths),
            new ProgrammeClock(TestSettings.Programme(TestSettings.Configuration(this._stateRoot, change: change))),
            new FakeTimeProvider(now));
    }
}
