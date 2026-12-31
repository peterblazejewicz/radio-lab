// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the blocks that the timetable gives for a local day, and for their ids.</summary>
public sealed class TimetableTests : IDisposable
{
    private const string NewYork = "America/New_York";
    private const string ShowA = "show-a";
    private const string ShowB = "show-b";
    private static readonly string[] s_showA = [ShowA];
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-timetable-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A day has one block for each entry: it ends where the next one starts, the last one at the end of the on-air hours. Day and id are
    /// local, here one day after the UTC date of the first start.
    /// </summary>
    [Fact]
    [Skill("lay_out_day", typeof(Timetable))]
    public void BlocksOf_OrdinaryDay_GivesEachBlockWithStartEndPartsAndLast()
    {
        // Arrange
        Timetable timetable = this.Create(
            "Asia/Tokyo",
            "06:00",
            "22:00",
            new TimetableEntry(new TimeOnly(6, 0), News: true, Pairs: false, [ShowA, ShowB], Repeats: null),
            new TimetableEntry(new TimeOnly(9, 30), News: false, Pairs: true, [ShowB], Repeats: null),
            new TimetableEntry(new TimeOnly(14, 0), News: true, Pairs: true, [], Repeats: new TimeOnly(9, 30)));
        DateOnly day = new(2026, 12, 15);

        // Act
        IReadOnlyList<Block> blocks = timetable.BlocksOf(day);

        // Assert
        Assert.Equal(["2026-12-15T0600", "2026-12-15T0930", "2026-12-15T1400"], blocks.Select(b => b.Id));
        Assert.All(blocks, b => Assert.Equal(new DateOnly(2026, 12, 15), b.BroadcastDay));
        Assert.Equal([Utc("2026-12-14T21:00"), Utc("2026-12-15T00:30"), Utc("2026-12-15T05:00")], blocks.Select(b => b.PlannedStart));
        Assert.Equal([Utc("2026-12-15T00:30"), Utc("2026-12-15T05:00"), Utc("2026-12-15T13:00")], blocks.Select(b => b.End));
        Assert.Equal([(true, false), (false, true), (true, true)], blocks.Select(b => (b.News, b.Pairs)));
        Assert.Equal([[ShowA, ShowB], [ShowB], []], blocks.Select(b => b.Shows));
        Assert.Equal([null, null, "2026-12-15T0930"], blocks.Select(b => b.Repeats));
        Assert.Equal([false, false, true], blocks.Select(b => b.Last));
    }

    /// <summary>An empty timetable has no block on any day.</summary>
    [Fact]
    public void BlocksOf_EmptyTimetable_GivesNone()
    {
        // Arrange
        Timetable timetable = this.Create("Etc/UTC", "06:00", "22:00");

        // Act
        IReadOnlyList<Block> blocks = timetable.BlocksOf(new DateOnly(2026, 12, 15));

        // Assert
        Assert.Empty(blocks);
    }

    /// <summary>
    /// On a day on which the clock changes each block starts at its local time: one in the skipped hour starts one hour later, and one in the
    /// repeated hour at its first occurrence. The ids are those of the timetable.
    /// </summary>
    /// <param name="month">The month of the day.</param>
    /// <param name="dayOfMonth">The day.</param>
    /// <param name="starts">The expected starts in UTC.</param>
    /// <param name="end">The expected end of the last block in UTC.</param>
    [Theory]
    [InlineData(3, 8, "2026-03-08T06:00 2026-03-08T06:30 2026-03-08T07:30 2026-03-08T10:00 2026-03-08T16:00", "2026-03-09T02:00")]
    [InlineData(11, 1, "2026-11-01T05:00 2026-11-01T05:30 2026-11-01T07:30 2026-11-01T11:00 2026-11-01T17:00", "2026-11-02T03:00")]
    public void BlocksOf_DayOfAClockChange_StartsAtTheLocalTimes(int month, int dayOfMonth, string starts, string end)
    {
        // Arrange
        Timetable timetable = this.Create(
            NewYork,
            "01:00",
            "22:00",
            First(1, 0),
            First(1, 30),
            First(2, 30),
            First(6, 0),
            new TimetableEntry(new TimeOnly(12, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(6, 0)));
        DateOnly day = new(2026, month, dayOfMonth);
        DateTimeOffset[] expected = [.. starts.Split(' ').Select(Utc)];

        // Act
        IReadOnlyList<Block> blocks = timetable.BlocksOf(day);

        // Assert
        Assert.Equal(expected, blocks.Select(b => b.PlannedStart));
        Assert.Equal([.. expected[1..], Utc(end)], blocks.Select(b => b.End));
        Assert.Equal(["T0100", "T0130", "T0230", "T0600", "T1200"], blocks.Select(b => b.Id[10..]));
    }

    /// <summary>
    /// When the clock skips an hour, a block that would start when or after the next one does has no time on that day: it is left out, also
    /// when the next one is left out too, and the block before it lasts until the next block of the day.
    /// </summary>
    [Fact]
    public void BlocksOf_BlocksInTheSkippedHour_AreLeftOut()
    {
        // Arrange
        Timetable timetable = this.Create(
            NewYork,
            "01:00",
            "22:00",
            First(1, 0),
            First(2, 0),
            First(2, 30),
            First(3, 0),
            new TimetableEntry(new TimeOnly(12, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(1, 0)));

        // Act
        IReadOnlyList<Block> blocks = timetable.BlocksOf(new DateOnly(2026, 3, 8));

        // Assert
        Assert.Equal(["2026-03-08T0100", "2026-03-08T0300", "2026-03-08T1200"], blocks.Select(b => b.Id));
        Assert.Equal([Utc("2026-03-08T07:00"), Utc("2026-03-08T16:00"), Utc("2026-03-09T02:00")], blocks.Select(b => b.End));
    }

    /// <summary>When the last block of the timetable has no time on a day, the one before it is the last block of that day.</summary>
    [Fact]
    public void BlocksOf_LastBlockInTheSkippedHour_MakesTheBlockBeforeItTheLast()
    {
        // Arrange
        Timetable timetable = this.Create(
            NewYork,
            "01:00",
            "03:00",
            First(1, 0),
            new TimetableEntry(new TimeOnly(2, 30), News: false, Pairs: false, [], Repeats: new TimeOnly(1, 0)));

        // Act
        Block block = Assert.Single(timetable.BlocksOf(new DateOnly(2026, 3, 8)));

        // Assert
        Assert.Equal(("2026-03-08T0100", true), (block.Id, block.Last));
        Assert.Equal(Utc("2026-03-08T07:00"), block.End);
    }

    /// <summary>
    /// As text the ids of a day sort in the order of air, before those of the next day, and none has the form of the id of a daily programme
    /// or of a development run.
    /// </summary>
    [Fact]
    public void BlocksOf_IdsOfTwoDays_SortInTheOrderOfAirAndHaveAFormOfTheirOwn()
    {
        // Arrange
        Timetable timetable = this.Create(
            "Etc/UTC",
            "00:00",
            "23:59",
            First(0, 0),
            First(0, 59),
            First(9, 5),
            First(10, 0),
            new TimetableEntry(new TimeOnly(12, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(0, 0)),
            new TimetableEntry(new TimeOnly(23, 30), News: false, Pairs: false, [], Repeats: new TimeOnly(9, 5)));

        // Act
        Block[] blocks = [.. timetable.BlocksOf(new DateOnly(2026, 12, 31)), .. timetable.BlocksOf(new DateOnly(2027, 1, 1))];

        // Assert
        Assert.Equal(12, blocks.Length);
        Assert.Equal(blocks.OrderBy(b => b.PlannedStart).Select(b => b.Id), blocks.Select(b => b.Id).Order(StringComparer.Ordinal));
        Assert.All(blocks, b => Assert.DoesNotMatch(@"^\d{4}-\d{2}-\d{2}(\.\d+)?$", b.Id));
        Assert.All(blocks, b => Assert.False(ProgrammeIds.IsDevelopment(b.Id)));
        Assert.All(blocks, b => Assert.Null(ProgrammeIds.SequenceOf(b.Id, b.Id[..10])));
    }

    /// <summary>The id of a block is a programme id, and its date is the broadcast day.</summary>
    [Fact]
    public void IsProgrammeId_IdOfABlock_IsOneWithTheBroadcastDayAsDate()
    {
        // Arrange
        const string Id = "2026-12-15T0930";

        // Act
        bool valid = ProgrammeIds.IsProgrammeId(Id);

        // Assert
        Assert.True(valid);
        Assert.Equal(new DateOnly(2026, 12, 15), ProgrammeIds.DateOf(Id));
    }

    /// <summary>A text that only resembles the id of a block is no programme id.</summary>
    /// <param name="text">The text.</param>
    [Theory]
    [InlineData("2026-12-15T")]
    [InlineData("2026-12-15T930")]
    [InlineData("2026-12-15T2400")]
    [InlineData("2026-12-15T0960")]
    [InlineData("2026-12-15T09:30")]
    [InlineData("2026-12-15t0930")]
    [InlineData("2026-12-150930")]
    [InlineData("2026-12-15T0930.1")]
    [InlineData("2026-12-15T0930 ")]
    [InlineData("2026-13-15T0930")]
    public void IsProgrammeId_TextLikeABlockId_IsNone(string text)
    {
        // Arrange & Act
        bool valid = ProgrammeIds.IsProgrammeId(text);

        // Assert
        Assert.False(valid);
        Assert.Null(ProgrammeIds.DateOf(text));
    }

    private static TimetableEntry First(int hour, int minute) => new(new TimeOnly(hour, minute), News: false, Pairs: false, s_showA, Repeats: null);

    private static DateTimeOffset Utc(string text) =>
        DateTimeOffset.ParseExact(text, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private Timetable Create(string zone, string onAirStart, string onAirEnd, params TimetableEntry[] entries)
    {
        IConfiguration configuration = TestSettings.Configuration(this._stateRoot, change: values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = zone;
            values[ProgrammeSettings.OnAirStartKey] = onAirStart;
            values[ProgrammeSettings.OnAirEndKey] = onAirEnd;
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(ShowA) with { Kind = ShowKind.Lasting, MaxItemAge = null });
            DirectorTestHost.AddShow(values, 4, DirectorTestHost.Show(ShowB) with { Kind = ShowKind.Lasting, MaxItemAge = null });
            for (int index = 0; index < entries.Length; index++)
            {
                DirectorTestHost.AddBlock(values, index, entries[index]);
            }
        });
        return new Timetable(TestSettings.Timetable(configuration), new ProgrammeClock(TestSettings.Programme(configuration)));
    }
}
