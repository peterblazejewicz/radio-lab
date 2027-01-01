// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the stock of episodes that have not aired: when it downloads, which episode, and when it stops. The timetable has one
/// block for each day, prepared from 06:45, from 07:00 to 22:00. Unless a test says otherwise, the time is 05:00, before that
/// preparation; the feed list has two lasting shows, which have played, after the dated one; and the test itself makes each look of
/// the stock, on a host without its daily scheduler. An episode with a lower number is newer. A download may take 20 s, a third of the
/// podcast budget, and as much time is kept for the measuring.
/// </summary>
public sealed class EpisodeStockTests
{
    private const string PathPrefix = "/episodes/";
    private const string HoursKey = "LabRadio:Archive:StockHours";
    private const string DownloadsKey = "LabRadio:Archive:StockDownloadsPerDay";
    private const string TriggerRoute = "/control/prepare";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_lastPreparation = new(2026, 12, 14, 6, 50, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = new(2026, 12, 15, 7, 40, 0, TimeSpan.Zero);

    /// <summary>The time between two looks; no other timer of a host at rest is due after a minute.</summary>
    private static readonly TimeSpan s_interval = TimeSpan.FromMinutes(1);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");

    /// <summary>
    /// With one hour as the limit and 3500 s in stock, two episodes of 60 s are downloaded, the newest first, one for each look; then the
    /// stock is full.
    /// </summary>
    [Fact]
    [Skill("fill_stock", typeof(EpisodeStock))]
    public async Task LookAsync_StockReachesItsHours_StopsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[HoursKey] = "1");
        await SeedAsync(rig, s_showA, Stored(rig, 9, s_showA) with { Seconds = 3500 }, Unrequested(rig, 2, s_showA), Unrequested(rig, 1, s_showA), Unrequested(rig, 3, s_showA));
        EpisodeStock stock = Stock(rig);

        // Act
        List<int> afterEachLook = [];
        for (int look = 0; look < 4; look++)
        {
            await stock.LookAsync(TestContext.Current.CancellationToken);
            afterEachLook.Add(Requested(rig).Count);
        }

        // Assert
        Assert.Equal([1, 2, 2, 2], afterEachLook);
        Assert.Equal(["1", "2"], Requested(rig));
        IReadOnlyList<EpisodeRecord> episodes = await rig.StoredEpisodesAsync(s_showA.Id);
        Assert.All(episodes.Where(e => e.EpisodeId is "https://podcast.example/episodes/1" or "https://podcast.example/episodes/2"), e =>
        {
            Assert.Equal((s_now, 60), (e.RequestedAt, e.Seconds));
            Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", e.Sha256 + ".mp3")));
        });
    }

    /// <summary>
    /// The downloads of a day end at their number. A request of any show on the same UTC day counts, also that of a preparation; one of
    /// the day before does not.
    /// </summary>
    /// <param name="earlier">The time of an earlier request of the dated show.</param>
    /// <param name="expected">The downloads for the stock.</param>
    [Theory]
    [InlineData("2026-12-14T23:59:59Z", 2)]
    [InlineData("2026-12-15T00:00:00Z", 1)]
    [InlineData("2026-12-15T04:00:00Z", 1)]
    public async Task LookAsync_DownloadsOfTheDayReached_StopsAsync(string earlier, int expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[DownloadsKey] = "2");
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Unrequested(rig, 2, s_showA), Unrequested(rig, 3, s_showA));
        await rig.SeedEpisodesAsync(rig.Episode(8) with { RequestedAt = DateTimeOffset.Parse(earlier, CultureInfo.InvariantCulture) });

        // Act
        await LookAsync(Stock(rig), 4);

        // Assert
        Assert.Equal(expected, Requested(rig).Count);
    }

    /// <summary>
    /// The end of a block does not start the count of the day again: of three downloads a day, the requests before and at the end of the
    /// block at 07:40 leave one.
    /// </summary>
    /// <param name="end">The record of the programme.</param>
    [Theory]
    [InlineData("sign-off")]
    [InlineData("programme")]
    public async Task LookAsync_RequestsAroundTheEndOfABlock_CountForTheDayAsync(string end)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[DownloadsKey] = "3", s_now.AddHours(3));
        await EndAsync(rig, end);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Unrequested(rig, 2, s_showA), Unrequested(rig, 3, s_showA));
        await rig.SeedEpisodesAsync(rig.Episode(8) with { RequestedAt = s_end.AddSeconds(-1) }, rig.Episode(9) with { RequestedAt = s_end });

        // Act
        await LookAsync(Stock(rig), 3);

        // Assert
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>
    /// While the store of any configured show is damaged, neither the requests of the day nor the stock is known, so nothing is downloaded;
    /// the damage is not logged again at each look.
    /// </summary>
    /// <param name="feedId">The feed id of the show.</param>
    [Theory]
    [InlineData(EpisodeStoreSeed.FeedId)]
    [InlineData("show-b")]
    public async Task LookAsync_StoreDamaged_DownloadsNothingAsync(string feedId)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, feedId);
        await File.WriteAllTextAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(feedId), "{", TestContext.Current.CancellationToken);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        EpisodeStock stock = Stock(rig);

        // Act
        await LookAsync(stock, 1);
        int logged = rig.Host.Logs.Messages.Count(m => m.Contains("is unreadable", StringComparison.Ordinal));
        await LookAsync(stock, 2);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(logged, rig.Host.Logs.Messages.Count(m => m.Contains("is unreadable", StringComparison.Ordinal)));
    }

    /// <summary>0 hours and 0 downloads a day each turn the stock off.</summary>
    /// <param name="key">The setting that is 0.</param>
    [Theory]
    [InlineData(HoursKey)]
    [InlineData(DownloadsKey)]
    public async Task LookAsync_SettingIsZero_DownloadsNothingAsync(string key)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[key] = "0");
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));

        // Act
        await LookAsync(Stock(rig), 2);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// Of two shows of the same blocks the one with the fewer stored seconds comes first; with as many, the one whose turn it is, which
    /// aired longest ago; its newest episode that was never requested is taken. Stored episodes that aired or that failed in two
    /// programmes are no stock.
    /// </summary>
    [Fact]
    public async Task LookAsync_TwoShows_FillsTheOneWithTheFewestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        EpisodeRecord aired = Stored(rig, 20, s_showB);
        EpisodeRecord failedTwice = Stored(rig, 21, s_showB);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Unrequested(rig, 3, s_showA), Unrequested(rig, 5, s_showA), Stored(rig, 10, s_showA));
        await SeedAsync(rig, s_showB, aired, failedTwice, Unrequested(rig, 4, s_showB), Unrequested(rig, 2, s_showB));
        await PlayedAsync(rig, "2026-12-08", s_showB, failedTwice, AsRunOutcome.Failed);
        await PlayedAsync(rig, "2026-12-09", s_showB, failedTwice, AsRunOutcome.Failed);
        await PlayedAsync(rig, "2026-12-10", s_showA, Stored(rig, 11, s_showA));
        await PlayedAsync(rig, "2026-12-11", s_showB, aired);

        // Act
        await LookAsync(Stock(rig), 4);

        // Assert
        Assert.Equal(["2", "1", "4", "3"], Requested(rig));
    }

    /// <summary>
    /// The first show is in a block of 3 hours with the second one and alone in a block of 5 hours, so a block has 3.25 hours for it on
    /// average and 1.5 hours for the second one; the block that repeats has no show. The show whose stored seconds cover the fewest of
    /// its blocks comes first, also when it has more episodes in stock or more seconds than the other one.
    /// </summary>
    /// <param name="secondsOfEach">The seconds of each of the two stored episodes of the first show; the second show has 700 s in one.</param>
    /// <param name="expected">The episode that is requested.</param>
    [Theory]
    [InlineData(600, "1")]
    [InlineData(1000, "2")]
    public async Task LookAsync_ShowWithTheFewestCoveredBlocks_IsFilledFirstAsync(double secondsOfEach, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => AddBlocks(values, [s_showA.Id, s_showB.Id], [s_showA.Id]));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Stored(rig, 10, s_showA) with { Seconds = secondsOfEach }, Stored(rig, 11, s_showA) with { Seconds = secondsOfEach });
        await SeedAsync(rig, s_showB, Unrequested(rig, 2, s_showB), Stored(rig, 12, s_showB) with { Seconds = 700 });

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal([expected], Requested(rig));
    }

    /// <summary>A lasting show that no block of the timetable names gets no download, though it has nothing in stock.</summary>
    [Fact]
    public async Task LookAsync_ShowThatNoBlockNames_IsNotStockedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => AddBlocks(values, [s_showA.Id], [s_showA.Id]));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Stored(rig, 10, s_showA));
        await SeedAsync(rig, s_showB, Unrequested(rig, 2, s_showB));

        // Act
        await LookAsync(Stock(rig), 3);

        // Assert
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>
    /// The newest episode of a show states 4 hours. It is taken when a block of its show is as long as that, though another block of the
    /// show is shorter; else it is passed over, though a block of another show could hold it.
    /// </summary>
    /// <param name="shortShow">The shows of the block of 3 hours, from 07:00; its episodes are those of the second show.</param>
    /// <param name="longShow">The show of the block of 5 hours, from 10:00.</param>
    /// <param name="expected">The episode that is requested.</param>
    [Theory]
    [InlineData("show-b", "show-a", "2")]
    [InlineData("show-a", "show-b", "1")]
    [InlineData("show-b", "show-b", "1")]
    public async Task LookAsync_LongEpisode_IsTakenOnlyWhenABlockOfItsShowHoldsItAsync(string shortShow, string longShow, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => AddBlocks(values, [shortShow], [longShow]));
        await SeedAsync(rig, s_showB, Unrequested(rig, 1, s_showB) with { FeedSeconds = 4 * 3600 }, Unrequested(rig, 2, s_showB));

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal([expected], Requested(rig));
    }

    /// <summary>
    /// The block of 15 hours keeps 3 minutes free besides an episode: the newest one is taken when it states all of the other time, and
    /// passed over when it states one second more.
    /// </summary>
    /// <param name="seconds">The stated length of the newest episode.</param>
    /// <param name="expected">The episode that is requested.</param>
    [Theory]
    [InlineData((15 * 3600) - 180, "1")]
    [InlineData((15 * 3600) - 179, "2")]
    public async Task LookAsync_EpisodeAsLongAsTheBlock_LeavesTheAllowanceFreeAsync(int seconds, string expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA) with { FeedSeconds = seconds }, Unrequested(rig, 2, s_showA));

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal([expected], Requested(rig));
    }

    /// <summary>With an empty timetable there is no stock.</summary>
    [Fact]
    public async Task LookAsync_EmptyTimetable_DownloadsNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values =>
            {
                AddShows(values);
                foreach (string key in values.Keys.Where(k => k.StartsWith("LabRadio:Timetable:", StringComparison.Ordinal)).ToArray())
                {
                    values.Remove(key);
                }

                values["LabRadio:Timetable"] = string.Empty;
            },
            now: s_now);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>In a pause of the broadcast the stock starts no download, and after the resume it does.</summary>
    [Fact]
    public async Task LookAsync_Paused_DownloadsNothingUntilTheResumeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        EpisodeStock stock = Stock(rig);
        await control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        await LookAsync(stock, 1);
        List<string> paused = Requested(rig);
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        await LookAsync(stock, 1);

        // Assert
        Assert.Empty(paused);
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>The stock is filled while a block is on air: its running order is there and its first entry has ended.</summary>
    [Fact]
    public async Task LookAsync_BlockOnAir_DownloadsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: s_now.AddHours(3));
        await EndAsync(rig, "started");
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>While a preparation runs no download starts, also long before the next preparation; after it one does.</summary>
    [Fact]
    public async Task LookAsync_PreparationRuns_DownloadsNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        EpisodeStock stock = Stock(rig);
        Assert.True(control.TryBegin(BroadcastWork.Preparation));

        // Act
        await LookAsync(stock, 1);
        List<string> meanwhile = Requested(rig);
        control.End(BroadcastWork.Preparation);
        await LookAsync(stock, 1);

        // Assert
        Assert.Empty(meanwhile);
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>Two downloads never run at once: a look during a download starts none.</summary>
    [Fact]
    public async Task LookAsync_DuringADownload_StartsNoSecondOneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }), Unrequested(rig, 2, s_showA));
        EpisodeStock stock = Stock(rig);
        Task look = stock.LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);

        // Act
        await LookAsync(stock, 1);
        List<string> meanwhile = Requested(rig);
        body.SetResult();
        await look.ConfigureAwait(true);

        // Assert
        Assert.Equal(["1"], meanwhile);
    }

    /// <summary>
    /// A download that hangs, started at the last moment before the next preparation, delays nothing: an entry can begin meanwhile, and
    /// the download is cut after its time limit, before the preparation is due, which then has the turn to download.
    /// </summary>
    [Fact]
    public async Task LookAsync_DownloadHangs_DelaysNoEntryAndNoPreparationAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: new DateTimeOffset(2026, 12, 15, 6, 44, 20, TimeSpan.Zero));
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        SemaphoreSlim turn = rig.Services.GetRequiredService<CallLocks>().Enclosures;
        Task look = Stock(rig).LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);

        // Act
        bool entryBegins = control.TryBegin(BroadcastWork.Entry);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20));
        await look.ConfigureAwait(true);

        // Assert
        body.SetResult();
        Assert.True(entryBegins);
        Assert.Equal(1, turn.CurrentCount);
        Assert.True(rig.Time.GetUtcNow() < new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
    }

    /// <summary>
    /// No download starts while a preparation is due, nor one that could still run at the start of the next preparation or whose file
    /// could still be measured then. The preparation of a block is done with its running order or with a record of the whole programme; a
    /// block that has passed needs none. A running order that cannot be read stops the download, as it stops every removal.
    /// </summary>
    /// <param name="now">The time.</param>
    /// <param name="end">The record of the programme of 2026-12-15, if any.</param>
    /// <param name="expected">The number of downloads.</param>
    [Theory]
    [InlineData("2026-12-15T06:44:20Z", "", 1)]
    [InlineData("2026-12-15T06:44:21Z", "", 0)]
    [InlineData("2026-12-15T06:45:00Z", "", 0)]
    [InlineData("2026-12-15T08:00:00Z", "", 0)]
    [InlineData("2026-12-15T08:00:00Z", "started", 1)]
    [InlineData("2026-12-15T08:00:00Z", "sign-off", 1)]
    [InlineData("2026-12-15T08:00:00Z", "no sign-off", 1)]
    [InlineData("2026-12-15T08:00:00Z", "unreadable order", 0)]
    [InlineData("2026-12-15T08:00:00Z", "programme", 1)]
    [InlineData("2026-12-15T08:00:00Z", "development", 0)]
    [InlineData("2026-12-15T21:59:59Z", "", 0)]
    [InlineData("2026-12-15T22:00:00Z", "", 1)]
    [InlineData("2026-12-16T06:44:21Z", "sign-off", 0)]
    public async Task LookAsync_TimeOfTheDay_DownloadsBetweenPreparationsAsync(string now, string end, int expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        await EndAsync(rig, end);

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal(expected, Requested(rig).Count);
    }

    /// <summary>
    /// With two blocks a day, each one that has not passed needs its preparation done: a record of one of them alone starts no download
    /// while the other one is due.
    /// </summary>
    /// <param name="now">The time.</param>
    /// <param name="skipped">The block with a block-level record.</param>
    /// <param name="expected">The number of downloads.</param>
    [Theory]
    [InlineData("2026-12-15T20:59:59Z", "2026-12-15T0700", 0)]
    [InlineData("2026-12-15T20:59:59Z", "2026-12-15T2100", 0)]
    [InlineData("2026-12-15T21:00:00Z", "2026-12-15T2100", 1)]
    public async Task LookAsync_TwoBlocksADay_WaitsForBothPreparationsAsync(string now, string skipped, int expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(
            values => DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(21, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(7, 0))),
            DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        AsRunEntry record = new(skipped, null, AsRunEvent.Ended, EntryKind.Programme, [], s_end, s_end, AsRunOutcome.Skipped, AsRunReason.PreparationFailed);
        await JsonLines.AppendAsync(new StateRootPaths(rig.Host.StateRoot).AsRun, record, TestContext.Current.CancellationToken);

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Equal(expected, Requested(rig).Count);
    }

    /// <summary>
    /// A silence in the time of a block is neither the end of the block nor its preparation, so the block is still the next one: its preparation
    /// is due and nothing is downloaded.
    /// </summary>
    [Fact]
    public async Task LookAsync_SilenceOfABlockWithoutARunningOrder_WaitsForItsPreparationAsync()
    {
        // Arrange
        DateTimeOffset now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        using ProgrammeRig rig = await StartAsync(now: now);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        await StationRig.RecordsAsync(rig.Host.StateRoot, StationRig.Silence("2026-12-15T0700", now.AddMinutes(-20)));

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Empty(Requested(rig));
    }

    /// <summary>
    /// A restart in the middle of a download sends no second request for the episode, and the request still counts for the day: with two
    /// downloads a day the next start takes one more episode.
    /// </summary>
    [Fact]
    public async Task LookAsync_RestartInADownload_RequestsTheEpisodeOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[DownloadsKey] = "2");
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }), Unrequested(rig, 2, s_showA), Unrequested(rig, 3, s_showA));
        Task cut = Stock(rig).LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);

        // Act
        using ProgrammeRig restarted = await rig.RestartOnCopyAsync(s_now.AddMinutes(1));
        await LookAsync(Stock(restarted), 3);

        // Assert
        Assert.False(cut.IsCompleted);
        Assert.Equal(["1", "2"], Requested(rig));
        body.SetResult();
        await cut.ConfigureAwait(true);
    }

    /// <summary>
    /// The dated show and a lasting show of which no run has played an episode get no download; after a play in a development run the
    /// lasting show gets one.
    /// </summary>
    [Fact]
    public async Task LookAsync_DatedShowAndShowThatNeverPlayed_GetNoDownloadAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        File.Delete(new StateRootPaths(rig.Host.StateRoot).AsRun);
        await rig.SeedEpisodesAsync(rig.Episode(8));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        EpisodeStock stock = Stock(rig);

        // Act
        await LookAsync(stock, 2);
        int before = rig.Enclosures.Requests.Count;
        await PlayedAsync(rig, "2026-12-14.1", s_showA, rig.Episode(30, show: s_showA));
        await LookAsync(stock, 2);

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>The stored episodes of a lasting show that has never played count towards the hours: they fill the stock, so another show gets no download.</summary>
    [Fact]
    public async Task LookAsync_StockOfAShowThatNeverPlayed_CountsTowardsTheHoursAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[HoursKey] = "1");
        File.Delete(new StateRootPaths(rig.Host.StateRoot).AsRun);
        await PlayedAsync(rig, "2026-12-14.1", s_showA, rig.Episode(30, show: s_showA));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        await SeedAsync(rig, s_showB, Stored(rig, 10, s_showB) with { Seconds = 3600 });

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// While an episode is downloaded a pause names the download, and a development run is refused as busy; afterwards one can start.
    /// </summary>
    [Fact]
    public async Task LookAsync_WhileItDownloads_NoDevelopmentRunStartsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: s_now.AddHours(3));
        await EndAsync(rig, "sign-off");
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }));

        // Act
        Task look = Stock(rig).LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);
        PausedBroadcast paused = await rig.Services.GetRequiredService<BroadcastControl>().PauseAsync(TestContext.Current.CancellationToken);
        using HttpResponseMessage response = await rig.Host.PostAsync(TriggerRoute);
        body.SetResult();
        await look.ConfigureAwait(true);

        // Assert
        Assert.Equal([BroadcastWork.Download], paused.Running);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("""{"outcome":"busy"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await PlayoutRig.StartRunAsync(rig.Services.GetRequiredService<BroadcastControl>(), PlayoutRig.Run("2026-12-15.1"));
    }

    /// <summary>During a development run the stock does nothing, and the run stays on.</summary>
    [Fact]
    public async Task LookAsync_DevelopmentRunOn_DoesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        DevelopmentRun run = PlayoutRig.Run("2026-12-15.1");
        await PlayoutRig.StartRunAsync(control, run);

        // Act
        await LookAsync(Stock(rig), 1);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(run, control.DevelopmentRun);
    }

    /// <summary>While a preparation downloads an episode the stock starts no download, and the next look after it does.</summary>
    [Fact]
    public async Task LookAsync_PreparationDownloads_LooksAgainLaterAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        SemaphoreSlim turn = rig.Services.GetRequiredService<CallLocks>().Enclosures;
        EpisodeStock stock = Stock(rig);
        await turn.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        await LookAsync(stock, 1);
        List<string> meanwhile = Requested(rig);
        turn.Release();
        await LookAsync(stock, 1);

        // Assert
        Assert.Empty(meanwhile);
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>While the stock downloads an episode no preparation has the turn to download one; afterwards the turn is free.</summary>
    [Fact]
    public async Task LookAsync_WhileItDownloads_HasTheTurnAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }));
        SemaphoreSlim turn = rig.Services.GetRequiredService<CallLocks>().Enclosures;

        // Act
        Task look = Stock(rig).LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);
        int freeTurns = turn.CurrentCount;
        body.SetResult();
        await look.ConfigureAwait(true);

        // Assert
        Assert.Equal((0, 1), (freeTurns, turn.CurrentCount));
        Assert.Single(EpisodeFiles(rig));
    }

    /// <summary>
    /// After the storage limit was lowered, the first look between two preparations removes aired files until the limit holds, also with
    /// the stock off; while a preparation is due nothing goes.
    /// </summary>
    /// <param name="now">The time.</param>
    /// <param name="end">The record of the programme of 2026-12-15, if any.</param>
    /// <param name="left">The number of files that stay.</param>
    [Theory]
    [InlineData("2026-12-15T05:00:00Z", "", 2)]
    [InlineData("2026-12-15T08:00:00Z", "", 3)]
    [InlineData("2026-12-15T08:00:00Z", "sign-off", 2)]
    public async Task LookAsync_LimitLowered_TrimsBetweenPreparationsAsync(string now, string end, int left)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(Small, DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));
        EpisodeRecord[] episodes = await SeedLargeAsync(rig, airedCount: 3);
        await EndAsync(rig, end);

        // Act
        await LookAsync(Stock(rig), 2);

        // Assert
        Assert.Equal(episodes.Skip(3 - left).Select(e => e.Sha256 + ".mp3").Order(StringComparer.Ordinal), EpisodeFiles(rig));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A trim that could remove no more, because the other files have not aired, is made again after the next programme, in which one aired.
    /// </summary>
    [Fact]
    public async Task LookAsync_StillOverTheLimit_TrimsAgainAfterTheNextProgrammeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(Small);
        EpisodeRecord[] episodes = await SeedLargeAsync(rig, airedCount: 0);
        EpisodeStock stock = Stock(rig);
        await LookAsync(stock, 2);
        int before = EpisodeFiles(rig).Count;

        // Act
        await PlayedAsync(rig, "2026-12-15T0700", s_showA, episodes[1]);
        await EndAsync(rig, "sign-off");
        rig.Time.Advance(TimeSpan.FromHours(3));
        await LookAsync(stock, 1);

        // Assert
        Assert.Equal(3, before);
        Assert.Equal(new[] { episodes[0], episodes[2] }.Select(e => e.Sha256 + ".mp3").Order(StringComparer.Ordinal), EpisodeFiles(rig));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Archive over its limit: ", StringComparison.Ordinal));
    }

    /// <summary>With no room for an episode of the size limit no request is sent, and the refusal is logged once and not at each look.</summary>
    [Fact]
    public async Task LookAsync_NoRoom_SendsNoRequestAndLogsOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values =>
        {
            Small(values);
            values["LabRadio:Archive:MaxBytes"] = "3145728";
            values[HoursKey] = "24";
        });
        await SeedLargeAsync(rig, airedCount: 0);
        await SeedAsync(rig, s_showB, Unrequested(rig, 1, s_showB));

        // Act
        await LookAsync(Stock(rig), 3);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("No room for a download: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A host that stopped is asked for no other episode, and its show, which has the fewest episodes in stock, does not keep the other show
    /// from being filled.
    /// </summary>
    [Fact]
    public async Task LookAsync_HostStopped_FillsTheOtherShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Status(403)), Unrequested(rig, 3, s_showA));
        await SeedAsync(rig, s_showB, Stored(rig, 10, s_showB), Unrequested(rig, 2, s_showB), Unrequested(rig, 4, s_showB));

        // Act
        await LookAsync(Stock(rig), 5);

        // Assert
        Assert.Equal(["1", "2", "4"], Requested(rig));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Enclosure host stopped earlier", StringComparison.Ordinal));
    }

    /// <summary>
    /// An episode whose path robots.txt disallows is tried once and not again at the next looks: the next episode on its host and then the
    /// other show get their downloads.
    /// </summary>
    [Fact]
    public async Task LookAsync_RobotsDisallowsOnePath_GoesOnWithOtherEpisodesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Enclosures.Robots = "User-agent: *\nDisallow: /episodes/1.mp3\n";
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Unrequested(rig, 3, s_showA));
        await SeedAsync(rig, s_showB, Stored(rig, 10, s_showB), Unrequested(rig, 2, s_showB));

        // Act
        await LookAsync(Stock(rig), 4);

        // Assert
        Assert.Equal(["3", "2"], Requested(rig));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("robots.txt does not allow the enclosure path", StringComparison.Ordinal));
    }

    /// <summary>
    /// A host that refused is not asked again after its hold has ended, but only after the next programme.
    /// </summary>
    [Fact]
    public async Task LookAsync_HostRefused_IsAskedAgainAfterTheNextProgrammeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Status(503) with { RetryAfter = "3600" }), Unrequested(rig, 2, s_showA));
        EpisodeStock stock = Stock(rig);
        await LookAsync(stock, 2);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(90));
        await LookAsync(stock, 1);
        List<string> before = Requested(rig);
        rig.Time.Advance(TimeSpan.FromMinutes(90));
        await EndAsync(rig, "sign-off");
        await LookAsync(stock, 1);

        // Assert
        Assert.Equal(["1"], before);
        Assert.Equal(["1", "2"], Requested(rig));
    }

    /// <summary>With no meter available no request is sent.</summary>
    [Fact]
    public async Task LookAsync_MeterNotAvailable_DownloadsNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(meter: new FakeEpisodeMeter(isAvailable: false));
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));

        // Act
        await LookAsync(Stock(rig), 2);

        // Assert
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A look that fails in its work, the first one after the block or a later one, ends that work, and the next look goes on.
    /// </summary>
    /// <param name="looksBefore">The number of looks before the store is locked.</param>
    /// <param name="requested">The episodes requested at the end.</param>
    [Theory]
    [InlineData(0, new[] { "1" })]
    [InlineData(1, new[] { "1", "2" })]
    public async Task LookAsync_StoreLocked_EndsItsWorkAsync(int looksBefore, string[] requested)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA), Unrequested(rig, 2, s_showA));
        EpisodeStock stock = Stock(rig);
        await LookAsync(stock, looksBefore);

        // Act
        using (new FileStream(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(s_showA.Id), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => stock.LookAsync(TestContext.Current.CancellationToken));
        }

        await LookAsync(stock, 1);

        // Assert
        Assert.Equal(requested, Requested(rig));
        await PlayoutRig.StartRunAsync(rig.Services.GetRequiredService<BroadcastControl>(), PlayoutRig.Run("2026-12-15.1"));
    }

    /// <summary>
    /// The hosted service looks once a minute, and a look that fails, here on an as-run log that cannot be opened, is logged by its exception
    /// type and does not end it.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_LookFails_LooksAgainAfterAMinuteAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(AddShows, builder => builder.Services.AddHostedService<EpisodeStock>(), s_now);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA));
        await StationRig.PlayoutIdleAsync(rig.Host);

        // Act
        using (new FileStream(new StateRootPaths(rig.Host.StateRoot).AsRun, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await rig.Time.AdvanceTimerAsync(s_interval);
            await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Contains("Look at the episode stock failed (IOException)."));
        }

        int before = rig.Enclosures.Requests.Count;
        rig.Time.Advance(s_interval);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Any(m => m.StartsWith("Podcast episode measured: ", StringComparison.Ordinal)));

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(["1"], Requested(rig));
    }

    /// <summary>A stop of the host cuts a download: one line gives the episode as lost, its part file is gone and its request time stays.</summary>
    [Fact]
    public async Task ExecuteAsync_HostStopsInADownload_LosesTheEpisodeOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(AddShows, builder => builder.Services.AddHostedService<EpisodeStock>(), s_now);
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, Unrequested(rig, 1, s_showA, ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task }));
        await rig.Time.AdvanceTimerAsync(s_interval);
        await Eventually.HoldsAsync(() => Requested(rig).Count == 1);
        int filesDuring = EpisodeFiles(rig).Count;

        // Act
        await rig.Host.StopAsync();

        // Assert
        body.SetResult();
        Assert.Equal(1, filesDuring);
        Assert.Empty(EpisodeFiles(rig));
        Assert.Equal(["Episode lost: feed show-a, episode https://podcast.example/episodes/1, interrupted."], rig.Host.Logs.Messages.Where(m => m.StartsWith("Episode lost: ", StringComparison.Ordinal)));
        Assert.Contains("\"requested_at\":\"2026-12-15T05:01:00", await File.ReadAllTextAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(s_showA.Id), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Writes the timetable of one block for each day and the two lasting shows, which it takes its episodes from.</summary>
    private static void AddShows(IDictionary<string, string?> values)
    {
        values["LabRadio:Programme:OnAirStart"] = "07:00";
        DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [s_showA.Id, s_showB.Id], Repeats: null));
        DirectorTestHost.AddShow(values, 3, s_showA);
        DirectorTestHost.AddShow(values, 4, s_showB);
    }

    /// <summary>
    /// Writes a timetable of a block at 07:00 and one at 10:00, each with its shows, and one at 15:00 that repeats the first one.
    /// </summary>
    private static void AddBlocks(IDictionary<string, string?> values, string[] first, string[] second)
    {
        values.Remove(TimetableSettings.ShowKey(0, 1));
        DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, first, Repeats: null));
        DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(10, 0), News: false, Pairs: false, second, Repeats: null));
        DirectorTestHost.AddBlock(values, 2, new TimetableEntry(new TimeOnly(15, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(7, 0)));
    }

    /// <summary>An episode size limit of 1 MiB, a storage limit of 2 MiB and the stock off.</summary>
    private static void Small(IDictionary<string, string?> values)
    {
        values["LabRadio:Podcast:MaxEnclosureBytes"] = "1048576";
        values["LabRadio:Archive:MaxBytes"] = "2097152";
        values[HoursKey] = "0";
    }

    /// <summary>Starts a rig with the two lasting shows. Playout, which reads the as-run log too, has looked and waits.</summary>
    private static async Task<ProgrammeRig> StartAsync(Action<IDictionary<string, string?>>? adjust = null, DateTimeOffset? now = null, FakeEpisodeMeter? meter = null)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(AddShows + adjust, now: now ?? s_now, meter: meter).ConfigureAwait(false);
        await StationRig.PlayoutIdleAsync(rig.Host).ConfigureAwait(false);
        return rig;
    }

    private static EpisodeStock Stock(ProgrammeRig rig) => ActivatorUtilities.CreateInstance<EpisodeStock>(rig.Services);

    private static async Task LookAsync(EpisodeStock stock, int times)
    {
        for (int look = 0; look < times; look++)
        {
            await stock.LookAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The numbers of the episodes whose enclosures were requested, in order.</summary>
    private static List<string> Requested(ProgrammeRig rig) =>
        [.. rig.Enclosures.Requests.Where(r => r.Path.StartsWith(PathPrefix, StringComparison.Ordinal)).Select(r => Path.GetFileNameWithoutExtension(r.Path))];

    /// <summary>An episode whose enclosure was never requested; the answer of the server to its request is a body of its own, or the given one.</summary>
    private static EpisodeRecord Unrequested(ProgrammeRig rig, int number, FeedDefinition show, ClipAnswer? answer = null)
    {
        rig.Enclosures.Script(PathPrefix + number + ".mp3", answer ?? ClipAnswer.Bytes(GeneratedMp3.Build(25, "episode " + number)));
        return rig.Episode(number, show: show) with { PublishedAt = s_now.AddHours(-number) };
    }

    /// <summary>An episode that the last preparation stored.</summary>
    private static EpisodeRecord Stored(ProgrammeRig rig, int number, FeedDefinition show) =>
        rig.Episode(number, storedFrames: 25, tag: "episode " + number, show: show) with { PublishedAt = s_now.AddHours(-number), RequestedAt = s_lastPreparation };

    private static Task SeedAsync(ProgrammeRig rig, FeedDefinition show, params EpisodeRecord[] episodes) =>
        EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, show.Id, episodes);

    /// <summary>Stores three episodes of the first lasting show with files of 1 MiB, of which the first ones aired, the first one longest ago.</summary>
    private static async Task<EpisodeRecord[]> SeedLargeAsync(ProgrammeRig rig, int airedCount)
    {
        EpisodeRecord[] episodes = new EpisodeRecord[3];
        for (int index = 0; index < episodes.Length; index++)
        {
            byte[] bytes = new byte[1024 * 1024];
            bytes[0] = (byte)index;
            string sha256 = GeneratedMp3.Sha256(bytes);
            StateRootPaths paths = new(rig.Host.StateRoot);
            Directory.CreateDirectory(paths.Episodes);
            await File.WriteAllBytesAsync(paths.EpisodeFile(sha256), bytes, TestContext.Current.CancellationToken).ConfigureAwait(false);
            episodes[index] = rig.Episode(40 + index, show: s_showA) with { RequestedAt = s_lastPreparation, Sha256 = sha256, Seconds = 60 };
            if (index < airedCount)
            {
                await PlayedAsync(rig, "2026-12-0" + (index + 1), s_showA, episodes[index]).ConfigureAwait(false);
            }
        }

        await SeedAsync(rig, s_showA, episodes).ConfigureAwait(false);
        return episodes;
    }

    private static List<string> EpisodeFiles(ProgrammeRig rig) =>
        [.. Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>Writes the end of an episode in the programme of a day, at 07:30.</summary>
    private static Task PlayedAsync(ProgrammeRig rig, string programmeId, FeedDefinition show, EpisodeRecord episode, AsRunOutcome outcome = AsRunOutcome.Played) =>
        EpisodeStoreSeed.AsRunShowAsync(
            rig.Host.StateRoot,
            programmeId,
            DateTimeOffset.Parse(programmeId[..10] + "T07:30:00Z", CultureInfo.InvariantCulture),
            show.Id,
            episode.EpisodeId,
            outcome);

    /// <summary>
    /// Writes the end of the block of 2026-12-15 at 07:40; nothing for an empty text. Its running order has the ident, which ended at
    /// 07:00, and the sign-off or, with no sign-off, an episode.
    /// </summary>
    /// <param name="rig">The rig.</param>
    /// <param name="end">
    /// What there is: all entries ended with the sign-off or with no sign-off, the sign-off only started, the running order unreadable, the
    /// same for a development run, or only a record of the whole programme.
    /// </param>
    private static async Task EndAsync(ProgrammeRig rig, string end)
    {
        if (end.Length == 0)
        {
            return;
        }

        StateRootPaths paths = new(rig.Host.StateRoot);
        string programmeId = end == "development" ? "2026-12-15.1" : "2026-12-15T0700";
        DateTimeOffset start = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
        EntryKind last = end == "no sign-off" ? EntryKind.Episode : EntryKind.SignOff;
        AsRunEntry ident = new(programmeId, 0, AsRunEvent.Ended, EntryKind.Ident, [], start, start, AsRunOutcome.Played, null);
        AsRunEntry ended = ident with { EntryIndex = 1, Kind = last, At = s_end };
        AsRunEntry[] records = end switch
        {
            "programme" => [ended with { EntryIndex = null, Kind = EntryKind.Programme, Outcome = AsRunOutcome.Skipped, Reason = AsRunReason.MissedSlot }],
            "started" => [ident, ended with { Event = AsRunEvent.Started, Outcome = null }],
            _ => [ident, ended],
        };
        if (end != "programme")
        {
            RunningOrder order = new(programmeId, start, start.AddHours(15), [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, last, 3, 0)]);
            await new RunningOrderStore(paths).WriteAsync(order, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        if (end == "unreadable order")
        {
            await File.WriteAllTextAsync(paths.RunningOrder(programmeId), "{", TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        foreach (AsRunEntry record in records)
        {
            await JsonLines.AppendAsync(paths.AsRun, record, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
