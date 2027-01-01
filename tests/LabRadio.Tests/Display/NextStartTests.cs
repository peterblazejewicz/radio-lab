// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Display;

/// <summary>
/// The next start in the state of an idle display: the start of today's block until the as-run log has a record of it, then the start of
/// the next day; none in a pause. The block is from 07:00 to 22:00 in UTC unless a test sets another zone or more blocks.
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
        Assert.Equal(Idle("2026-12-15T07:00:00"), body);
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
        Assert.Equal(Idle("2026-12-15T07:00:00"), body);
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
        Assert.Equal(Idle("2026-12-16T07:00:00"), body);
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
        Assert.Equal("""{"phase":"idle","cue":null,"entry":null,"next_start_local":"2026-12-15T07:00:00"}""", body);
    }

    /// <summary>
    /// A development run before the block does not count, and a <c>started</c> record of today's programme does. The day is the local one,
    /// also when it is the UTC date before it. On the day of a clock change the start keeps its local time, and a start in the
    /// hour that does not exist moves forward by the hour.
    /// </summary>
    /// <param name="zone">The time zone of the timetable.</param>
    /// <param name="slot">The local start of the block.</param>
    /// <param name="now">The time of the request.</param>
    /// <param name="programmeId">The programme with a <c>started</c> record.</param>
    /// <param name="next">The expected start in the time zone of the timetable.</param>
    [Theory]
    [InlineData("Etc/UTC", "07:00", "2026-12-15T06:30:00Z", "2026-12-15.1", "2026-12-15T07:00:00")]
    [InlineData("Etc/UTC", "07:00", "2026-12-15T07:30:00Z", "2026-12-15T0700", "2026-12-16T07:00:00")]
    [InlineData("Asia/Tokyo", "07:00", "2026-12-15T23:00:00Z", "2026-12-16T0700", "2026-12-17T07:00:00")]
    [InlineData("America/New_York", "07:00", "2026-03-07T13:00:00Z", "2026-03-07T0700", "2026-03-08T07:00:00")]
    [InlineData("America/New_York", "07:00", "2026-10-31T13:00:00Z", "2026-10-31T0700", "2026-11-01T07:00:00")]
    [InlineData("America/New_York", "02:30", "2026-03-08T06:30:00Z", "2026-03-07T0230", "2026-03-08T03:30:00")]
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
                PlayoutRig.SetBlocks(values, onAirEnd: "22:00", slot);
            });

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle(next), body);
    }

    /// <summary>A silence in the time of today's block is no start of it: a run in a pause can end one before the block has begun.</summary>
    [Fact]
    public async Task GetDisplay_SilenceBeforeTheBlockBegins_GivesTodaysStartAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt + TimeSpan.FromMinutes(30)),
            root => StationRig.RecordsAsync(root, StationRig.Silence(PlayoutRig.ProgrammeId, PlayoutRig.StartAt)));

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal(Idle("2026-12-15T07:00:00"), body);
    }

    /// <summary>
    /// With three blocks, from 07:00, 08:00 and 09:00, the start of the block whose time it is while nothing of it has aired; that of the one
    /// after it when it was given up, or has begun and has nothing to play; after the last one that of the first one of the next day.
    /// </summary>
    /// <param name="now">The time of day.</param>
    /// <param name="has">What the block from 08:00 has: nothing, a preparation that runs, a record that it was given up, or one of an entry.</param>
    /// <param name="next">The expected start.</param>
    [Theory]
    [InlineData("06:59", "nothing", "2026-12-15T07:00:00")]
    [InlineData("08:30", "nothing", "2026-12-15T08:00:00")]
    [InlineData("08:30", "preparation", "2026-12-15T08:00:00")]
    [InlineData("08:30", "given_up", "2026-12-15T09:00:00")]
    [InlineData("08:30", "entry", "2026-12-15T09:00:00")]
    [InlineData("22:00", "entry", "2026-12-16T07:00:00")]
    public async Task GetDisplay_SeveralBlocks_GivesTheStartOfTheNextBlockAsync(string now, string has, string next)
    {
        // Arrange
        const string BlockId = "2026-12-15T0800";
        DateTimeOffset start = PlayoutRig.StartAt.AddHours(1);
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(DateTimeOffset.Parse($"2026-12-15T{now}Z", CultureInfo.InvariantCulture)),
            async root =>
            {
                await StationRig.RecordsAsync(root, StationRig.EarlierDay()).ConfigureAwait(false);
                if (has is "given_up" or "entry")
                {
                    await StationRig.RecordsAsync(root, has == "entry" ? Started(BlockId, start) : StationRig.ProgrammeSkip(BlockId, start, AsRunReason.WorkflowFailed, start)).ConfigureAwait(false);
                }
            },
            adjust: values => PlayoutRig.SetBlocks(values, onAirEnd: "22:00", "07:00", "08:00", "09:00"),
            configure: b => b.Services.AddSingleton<Func<string, bool>>(id => has == "preparation" && id == BlockId));

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Contains($"\"next_start_local\":\"{next}\"}}", body, StringComparison.Ordinal);
    }

    /// <summary>In a pause the state says so and gives no next start, also with an empty timetable; after the resume it is as before.</summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    /// <param name="resumed">The expected start after the resume, as JSON.</param>
    [Theory]
    [InlineData(true, "\"2026-12-15T07:00:00\"")]
    [InlineData(false, "null")]
    public async Task GetDisplay_Paused_SaysSoInsteadOfTheNextStartAsync(bool hasTimetable, string resumed)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values =>
            {
                if (!hasTimetable)
                {
                    PlayoutRig.SetBlocks(values, onAirEnd: "22:00");
                }
            });
        BroadcastControl control = host.Services.GetRequiredService<BroadcastControl>();

        // Act
        await control.PauseAsync(TestContext.Current.CancellationToken);
        string paused = await DisplayStateTests.ReadAsync(host);
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        string after = await DisplayStateTests.ReadAsync(host);

        // Assert
        const string Idle = """{"phase":"idle","cue":null,"entry":null,"next_start_local":""";
        Assert.Equal(Idle + "null,\"paused\":true}", paused);
        Assert.Equal(Idle + resumed + "}", after);
    }

    /// <summary>
    /// While a development run waits for its block, the state gives the start of that block without a timetable; with one the broadcast is
    /// paused for the run, and the state says that.
    /// </summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    /// <param name="expected">The expected end of the reply.</param>
    [Theory]
    [InlineData(false, "\"next_start_local\":\"2026-12-15T06:40:00\"}")]
    [InlineData(true, "\"next_start_local\":null,\"paused\":true}")]
    public async Task GetDisplay_DevelopmentRunWaits_GivesItsStartOrThePauseAsync(bool hasTimetable, string expected)
    {
        // Arrange
        const string RunId = "2026-12-15.1";
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromMinutes(20)),
            async root =>
            {
                StateRootPaths paths = new(root);
                await StationRig.RecordsAsync(root, StationRig.EarlierDay()).ConfigureAwait(false);
                await AtomicFile.WriteJsonAsync(paths.DevelopmentRun, PlayoutRig.Run(RunId, PlayoutRig.StartAt - TimeSpan.FromMinutes(20)), TestContext.Current.CancellationToken).ConfigureAwait(false);
                if (hasTimetable)
                {
                    await AtomicFile.WriteJsonAsync(paths.Pause, new PauseFile(PlayoutRig.StartAt - TimeSpan.FromHours(1)), TestContext.Current.CancellationToken).ConfigureAwait(false);
                }
            },
            adjust: values =>
            {
                if (!hasTimetable)
                {
                    PlayoutRig.SetBlocks(values, onAirEnd: "22:00");
                }
            },
            configure: b => b.Services.AddSingleton<Func<string, bool>>(id => id == RunId));

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.StartsWith("""{"phase":"idle",""", body, StringComparison.Ordinal);
        Assert.EndsWith(expected, body, StringComparison.Ordinal);
    }

    /// <summary>With an empty timetable there is no next start.</summary>
    [Fact]
    public async Task GetDisplay_EmptyTimetable_GivesNoStartAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            adjust: values => PlayoutRig.SetBlocks(values, onAirEnd: "22:00"));

        // Act
        string body = await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Equal("""{"phase":"idle","cue":null,"entry":null,"next_start_local":null}""", body);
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
            [Idle("2026-12-15T07:00:00"), Idle("2026-12-16T07:00:00"), Idle("2026-12-17T07:00:00")],
            [before, recorded, later]);
    }

    /// <summary>
    /// Three requests with no change of the log or the day read no line of the log again, whether they or playout read it first: each read
    /// of a line that does not parse writes one line about it.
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

        // Act
        await DisplayStateTests.ReadAsync(host);
        await DisplayStateTests.ReadAsync(host);
        await DisplayStateTests.ReadAsync(host);

        // Assert
        Assert.Single(host.Logs.Messages, m => m.Contains("skipped 1 line(s) that do not parse", StringComparison.Ordinal));
    }

    /// <summary>The body of an idle display with no programme in progress.</summary>
    private static string Idle(string next) =>
        $$"""{"phase":"idle","cue":null,"entry":null,"next_start_local":"{{next}}"}""";

    /// <summary>The <c>started</c> record of the ident of a programme.</summary>
    private static AsRunEntry Started(string programmeId, DateTimeOffset at) =>
        new(programmeId, 0, AsRunEvent.Started, EntryKind.Ident, [], at, at, null, null);
}
