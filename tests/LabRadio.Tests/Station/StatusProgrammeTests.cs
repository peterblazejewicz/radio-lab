// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>
/// The parts <c>broadcast</c> and <c>day</c> of the status over a hand-written state root (values as literals): the blocks of the day with
/// what became of them, the pause with what still runs, and a development run.
/// </summary>
public sealed class StatusProgrammeTests
{
    private const string DayId = "2026-12-15T0700";
    private const string RunId = "2026-12-15.1";
    private const string SecondRunId = "2026-12-15.2";
    private const string NotPaused = """{"state":"on_air","since":null,"running":[],"development_run":null}""";

    /// <summary>The one block of the day in each phase of the standard programme, with its reason, what is on air and the next start.</summary>
    /// <param name="phase">The phase.</param>
    /// <param name="state">The expected state of the block.</param>
    /// <param name="reason">Its expected reason, or null.</param>
    /// <param name="onAir">The expected id of the block on air, or null.</param>
    /// <param name="nextStart">The expected next start.</param>
    [Theory]
    [InlineData("not_prepared", "planned", null, null, "2026-12-15T07:00:00+00:00")]
    [InlineData("preparing", "in_preparation", null, null, "2026-12-15T07:00:00+00:00")]
    [InlineData("waiting_to_air", "ready", null, null, "2026-12-15T07:00:00+00:00")]
    [InlineData("airing", "on_air", null, DayId, "2026-12-16T07:00:00+00:00")]
    [InlineData("ended", "on_air", null, DayId, "2026-12-16T07:00:00+00:00")]
    [InlineData("skipped", "planned", "hard_out", null, "2026-12-16T07:00:00+00:00")]
    public async Task Status_OneBlockADay_GivesItsStateAsync(string phase, string state, string? reason, string? onAir, string nextStart)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync(phase);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        JsonElement day = reply.GetProperty("day");
        JsonElement block = Assert.Single(day.GetProperty("blocks").EnumerateArray());
        Assert.Equal((DayId, state, reason), (block.GetProperty("id").GetString(), block.GetProperty("state").GetString(), block.GetProperty("reason").GetString()));
        Assert.Equal((onAir, nextStart), (day.GetProperty("on_air").GetString(), day.GetProperty("next_start_at").GetString()));
        Assert.Equal(NotPaused, reply.GetProperty("broadcast").GetRawText());
    }

    /// <summary>
    /// At 08:30 of a day with three blocks: the first one was given up and bridged by 1260.5 s of fill up to 07:21:00.5, the second one has had
    /// 600 s of fill and then nothing, the last one repeats the first one. The silence between the first two has a record, that of now has none.
    /// </summary>
    [Fact]
    public async Task Status_DayOfSeveralBlocks_GivesEveryBlockAndTheTimesFilledAndSilentAsync()
    {
        // Arrange
        const string SecondId = "2026-12-15T0800";
        DateTimeOffset start = PlayoutRig.StartAt;
        DateTimeOffset firstEnd = start.AddSeconds(1260.5);
        DateTimeOffset second = start.AddHours(1);
        using TrackingTimeProvider time = new(start.AddMinutes(90));
        using DirectorTestHost host = await StationRig.StartAsync(
            time,
            root => StationRig.RecordsAsync(
                root,
                [
                    StationRig.ProgrammeSkip(DayId, start, AsRunReason.PreparationTimeout, start),
                    .. Fill(DayId, start, firstEnd),
                    StationRig.Silence(DayId, firstEnd) with { Seconds = 2339.5 },
                    StationRig.ProgrammeSkip(SecondId, second, AsRunReason.WorkflowFailed, second),
                    .. Fill(SecondId, second, second.AddMinutes(10)),
                ]),
            adjust: values =>
            {
                DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null });
                DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(8, 0), News: false, Pairs: true, ["show-a"], Repeats: null));
                DirectorTestHost.AddBlock(values, 2, new TimetableEntry(new TimeOnly(15, 0), News: true, Pairs: false, [], Repeats: new TimeOnly(7, 0)));
            });
        await StationRig.PlayoutIdleAsync(host);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal(
            """{"date":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","end_at":"2026-12-15T22:00:00+00:00","on_air":"2026-12-15T0800","next_start_at":"2026-12-15T15:00:00+00:00","filled_seconds":1860.5,"silent_seconds":3539.5,"blocks":["""
            + """{"id":"2026-12-15T0700","start_at":"2026-12-15T07:00:00+00:00","end_at":"2026-12-15T08:00:00+00:00","news":true,"pairs":true,"shows":["radio-podcast-en"],"repeats":null,"state":"filled","reason":"preparation_timeout","filled_seconds":1260.5,"segments":null},"""
            + """{"id":"2026-12-15T0800","start_at":"2026-12-15T08:00:00+00:00","end_at":"2026-12-15T15:00:00+00:00","news":false,"pairs":true,"shows":["show-a"],"repeats":null,"state":"on_air","reason":"workflow_failed","filled_seconds":600,"segments":null},"""
            + """{"id":"2026-12-15T1500","start_at":"2026-12-15T15:00:00+00:00","end_at":"2026-12-15T22:00:00+00:00","news":true,"pairs":false,"shows":[],"repeats":"2026-12-15T0700","state":"planned","reason":null,"filled_seconds":0,"segments":null}]}""",
            reply.GetProperty("day").GetRawText());
    }

    /// <summary>Before its first block and after its last one the day is still that of now, with nothing on air.</summary>
    /// <param name="hour">The hour of now, in UTC.</param>
    /// <param name="state">The expected state of both blocks.</param>
    /// <param name="nextStart">The expected next start.</param>
    [Theory]
    [InlineData(6, "planned", "2026-12-15T07:00:00+00:00")]
    [InlineData(22, "ended", "2026-12-16T07:00:00+00:00")]
    public async Task Status_BeforeOrAfterTheBlocks_GivesTheDayOfNowAsync(int hour, string state, string nextStart)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, hour, 0, 0, TimeSpan.Zero)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"));

        // Act
        JsonElement day = (await StationRig.StatusAsync(host)).GetProperty("day");

        // Assert
        Assert.Equal(("2026-12-15", nextStart), (day.GetProperty("date").GetString(), day.GetProperty("next_start_at").GetString()));
        Assert.Equal(JsonValueKind.Null, day.GetProperty("on_air").ValueKind);
        Assert.Equal([DayId, "2026-12-15T0800"], day.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("id").GetString()));
        Assert.All(day.GetProperty("blocks").EnumerateArray(), b => Assert.Equal(state, b.GetProperty("state").GetString()));
    }

    /// <summary>
    /// The broadcast before a pause, in it and after it. In the pause it names its start and each kind of work that still runs once, and there
    /// is no next start; outside a pause it names no work, also while some runs. With an empty timetable there is no day.
    /// </summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    /// <param name="notPaused">The expected state outside the pause.</param>
    [Theory]
    [InlineData(true, "on_air")]
    [InlineData(false, "none")]
    public async Task Status_Pause_NamesWhatStillRunsAsync(bool hasTimetable, string notPaused)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values => SetTimetable(values, hasTimetable));
        BroadcastControl control = host.Services.GetRequiredService<BroadcastControl>();
        BroadcastWork[] work = [BroadcastWork.Download, BroadcastWork.Preparation, BroadcastWork.Preparation, BroadcastWork.Entry];
        Assert.All(work, w => Assert.True(control.TryBegin(w)));

        // Act
        JsonElement before = await StationRig.StatusAsync(host);
        await control.PauseAsync(TestContext.Current.CancellationToken);
        JsonElement pausing = await StationRig.StatusAsync(host);
        Array.ForEach(work, control.End);
        JsonElement paused = await StationRig.StatusAsync(host);
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        JsonElement after = await StationRig.StatusAsync(host);

        // Assert
        string outside = $$"""{"state":"{{notPaused}}","since":null,"running":[],"development_run":null}""";
        Assert.Equal(
            [
                outside,
                """{"state":"pausing","since":"2026-12-15T06:00:00+00:00","running":["entry","preparation","download"],"development_run":null}""",
                """{"state":"paused","since":"2026-12-15T06:00:00+00:00","running":[],"development_run":null}""",
                outside,
            ],
            new[] { before, pausing, paused, after }.Select(r => r.GetProperty("broadcast").GetRawText()));
        string? next = hasTimetable ? "2026-12-15T07:00:00+00:00" : null;
        Assert.Equal([next, null, null, next], new[] { before, pausing, paused, after }.Select(NextStartOf));
        Assert.Equal(hasTimetable ? JsonValueKind.Object : JsonValueKind.Null, before.GetProperty("day").ValueKind);
    }

    /// <summary>
    /// A development run gives its blocks in the form of those of the day, with its own segments; the block on air is that of the run. Without
    /// a timetable the broadcast is not paused for it.
    /// </summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    /// <param name="state">The start of the expected broadcast.</param>
    [Theory]
    [InlineData(true, """{"state":"paused","since":"2026-12-15T06:34:00+00:00",""")]
    [InlineData(false, """{"state":"none","since":null,""")]
    public async Task Status_DevelopmentRun_GivesItsBlocksAsync(bool hasTimetable, string state)
    {
        // Arrange
        DateTimeOffset now = PlayoutRig.StartAt.AddMinutes(-26);
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(now),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values => SetTimetable(values, hasTimetable));
        BroadcastControl control = host.Services.GetRequiredService<BroadcastControl>();
        if (hasTimetable)
        {
            await control.PauseAsync(TestContext.Current.CancellationToken);
        }

        DevelopmentRun run = new(now, Minutes: 10, FeedId: null, [new RunBlock(RunId, now.AddMinutes(1), now.AddMinutes(11)), new RunBlock(SecondRunId, now.AddMinutes(11), now.AddMinutes(21))]);
        Assert.NotNull(await control.TryStartRunAsync(() => Task.FromResult(run), TestContext.Current.CancellationToken));
        SegmentSummary summary = new(SecondRunId, [new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, null)]);
        await new SegmentSummaryStore(new StateRootPaths(host.StateRoot)).WriteAsync(summary, TestContext.Current.CancellationToken);
        await StationRig.RecordsAsync(host.StateRoot, StationRig.Started(StationRig.Order with { ProgrammeId = RunId }));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal(
            state + "\"running\":[],\"development_run\":["
            + """{"id":"2026-12-15.1","start_at":"2026-12-15T06:35:00+00:00","end_at":"2026-12-15T06:45:00+00:00","news":true,"pairs":true,"shows":["radio-podcast-en"],"repeats":null,"state":"on_air","reason":null,"filled_seconds":0,"segments":null},"""
            + """{"id":"2026-12-15.2","start_at":"2026-12-15T06:45:00+00:00","end_at":"2026-12-15T06:55:00+00:00","news":true,"pairs":true,"shows":["radio-podcast-en"],"repeats":null,"state":"planned","reason":null,"filled_seconds":0,"segments":"""
            + """[{"kind":"news","status":"omitted","reason":"no_items"}]}]}""",
            reply.GetProperty("broadcast").GetRawText());
        JsonElement day = reply.GetProperty("day");
        Assert.Equal(hasTimetable ? (RunId, "planned") : (null, null), day.ValueKind == JsonValueKind.Null ? (null, null) : (day.GetProperty("on_air").GetString(), day.GetProperty("blocks")[0].GetProperty("state").GetString()));
    }

    /// <summary>The two records of one entry of the fill order that played.</summary>
    private static AsRunEntry[] Fill(string blockId, DateTimeOffset startAt, DateTimeOffset endAt)
    {
        AsRunEntry started = new(blockId, RunningOrder.FillIndexBase, AsRunEvent.Started, EntryKind.Episode, [], startAt, startAt, null, null, Fill: true);
        return [started, started with { Event = AsRunEvent.Ended, At = endAt, Outcome = AsRunOutcome.Played }];
    }

    private static void SetTimetable(IDictionary<string, string?> values, bool hasTimetable)
    {
        if (!hasTimetable)
        {
            PlayoutRig.SetBlocks(values, onAirEnd: "22:00");
        }
    }

    private static string? NextStartOf(JsonElement reply) =>
        reply.GetProperty("day") is { ValueKind: JsonValueKind.Object } day ? day.GetProperty("next_start_at").GetString() : null;
}
