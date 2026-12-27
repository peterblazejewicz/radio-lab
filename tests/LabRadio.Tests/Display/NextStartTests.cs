// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Display;

/// <summary>
/// The next start in the state of an idle display: the start of today's programme until the as-run log has a record of it, then the start
/// of the next day. The slot is 07:00 in UTC unless a test sets another zone.
/// </summary>
public sealed class NextStartTests
{
    /// <summary>Before today's programme: today's start.</summary>
    [Fact]
    public async Task GetDisplay_BeforeTodaysProgramme_GivesTodaysStartAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync("not_prepared");

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle("2026-12-15T07:00:00+00:00"), body);
    }

    /// <summary>An empty state root, before the first programme of all: today's start.</summary>
    [Fact]
    public async Task GetDisplay_BeforeTheFirstProgramme_GivesTodaysStartAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)));

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle("2026-12-15T07:00:00+00:00"), body);
    }

    /// <summary>After today's programme, and on a day whose programme was skipped: the start of the next day.</summary>
    /// <param name="phase">The phase of today's programme.</param>
    [Theory]
    [InlineData("ended")]
    [InlineData("skipped")]
    public async Task GetDisplay_TodaysProgrammeOver_GivesTheStartOfTheNextDayAsync(string phase)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync(phase);

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle("2026-12-16T07:00:00+00:00"), body);
    }

    /// <summary>Five seconds after the start time the sink probe still runs and no entry has started: today's start.</summary>
    [Fact]
    public async Task GetDisplay_AfterTheStartTimeWithNoEntryYet_GivesTodaysStartAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Hang();
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt + TimeSpan.FromSeconds(5)),
            root => StateSeed.RunningOrderAsync(root, StationRig.Order),
            runner);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal("""{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":true,"next_start_at":"2026-12-15T07:00:00+00:00"}""", body);
    }

    /// <summary>
    /// A development run before the slot does not count, and a <c>started</c> record of today's programme does. The day is the local one,
    /// also when the programme has the UTC date before it. On the day of a clock change the start keeps its local time, and a start in the
    /// hour that does not exist moves forward by the hour.
    /// </summary>
    /// <param name="zone">The time zone of the slot.</param>
    /// <param name="slot">The local slot.</param>
    /// <param name="now">The time of the request.</param>
    /// <param name="programmeId">The programme with a <c>started</c> record.</param>
    /// <param name="next">The expected start.</param>
    [Theory]
    [InlineData("Etc/UTC", "07:00", "2026-12-15T06:30:00Z", "2026-12-15.1", "2026-12-15T07:00:00+00:00")]
    [InlineData("Etc/UTC", "07:00", "2026-12-15T07:30:00Z", "2026-12-15", "2026-12-16T07:00:00+00:00")]
    [InlineData("Asia/Tokyo", "07:00", "2026-12-15T23:00:00Z", "2026-12-15", "2026-12-16T22:00:00+00:00")]
    [InlineData("America/New_York", "07:00", "2026-03-07T13:00:00Z", "2026-03-07", "2026-03-08T11:00:00+00:00")]
    [InlineData("America/New_York", "07:00", "2026-10-31T13:00:00Z", "2026-10-31", "2026-11-01T12:00:00+00:00")]
    [InlineData("America/New_York", "02:30", "2026-03-08T06:30:00Z", "2026-03-07", "2026-03-08T07:30:00+00:00")]
    public async Task GetDisplay_OneProgrammeStarted_GivesTheNextLocalSlotAsync(string zone, string slot, string now, string programmeId, string next)
    {
        // Arrange
        DateTimeOffset at = DateTimeOffset.Parse(now, CultureInfo.InvariantCulture);
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(at),
            root => StationRig.RecordsAsync(root, Started(programmeId, at)),
            adjust: values =>
            {
                values[ProgrammeSettings.TimeZoneKey] = zone;
                values[ProgrammeSettings.OnAirStartKey] = "01:00";
                values[ProgrammeSettings.SlotTimeKey] = slot;
            });

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle(next), body);
    }

    /// <summary>A record that comes after a request, and then a new day with no new record, each change the next reply.</summary>
    [Fact]
    public async Task GetDisplay_LogGrowsThenDayChanges_GivesTheNewStartAsync()
    {
        // Arrange
        FakeTimeProvider time = new(PlayoutRig.StartAt - TimeSpan.FromHours(1));
        using DirectorTestHost host = await StationRig.StartAsync(time);

        // Act
        string before = await DisplayStateTests.ReadAsync(host);
        await StationRig.RecordsAsync(host.StateRoot, Started(PlayoutRig.ProgrammeId, PlayoutRig.StartAt));
        string recorded = await DisplayStateTests.ReadAsync(host);
        time.Advance(TimeSpan.FromDays(2));
        string later = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(
            [Idle("2026-12-15T07:00:00+00:00"), Idle("2026-12-16T07:00:00+00:00"), Idle("2026-12-17T07:00:00+00:00")],
            [before, recorded, later]);
    }

    /// <summary>
    /// Three requests with no change of the log or the day read the log once: each read of a log with a line that does not parse writes one
    /// line about it.
    /// </summary>
    [Fact]
    public async Task GetDisplay_NoChange_ReadsTheAsRunLogOnceAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            async root =>
            {
                await StationRig.RecordsAsync(root, StationRig.EarlierDay()).ConfigureAwait(false);
                await File.AppendAllTextAsync(new StateRootPaths(root).AsRun, "not json\n", TestContext.Current.CancellationToken).ConfigureAwait(false);
            });
        int Reads() => host.Logs.Messages.Count(m => m.Contains("skipped 1 line(s) that do not parse", StringComparison.Ordinal));
        int before = Reads();

        // Act
        await DisplayStateTests.ReadAsync(host);
        await DisplayStateTests.ReadAsync(host);
        await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(before + 1, Reads());
    }

    /// <summary>The body of an idle display with no programme in progress.</summary>
    private static string Idle(string next) =>
        $$"""{"phase":"idle","cue":null,"entry":null,"muted":false,"can_mute":false,"next_start_at":"{{next}}"}""";

    /// <summary>The <c>started</c> record of the ident of a programme.</summary>
    private static AsRunEntry Started(string programmeId, DateTimeOffset at) =>
        new(programmeId, 0, AsRunEvent.Started, EntryKind.Ident, [], at, at, null, null);
}
