// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the programme clock and the programme ids.</summary>
public sealed class ProgrammeClockTests : IDisposable
{
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-clock-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// <c>OnAirStart</c> and <c>OnAirEnd</c> convert to UTC in the configured zone; the on-air hours here start on the UTC date before the
    /// local day.
    /// </summary>
    [Fact]
    public void Day_TokyoZone_ConvertsLocalTimes()
    {
        // Arrange
        ProgrammeClock clock = this.Clock("Asia/Tokyo", onAirStart: "06:00", onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(2026, 12, 15));

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.Zero), day.OnAirStartAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 13, 0, 0, TimeSpan.Zero), day.HardOutAt);
    }

    /// <summary>The local day of an instant is its date in the configured zone.</summary>
    [Fact]
    public void LocalDay_InstantAfterLocalMidnight_GivesTheLocalDate()
    {
        // Arrange
        ProgrammeClock clock = this.Clock("Asia/Tokyo", onAirStart: "06:00", onAirEnd: "22:00");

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

    /// <summary>The id of a broadcast day is its local date.</summary>
    [Fact]
    public void Day_BroadcastDay_GivesItsDate()
    {
        // Arrange
        DateOnly day = new(2026, 12, 5);

        // Act
        string id = ProgrammeIds.Day(day);

        // Assert
        Assert.Equal("2026-12-05", id);
    }

    /// <summary>Of the three forms of an id, only the date with a start names a block; other texts of that length do not.</summary>
    /// <param name="text">The text.</param>
    /// <param name="block">Whether it is the id of a block.</param>
    [Theory]
    [InlineData("2026-12-15T0700", true)]
    [InlineData("2026-12-15", false)]
    [InlineData("2026-12-15.1", false)]
    [InlineData("2026-12-15T2500", false)]
    [InlineData("2026-12-15T0700.1", false)]
    [InlineData("2026-13-15T0700", false)]
    public void IsBlock_EachForm_IsTrueForABlockOnly(string text, bool block)
    {
        // Arrange & Act
        bool result = ProgrammeIds.IsBlock(text);

        // Assert
        Assert.Equal(block, result);
    }

    /// <summary>A local time in a daylight-saving gap moves forward by the gap (02:30 → 03:30 local).</summary>
    /// <param name="zone">The IANA zone.</param>
    /// <param name="year">The year of the gap day.</param>
    /// <param name="month">The month of the gap day.</param>
    /// <param name="dayOfMonth">The gap day.</param>
    /// <param name="utc">The expected UTC start, round-trip form.</param>
    [Theory]
    [InlineData("America/New_York", 2026, 3, 8, "2026-03-08T07:30:00+00:00")]
    [InlineData("Australia/Sydney", 2026, 10, 4, "2026-10-03T16:30:00+00:00")]
    public void Day_StartInGap_MovesForwardByTheGap(string zone, int year, int month, int dayOfMonth, string utc)
    {
        // Arrange
        ProgrammeClock clock = this.Clock(zone, onAirStart: "02:30", onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(year, month, dayOfMonth));

        // Assert
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), day.OnAirStartAt);
    }

    /// <summary>A local time in an overlap takes its first occurrence, the earlier UTC instant.</summary>
    /// <param name="zone">The IANA zone.</param>
    /// <param name="year">The year of the overlap day.</param>
    /// <param name="month">The month of the overlap day.</param>
    /// <param name="dayOfMonth">The overlap day.</param>
    /// <param name="start">The local start inside the overlap.</param>
    /// <param name="utc">The expected UTC start, round-trip form.</param>
    [Theory]
    [InlineData("America/New_York", 2026, 11, 1, "01:30", "2026-11-01T05:30:00+00:00")]
    [InlineData("Australia/Sydney", 2026, 4, 5, "02:30", "2026-04-04T15:30:00+00:00")]
    public void Day_StartInOverlap_TakesTheFirstOccurrence(string zone, int year, int month, int dayOfMonth, string start, string utc)
    {
        // Arrange
        ProgrammeClock clock = this.Clock(zone, onAirStart: start, onAirEnd: "22:00");

        // Act
        ProgrammeDay day = clock.Day(new DateOnly(year, month, dayOfMonth));

        // Assert
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), day.OnAirStartAt);
    }

    private ProgrammeClock Clock(string zone, string onAirStart, string onAirEnd) =>
        new(TestSettings.Programme(TestSettings.Configuration(this._stateRoot, change: values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = zone;
            values[ProgrammeSettings.OnAirStartKey] = onAirStart;
            values[ProgrammeSettings.OnAirEndKey] = onAirEnd;
        })));
}
