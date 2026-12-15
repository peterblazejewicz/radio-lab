// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the programme clock and the programme ids (FR-034, SC-008 cases 5 and 6, SC-019; research.md R23).</summary>
public sealed class ProgrammeClockTests : IDisposable
{
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-clock-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// The local slot, <c>OnAirStart</c> and <c>OnAirEnd</c> convert to UTC in the configured zone; <c>programme_id</c> is the UTC date of
    /// <c>start_at</c>, which here is the day before the local day.
    /// </summary>
    [Fact]
    public void Day_TokyoZone_ConvertsLocalTimesAndTakesTheUtcDateOfStartAt()
    {
        // Arrange
        ProgrammeClock clock = this.Clock("Asia/Tokyo", onAirStart: "06:00", slot: "07:00", onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(2026, 12, 15));

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.Zero), day.OnAirStartAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero), day.StartAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 13, 0, 0, TimeSpan.Zero), day.HardOutAt);
        Assert.Equal("2026-12-14", day.ProgrammeId);
    }

    /// <summary>The local day of an instant is its date in the configured zone.</summary>
    [Fact]
    public void LocalDay_InstantAfterLocalMidnight_GivesTheLocalDate()
    {
        // Arrange
        ProgrammeClock clock = this.Clock("Asia/Tokyo", onAirStart: "06:00", slot: "07:00", onAirEnd: "22:00");

        // Act
        DateOnly day = clock.LocalDay(new DateTimeOffset(2026, 12, 14, 15, 30, 0, TimeSpan.Zero));

        // Assert
        Assert.Equal(new DateOnly(2026, 12, 15), day);
    }

    /// <summary>A development id is the day's id, a dot and the sequence number; its day id and sequence read back.</summary>
    [Fact]
    public void Development_DayIdAndSequence_GivesDottedIdThatParsesBack()
    {
        // Arrange
        const string DayId = "2026-12-14";

        // Act
        string id = ProgrammeIds.Development(DayId, 3);

        // Assert
        Assert.Equal("2026-12-14.3", id);
        Assert.True(ProgrammeIds.IsDevelopment(id));
        Assert.False(ProgrammeIds.IsDevelopment(DayId));
        Assert.Equal(3, ProgrammeIds.SequenceOf(id, DayId));
        Assert.Null(ProgrammeIds.SequenceOf(DayId, DayId));
        Assert.Null(ProgrammeIds.SequenceOf("2026-12-15.3", DayId));
        Assert.Null(ProgrammeIds.SequenceOf("2026-12-14.x", DayId));
    }

    /// <summary>A scheduled id is the UTC date of <c>start_at</c>, whatever its offset.</summary>
    [Fact]
    public void Scheduled_StartAtWithOffset_GivesItsUtcDate()
    {
        // Arrange
        DateTimeOffset startAt = new(2026, 12, 15, 7, 0, 0, TimeSpan.FromHours(9));

        // Act
        string id = ProgrammeIds.Scheduled(startAt);

        // Assert
        Assert.Equal("2026-12-14", id);
    }

    /// <summary>
    /// SC-019 (run before UTC midnight): a slot at 00:05 UTC is prepared from 23:50 UTC of the day before; the run keeps the
    /// <c>programme_id</c> of its <c>start_at</c>.
    /// </summary>
    [Fact]
    public void Day_RunStartsBeforeUtcMidnight_KeepsTheProgrammeIdOfStartAt()
    {
        // Arrange
        ProgrammeClock clock = this.Clock("Etc/UTC", onAirStart: "00:00", slot: "00:05", onAirEnd: "22:00");
        TimeSpan lead = TimeSpan.FromMinutes(15);

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(2026, 12, 16));

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero), day.StartAt - lead);
        Assert.Equal("2026-12-16", day.ProgrammeId);
    }

    /// <summary>SC-008 case 5: a slot in a daylight-saving gap moves forward by the gap (02:30 → 03:30 local).</summary>
    /// <param name="zone">The IANA zone.</param>
    /// <param name="year">The year of the gap day.</param>
    /// <param name="month">The month of the gap day.</param>
    /// <param name="dayOfMonth">The gap day.</param>
    /// <param name="utc">The expected UTC start, round-trip form.</param>
    [Theory]
    [InlineData("America/New_York", 2026, 3, 8, "2026-03-08T07:30:00+00:00")]
    [InlineData("Australia/Sydney", 2026, 10, 4, "2026-10-03T16:30:00+00:00")]
    public void Day_SlotInGap_MovesForwardByTheGap(string zone, int year, int month, int dayOfMonth, string utc)
    {
        // Arrange
        ProgrammeClock clock = this.Clock(zone, onAirStart: "01:00", slot: "02:30", onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(year, month, dayOfMonth));

        // Assert
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), day.StartAt);
    }

    /// <summary>SC-008 case 6: a slot in an overlap takes its first occurrence, the earlier UTC instant.</summary>
    /// <param name="zone">The IANA zone.</param>
    /// <param name="year">The year of the overlap day.</param>
    /// <param name="month">The month of the overlap day.</param>
    /// <param name="dayOfMonth">The overlap day.</param>
    /// <param name="slot">The local slot inside the overlap.</param>
    /// <param name="utc">The expected UTC start, round-trip form.</param>
    [Theory]
    [InlineData("America/New_York", 2026, 11, 1, "01:30", "2026-11-01T05:30:00+00:00")]
    [InlineData("Australia/Sydney", 2026, 4, 5, "02:30", "2026-04-04T15:30:00+00:00")]
    public void Day_SlotInOverlap_TakesTheFirstOccurrence(string zone, int year, int month, int dayOfMonth, string slot, string utc)
    {
        // Arrange
        ProgrammeClock clock = this.Clock(zone, onAirStart: "01:00", slot: slot, onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(year, month, dayOfMonth));

        // Assert
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), day.StartAt);
    }

    private ProgrammeClock Clock(string zone, string onAirStart, string slot, string onAirEnd) =>
        new(TestSettings.Programme(TestSettings.Configuration(this._stateRoot, change: values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = zone;
            values[ProgrammeSettings.OnAirStartKey] = onAirStart;
            values[ProgrammeSettings.SlotTimeKey] = slot;
            values[ProgrammeSettings.OnAirEndKey] = onAirEnd;
        })));
}
