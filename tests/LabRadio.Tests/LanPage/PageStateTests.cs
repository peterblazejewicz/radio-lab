// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>
/// Tests for what the page shows of the day: the block on air with its run-time fill, the list of the blocks with one state each, the next
/// start between two broadcast days, a pause, an empty timetable and a development run.
/// </summary>
public sealed class PageStateTests
{
    private const string FirstId = "2026-12-15T0700";
    private const string SecondId = "2026-12-15T0800";
    private const string LastId = "2026-12-15T0900";
    private const string PausedText = "The broadcast is paused.";
    private const string NothingPlannedText = "No broadcast is planned.";
    private static readonly string s_fillJapaneseKey = new('d', 64);
    private static readonly string s_fillEpisodeKey = new('e', 64);

    /// <summary>
    /// The page shows the units of the block on air, not those of the block before it, which has aired, nor of the one after it, which is ready.
    /// A block whose last entry has only started is still on air.
    /// </summary>
    [Fact]
    public async Task Page_BlockOnAir_ShowsItsUnitsOnlyAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync("08:30");
        RunningOrder order = LanPageRig.Programme(SecondId, At("08:00"));
        await LanPageRig.WriteAsync(host, IdentOnly(FirstId, "07:00"));
        await StateSeed.RunningOrderAsync(host.StateRoot, IdentOnly(LastId, "09:00"));
        await LanPageRig.WriteAsync(host, order);
        await StationRig.RecordsAsync(host.StateRoot, [.. order.Entries.SkipLast(1).Select(e => StationRig.Played(order, e.Index, At("08:10"))), StationRig.Started(order, order.Entries[^1].Index)]);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal(SecondId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
        Assert.Equal(["0", "1", "2", "3", "4"], Units(page));
        Assert.Empty(LanPageRig.With(page, "data-slot"));
        Assert.DoesNotContain(Paragraphs(page), p => p.StartsWith("Not on air", StringComparison.Ordinal));
    }

    /// <summary>
    /// The fill that playout added to a block stands after the units of its running order, in the order in which it began, with the texts, the
    /// audio of speech and clips, and the credits; an episode of it is on the room speaker only, and one that aired before is marked.
    /// </summary>
    /// <param name="hasOrder">Whether the block has its running order; one that is late has the fill alone.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Page_RunTimeFill_StandsAfterTheUnitsOfTheRunningOrderAsync(bool hasOrder)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync("08:30");
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(SecondId, At("08:00")));
        if (!hasOrder)
        {
            File.Delete(new StateRootPaths(host.StateRoot).RunningOrder(SecondId));
        }

        await LanPageRig.AddFillAsync(host, SecondId, [Fill(EntryKind.PairJapanese, s_fillJapaneseKey, "海が青い。", "Credit of pair 7", "7")]);
        await LanPageRig.AddFillAsync(
            host,
            SecondId,
            [Fill(EntryKind.Link, new string('c', 64), "Here is a talk.", null), Fill(EntryKind.Episode, s_fillEpisodeKey, "Second Show: Episode nine", "Second credit", "9") with { Replay = true }]);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        string[] planned = hasOrder ? ["0", "1", "2", "3", "4"] : [];
        Assert.Equal([.. planned, "100000", "100001"], Units(page));
        XElement pair = Assert.Single(LanPageRig.With(page, "data-pair"), p => p.Attribute("data-pair")!.Value == "7");
        Assert.Equal(["海が青い。", "Credit of pair 7"], pair.Elements("p").Select(p => p.Value));
        Assert.Equal("/page/audio/" + s_fillJapaneseKey, Assert.Single(pair.Elements("audio")).Attribute("src")!.Value);
        Assert.Equal("On the room speaker only: Repeat: Second Show: Episode nine. Second credit.", LanPageRig.With(page, "data-room-speaker-only")[^1].Value);
        Assert.DoesNotContain(s_fillEpisodeKey, page.ToString(), StringComparison.Ordinal);
        string credits = Assert.Single(LanPageRig.With(page, "data-credits")).Value;
        Assert.Contains("Credit of pair 7", credits, StringComparison.Ordinal);
        Assert.Contains("Podcast: Second credit", credits, StringComparison.Ordinal);
    }

    /// <summary>Each block of the day is in the list, with its planned start in local time, its parts, its shows and one state.</summary>
    [Fact]
    public async Task Page_BlocksOfTheDay_ListsEachWithItsPartsAndItsStateAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(new TrackingTimeProvider(At("05:30")), values =>
        {
            values[ProgrammeSettings.TimeZoneKey] = "Asia/Tokyo";
            values[ProgrammeSettings.OnAirEndKey] = "20:00";
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-b") with { Kind = ShowKind.Lasting, MaxItemAge = null, ShowTitle = "Tea & <Talk>" });
            DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [DirectorTestHost.PodcastShow.Id, "show-b"], Repeats: null));
            DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(9, 0), News: false, Pairs: true, ["show-b"], Repeats: null));
            DirectorTestHost.AddBlock(values, 2, new TimetableEntry(new TimeOnly(12, 0), News: false, Pairs: false, [DirectorTestHost.PodcastShow.Id], Repeats: null));
            DirectorTestHost.AddBlock(values, 3, new TimetableEntry(new TimeOnly(14, 0), News: false, Pairs: true, [], Repeats: new TimeOnly(9, 0)));
            DirectorTestHost.AddBlock(values, 4, new TimetableEntry(new TimeOnly(16, 0), News: true, Pairs: false, [], Repeats: new TimeOnly(7, 0)));
            DirectorTestHost.AddBlock(values, 5, new TimetableEntry(new TimeOnly(18, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(12, 0)));
        });
        RunningOrder onAir = LanPageRig.Programme("2026-12-15T1400", At("05:00"));
        await LanPageRig.WriteAsync(host, onAir);
        await StateSeed.RunningOrderAsync(host.StateRoot, LanPageRig.Programme("2026-12-15T1600", At("07:00")));
        await LanPageRig.AddFillAsync(host, onAir.ProgrammeId, [Fill(EntryKind.PairJapanese, s_fillJapaneseKey, "海が青い。", null, "7")]);
        await StationRig.RecordsAsync(host.StateRoot, StationRig.Played(onAir, 0, At("01:00")) with { ProgrammeId = "2026-12-15T0900", EntryIndex = 100000, Fill = true });

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal(
            [
                ("2026-12-15T0700", "ended", "07:00: news, pairs, Example Show, Tea & <Talk>; ended"),
                ("2026-12-15T0900", "filled", "09:00: pairs, Tea & <Talk>; filled"),
                ("2026-12-15T1200", "ended", "12:00: Example Show; ended"),
                ("2026-12-15T1400", "on_air", "14:00: pairs, Repeat of 09:00; on air"),
                ("2026-12-15T1600", "ready", "16:00: news, Repeat of 07:00; ready"),
                ("2026-12-15T1800", "planned", "18:00: Repeat of 12:00; planned"),
            ],
            LanPageRig.With(page, "data-block").Select(b => (b.Attribute("data-block")!.Value, b.Attribute("data-state")!.Value, b.Value)));
    }

    /// <summary>
    /// Between two broadcast days the page shows the next start in local time and no units, though the first block is ready or the last one
    /// has aired; it names no zone.
    /// </summary>
    /// <param name="now">Now, in UTC.</param>
    /// <param name="zone">The time zone of the timetable.</param>
    /// <param name="expected">The expected start.</param>
    [Theory]
    [InlineData("2026-12-15T06:30:00Z", "UTC", "2026-12-15 07:00")]
    [InlineData("2026-12-15T22:00:00Z", "UTC", "2026-12-16 07:00")]
    [InlineData("2026-12-15T11:00:00Z", "America/New_York", "2026-12-15 07:00")]
    [InlineData("2026-07-15T10:00:00Z", "America/New_York", "2026-07-15 07:00")]
    public async Task Page_BetweenTwoBroadcastDays_ShowsTheNextStartInLocalTimeAsync(string now, string zone, string expected)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(
            new TrackingTimeProvider(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)),
            values => values[ProgrammeSettings.TimeZoneKey] = zone);
        await StationRig.PlayoutIdleAsync(host);
        await StateSeed.RunningOrderAsync(host.StateRoot, LanPageRig.Programme());
        if (expected.StartsWith("2026-12-16", StringComparison.Ordinal))
        {
            await StationRig.RecordsAsync(host.StateRoot, StationRig.Started(LanPageRig.Programme()));
        }

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("before_first_programme", LanPageRig.State(page));
        Assert.Equal(expected, Assert.Single(LanPageRig.With(page, "data-slot")).Value);
        Assert.Empty(Units(page));
        Assert.DoesNotContain("UTC", page.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A block of now that is late, was given up or waits for its first entry is named with its state. The page has no units then: neither its
    /// own nor those of the block that aired before it or of the one after it that is ready.
    /// </summary>
    /// <param name="isGivenUp">Whether the block was given up; else its preparation runs.</param>
    /// <param name="hasOrder">Whether its running order is written.</param>
    /// <param name="text">The expected text.</param>
    [Theory]
    [InlineData(false, false, "Not on air: in preparation.")]
    [InlineData(true, false, "Not on air: planned.")]
    [InlineData(false, true, "Not on air: ready.")]
    public async Task Page_BlockOfNowIsNotOnAir_ShowsNoUnitsAsync(bool isGivenUp, bool hasOrder, string text)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new TrackingTimeProvider(At("08:30")),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: SetBlocks,
            configure: b => b.Services.AddSingleton<Func<string, bool>>(id => !isGivenUp && id == SecondId));
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(FirstId));
        await StateSeed.RunningOrderAsync(host.StateRoot, LanPageRig.Programme(LastId, At("09:00")));
        if (hasOrder)
        {
            await StateSeed.RunningOrderAsync(host.StateRoot, LanPageRig.Programme(SecondId, At("08:00")));
        }

        if (isGivenUp)
        {
            await StationRig.RecordsAsync(host.StateRoot, StationRig.ProgrammeSkip(SecondId, At("08:00"), AsRunReason.WorkflowFailed, At("08:00")));
        }

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("not_on_air", LanPageRig.State(page));
        Assert.Equal(SecondId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
        Assert.Contains(text, Paragraphs(page));
        Assert.Empty(Units(page));
        Assert.Empty(LanPageRig.With(page, "data-slot"));
        Assert.Empty(LanPageRig.With(page, "data-credits"));
    }

    /// <summary>
    /// A pause is on the page beside the list of the blocks, with no next start; with an empty timetable it stands alone. The empty timetable
    /// without a pause says that nothing is planned.
    /// </summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    /// <param name="isPaused">Whether the broadcast is paused.</param>
    /// <param name="state">The expected state of the page.</param>
    /// <param name="text">The expected text; null for neither of the two.</param>
    [Theory]
    [InlineData(true, false, "before_first_programme", null)]
    [InlineData(true, true, "paused", PausedText)]
    [InlineData(false, true, "paused", PausedText)]
    [InlineData(false, false, "nothing_planned", NothingPlannedText)]
    public async Task Page_PauseOrEmptyTimetable_SaysSoAsync(bool hasTimetable, bool isPaused, string state, string? text)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(At("06:30")),
            root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
            adjust: values => PlayoutRig.SetBlocks(values, "22:00", hasTimetable ? ["07:00", "08:00"] : []));
        if (isPaused)
        {
            await host.Services.GetRequiredService<BroadcastControl>().PauseAsync(TestContext.Current.CancellationToken);
        }

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal(state, LanPageRig.State(page));
        Assert.Equal(text is null ? [] : [text], Paragraphs(page).Where(p => p is PausedText or NothingPlannedText));
        Assert.Equal(hasTimetable ? [FirstId, SecondId] : [], LanPageRig.With(page, "data-block").Select(b => b.Attribute("data-block")!.Value));
        Assert.Equal(hasTimetable ? 1 : 0, page.Descendants("ul").Count());
        Assert.Equal(hasTimetable && !isPaused ? 1 : 0, LanPageRig.With(page, "data-slot").Count);
    }

    /// <summary>A block that a pause holds in its middle stays on the page as the block on air, with the pause beside it.</summary>
    [Fact]
    public async Task Page_PausedInTheMiddleOfABlock_ShowsItsUnitsAndThePauseAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync("08:30");
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(SecondId, At("08:00")));
        await host.Services.GetRequiredService<BroadcastControl>().PauseAsync(TestContext.Current.CancellationToken);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Contains(PausedText, Paragraphs(page));
        Assert.Equal(["0", "1", "2", "3", "4"], Units(page));
    }

    /// <summary>The block of a development run is the block on air, marked, with a timetable beside the pause and the list of the blocks of the day.</summary>
    /// <param name="hasTimetable">Whether there is a timetable.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_DevelopmentRun_ShowsItsBlockAsTheBlockOnAirAsync(bool hasTimetable)
    {
        // Arrange
        const string RunId = "2026-12-15.1";
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(At("06:30")), adjust: values => PlayoutRig.SetBlocks(values, "22:00", hasTimetable ? ["07:00", "08:00"] : []));
        RunningOrder order = LanPageRig.Programme(RunId);
        BroadcastControl control = host.Services.GetRequiredService<BroadcastControl>();
        if (hasTimetable)
        {
            await control.PauseAsync(TestContext.Current.CancellationToken);
        }

        Assert.NotNull(await control.TryStartRunAsync(() => Task.FromResult(PlayoutRig.Run(RunId)), TestContext.Current.CancellationToken));
        await StateSeed.RunningOrderAsync(host.StateRoot, order);
        await StationRig.RecordsAsync(host.StateRoot, StationRig.Started(order));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        XElement heading = Assert.Single(LanPageRig.With(page, "data-programme-id"));
        Assert.Equal("Programme 2026-12-15.1, development run", heading.Value);
        Assert.Equal(["0", "1", "2", "3", "4"], Units(page));
        Assert.Equal(hasTimetable ? [(FirstId, "planned"), (SecondId, "planned")] : [], LanPageRig.With(page, "data-block").Select(b => (b.Attribute("data-block")!.Value, b.Attribute("data-state")!.Value)));
        Assert.Equal(hasTimetable, Paragraphs(page).Contains(PausedText));
    }

    /// <summary>The block on air whose running order is damaged is named, without units.</summary>
    [Fact]
    public async Task Page_BlockOnAirWithoutAReadableRunningOrder_NamesTheBlockAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync("08:30");
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(SecondId, At("08:00")));
        await File.WriteAllTextAsync(new StateRootPaths(host.StateRoot).RunningOrder(SecondId), "not json", TestContext.Current.CancellationToken);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal(SecondId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
        Assert.Empty(Units(page));
    }

    /// <summary>A programme still on air after 00:00 UTC is the current programme, not the new day's state.</summary>
    [Fact]
    public async Task Page_OnAirAfterMidnight_IsTheCurrentProgrammeAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Hang();
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 0, 30, 0, TimeSpan.Zero)),
            root => StateSeed.RunningOrderAsync(root, LanPageRig.Programme(startAt: new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero))),
            runner,
            values => values[ProgrammeSettings.TimeZoneKey] = "America/New_York");
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal(LanPageRig.ProgrammeId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
    }

    /// <summary>Starts a host with blocks from 07:00, 08:00 and 09:00 UTC, the last one until 22:00.</summary>
    private static Task<DirectorTestHost> StartAsync(string now) => LanPageRig.StartAsync(new TrackingTimeProvider(At(now)), SetBlocks);

    private static void SetBlocks(IDictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00", "09:00");

    private static RunningOrderEntry Fill(EntryKind kind, string audioKey, string text, string? credit, params string[] refIds) =>
        new(0, 0, kind, audioKey, 5, 0, 0, text, credit, refIds, Fill: true);

    private static RunningOrder IdentOnly(string id, string start)
    {
        RunningOrder order = LanPageRig.Programme(id, At(start));
        return order with { Entries = [order.Entries[0]] };
    }

    private static string[] Units(XDocument page) => [.. LanPageRig.With(page, "data-unit").Select(u => u.Attribute("data-unit")!.Value)];

    private static string[] Paragraphs(XDocument page) => [.. page.Descendants("main").Elements("p").Select(p => p.Value)];

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse("2026-12-15T" + time + ":00Z", CultureInfo.InvariantCulture);
}
