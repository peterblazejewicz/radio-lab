// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the dry run of the timetable: its report over a hand-written state root, what it does with files that are damaged or missing,
/// its two limits, its exit codes, and that it changes no file and sends no request. Each test sees noon of 14 December, so the first day of
/// the report is the 15th. In the test configuration a block keeps 3 minutes free beside its episodes, a gap has 0.5 s and the first piece of
/// a block a lead-in of 0.7 s.
/// </summary>
public sealed class DryRunTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");
    private static readonly TimetableEntry s_first = new(new TimeOnly(6, 0), News: true, Pairs: true, ["show-a"], Repeats: null);
    private static readonly TimetableEntry s_repeat = new(new TimeOnly(7, 0), News: false, Pairs: false, [], Repeats: new TimeOnly(6, 0));

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-dry-run-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// The whole report of two blocks a day: two new episodes and one fill, their repeat, an episode that states no length and counts with
    /// the median of 200, 1200, 1500 and 1800 s, then replays, the one that aired longest ago first.
    /// </summary>
    [Fact]
    [Skill("dry_run", typeof(DryRun))]
    public async Task RunAsync_SevenDays_WritesTheReportAsync()
    {
        // Arrange
        await this.SeedShowAAsync();

        // Act
        (int exitCode, string report, string errors) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Equal(
            """
            note pair_pool=missing
            note show=show-a episodes_without_length=1 median=00:22:30
            note show=show-b episode_store=missing
            block id=2026-12-15T0600 start=2026-12-15T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:03:20 no_content=00:01:37
            episode block=2026-12-15T0600 show=show-a length=00:30:00 kind=new id=https://podcast.example/episodes/3
            episode block=2026-12-15T0600 show=show-a length=00:25:00 kind=new id=https://podcast.example/episodes/2
            block id=2026-12-15T0700 start=2026-12-15T07:00:00Z length=01:00:00 parts=repeat:2026-12-15T0600 fill=00:00:00 no_content=00:04:58
            episode block=2026-12-15T0700 show=show-a length=00:30:00 kind=repeat id=https://podcast.example/episodes/3
            episode block=2026-12-15T0700 show=show-a length=00:25:00 kind=repeat id=https://podcast.example/episodes/2
            day date=2026-12-15 new_hours=0.9 replayed_hours=1.0 missing_hours=0.1
            block id=2026-12-16T0600 start=2026-12-16T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:00:00 no_content=00:14:07
            episode block=2026-12-16T0600 show=show-a length=00:22:30 kind=new id=https://podcast.example/episodes/4
            episode block=2026-12-16T0600 show=show-a length=00:20:00 kind=replay id=https://podcast.example/episodes/1
            episode block=2026-12-16T0600 show=show-a length=00:03:20 kind=replay id=https://podcast.example/episodes/5
            block id=2026-12-16T0700 start=2026-12-16T07:00:00Z length=01:00:00 parts=repeat:2026-12-16T0600 fill=00:00:00 no_content=00:14:07
            episode block=2026-12-16T0700 show=show-a length=00:22:30 kind=repeat id=https://podcast.example/episodes/4
            episode block=2026-12-16T0700 show=show-a length=00:20:00 kind=repeat id=https://podcast.example/episodes/1
            episode block=2026-12-16T0700 show=show-a length=00:03:20 kind=repeat id=https://podcast.example/episodes/5
            day date=2026-12-16 new_hours=0.4 replayed_hours=1.2 missing_hours=0.5
            block id=2026-12-17T0600 start=2026-12-17T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:03:20 no_content=00:01:37
            episode block=2026-12-17T0600 show=show-a length=00:30:00 kind=replay id=https://podcast.example/episodes/3
            episode block=2026-12-17T0600 show=show-a length=00:25:00 kind=replay id=https://podcast.example/episodes/2
            block id=2026-12-17T0700 start=2026-12-17T07:00:00Z length=01:00:00 parts=repeat:2026-12-17T0600 fill=00:00:00 no_content=00:04:58
            episode block=2026-12-17T0700 show=show-a length=00:30:00 kind=repeat id=https://podcast.example/episodes/3
            episode block=2026-12-17T0700 show=show-a length=00:25:00 kind=repeat id=https://podcast.example/episodes/2
            day date=2026-12-17 new_hours=0.0 replayed_hours=1.9 missing_hours=0.1
            block id=2026-12-18T0600 start=2026-12-18T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:00:00 no_content=00:14:07
            episode block=2026-12-18T0600 show=show-a length=00:22:30 kind=replay id=https://podcast.example/episodes/4
            episode block=2026-12-18T0600 show=show-a length=00:20:00 kind=replay id=https://podcast.example/episodes/1
            episode block=2026-12-18T0600 show=show-a length=00:03:20 kind=replay id=https://podcast.example/episodes/5
            block id=2026-12-18T0700 start=2026-12-18T07:00:00Z length=01:00:00 parts=repeat:2026-12-18T0600 fill=00:00:00 no_content=00:14:07
            episode block=2026-12-18T0700 show=show-a length=00:22:30 kind=repeat id=https://podcast.example/episodes/4
            episode block=2026-12-18T0700 show=show-a length=00:20:00 kind=repeat id=https://podcast.example/episodes/1
            episode block=2026-12-18T0700 show=show-a length=00:03:20 kind=repeat id=https://podcast.example/episodes/5
            day date=2026-12-18 new_hours=0.0 replayed_hours=1.5 missing_hours=0.5
            block id=2026-12-19T0600 start=2026-12-19T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:03:20 no_content=00:01:37
            episode block=2026-12-19T0600 show=show-a length=00:30:00 kind=replay id=https://podcast.example/episodes/3
            episode block=2026-12-19T0600 show=show-a length=00:25:00 kind=replay id=https://podcast.example/episodes/2
            block id=2026-12-19T0700 start=2026-12-19T07:00:00Z length=01:00:00 parts=repeat:2026-12-19T0600 fill=00:00:00 no_content=00:04:58
            episode block=2026-12-19T0700 show=show-a length=00:30:00 kind=repeat id=https://podcast.example/episodes/3
            episode block=2026-12-19T0700 show=show-a length=00:25:00 kind=repeat id=https://podcast.example/episodes/2
            day date=2026-12-19 new_hours=0.0 replayed_hours=1.9 missing_hours=0.1
            block id=2026-12-20T0600 start=2026-12-20T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:00:00 no_content=00:14:07
            episode block=2026-12-20T0600 show=show-a length=00:22:30 kind=replay id=https://podcast.example/episodes/4
            episode block=2026-12-20T0600 show=show-a length=00:20:00 kind=replay id=https://podcast.example/episodes/1
            episode block=2026-12-20T0600 show=show-a length=00:03:20 kind=replay id=https://podcast.example/episodes/5
            block id=2026-12-20T0700 start=2026-12-20T07:00:00Z length=01:00:00 parts=repeat:2026-12-20T0600 fill=00:00:00 no_content=00:14:07
            episode block=2026-12-20T0700 show=show-a length=00:22:30 kind=repeat id=https://podcast.example/episodes/4
            episode block=2026-12-20T0700 show=show-a length=00:20:00 kind=repeat id=https://podcast.example/episodes/1
            episode block=2026-12-20T0700 show=show-a length=00:03:20 kind=repeat id=https://podcast.example/episodes/5
            day date=2026-12-20 new_hours=0.0 replayed_hours=1.5 missing_hours=0.5
            block id=2026-12-21T0600 start=2026-12-21T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:03:20 no_content=00:01:37
            episode block=2026-12-21T0600 show=show-a length=00:30:00 kind=replay id=https://podcast.example/episodes/3
            episode block=2026-12-21T0600 show=show-a length=00:25:00 kind=replay id=https://podcast.example/episodes/2
            block id=2026-12-21T0700 start=2026-12-21T07:00:00Z length=01:00:00 parts=repeat:2026-12-21T0600 fill=00:00:00 no_content=00:04:58
            episode block=2026-12-21T0700 show=show-a length=00:30:00 kind=repeat id=https://podcast.example/episodes/3
            episode block=2026-12-21T0700 show=show-a length=00:25:00 kind=repeat id=https://podcast.example/episodes/2
            day date=2026-12-21 new_hours=0.0 replayed_hours=1.9 missing_hours=0.1
            requests utc_day=2026-12-15 host=feed.example count=10
            requests utc_day=2026-12-15 host=media.show-a.example count=3
            requests utc_day=2026-12-15 host=show-a.example count=2
            requests utc_day=2026-12-15 host=show-b.example count=2
            requests utc_day=2026-12-16 host=feed.example count=10
            requests utc_day=2026-12-16 host=media.show-a.example count=2
            requests utc_day=2026-12-16 host=show-a.example count=2
            requests utc_day=2026-12-16 host=show-b.example count=2
            requests utc_day=2026-12-17 host=feed.example count=10
            requests utc_day=2026-12-17 host=show-a.example count=2
            requests utc_day=2026-12-17 host=show-b.example count=2
            requests utc_day=2026-12-18 host=feed.example count=10
            requests utc_day=2026-12-18 host=show-a.example count=2
            requests utc_day=2026-12-18 host=show-b.example count=2
            requests utc_day=2026-12-19 host=feed.example count=10
            requests utc_day=2026-12-19 host=show-a.example count=2
            requests utc_day=2026-12-19 host=show-b.example count=2
            requests utc_day=2026-12-20 host=feed.example count=10
            requests utc_day=2026-12-20 host=show-a.example count=2
            requests utc_day=2026-12-20 host=show-b.example count=2
            requests utc_day=2026-12-21 host=feed.example count=10
            requests utc_day=2026-12-21 host=show-a.example count=2
            requests utc_day=2026-12-21 host=show-b.example count=2
            stock not_aired_hours=0.4
            highest_requests utc_day=2026-12-15 host=feed.example count=10
            gate part=stock result=miss at_least_hours=21.0
            gate part=requests result=pass at_most=20
            limit An episode without a stated length counts with the median length of its show.
            limit The hops of a redirect are not known before a download: a host that sends on to others counts once, the others do not count.
            limit New episodes that appear later are not known.
            limit A new episode counts as one request also when its file is stored: the stock then downloads another one in its place.
            limit The most downloads of a preparation and of a day are not applied.
            limit News, planned sentence pairs, the ident, links and the sign-off have no length here: their time counts as fill or as time without content. Pairs in the fill have no English sentence.
            limit Blocks before the first day of the report are left out: only the episodes that they hold now count as aired.

            """.ReplaceLineEndings("\n"),
            report);
        Assert.Equal((0, string.Empty), (exitCode, errors));
    }

    /// <summary>
    /// The first day is today while its first preparation is still to come, 15 minutes before 06:00; from that moment on it is tomorrow.
    /// </summary>
    [Theory]
    [InlineData("2026-12-14T05:44:59Z", "2026-12-14", "2026-12-20")]
    [InlineData("2026-12-14T05:45:00Z", "2026-12-15", "2026-12-21")]
    public async Task RunAsync_FirstPreparationOfTheDay_DecidesTheFirstDayAsync(string now, string first, string last)
    {
        // Arrange
        FakeTimeProvider time = new(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks, time);

        // Assert
        string[] days = LinesOf(report, "day ");
        Assert.Equal(7, days.Length);
        Assert.StartsWith("day date=" + first, days[0], StringComparison.Ordinal);
        Assert.StartsWith("day date=" + last, days[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A block does not take the episode that the block before it holds or has started, and a repeat takes that of its block: three blocks with
    /// one show and two new episodes of 25 minutes.
    /// </summary>
    [Fact]
    public async Task RunAsync_TwoBlocksWithOneShow_GivesEachItsOwnEpisodeAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1500), NotStored(s_showA, 2, 1500));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-a"));

        // Assert
        Assert.Equal(
            [
                "episode block=2026-12-15T0600 show=show-a length=00:25:00 kind=new id=https://podcast.example/episodes/2",
                "episode block=2026-12-15T0630 show=show-a length=00:25:00 kind=new id=https://podcast.example/episodes/1",
                "episode block=2026-12-15T0700 show=show-a length=00:25:00 kind=repeat id=https://podcast.example/episodes/2",
            ],
            LinesOf(report, "episode block=2026-12-15"));
    }

    /// <summary>
    /// A repeat whose block has no episode that can play chooses from the shows of that block: 45 minutes fit into the 60 minutes of the
    /// repeat and not into the 30 of its block.
    /// </summary>
    [Fact]
    public async Task RunAsync_RepeatWithNothingToRepeat_ChoosesFromTheShowsAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 2700));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-b"));

        // Assert
        Assert.Equal(
            ["episode block=2026-12-15T0700 show=show-a length=00:45:00 kind=new id=https://podcast.example/episodes/1"],
            LinesOf(report, "episode block=2026-12-15"));
        Assert.Contains("episode block=2026-12-16T0700 show=show-a length=00:45:00 kind=replay id=https://podcast.example/episodes/1", report, StringComparison.Ordinal);
    }

    /// <summary>A show of which no run has played an episode gives none, and its block stays empty.</summary>
    [Fact]
    public async Task RunAsync_ShowThatNoRunHasPlayed_GivesNoEpisodeAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1500));
        await this.PlayedAsync(s_showB);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Empty(LinesOf(report, "episode "));
        Assert.Contains("block id=2026-12-15T0600 start=2026-12-15T06:00:00Z length=01:00:00 parts=news,pairs,show-a fill=00:00:00 no_content=01:00:00", report, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stored episode that has not aired is fill when no other one is left, and it comes before a sentence pair, which then does not fit any
    /// more. It counts as new on the first day, with one request, and as replayed after that.
    /// </summary>
    [Fact]
    public async Task RunAsync_NewEpisodeAsFill_CountsAsNewWithOneRequestAsync()
    {
        // Arrange
        await this.WriteAsync(s_showB, this.Stored(s_showB, 1, 1800));
        await this.PlayedAsync(s_showB);
        await this.WritePairsAsync(2000);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Contains("parts=news,pairs,show-a fill=00:30:01 no_content=00:29:58", LinesOf(report, "block id=2026-12-15T0600")[0], StringComparison.Ordinal);
        Assert.Contains("fill=00:33:21 no_content=00:26:38", LinesOf(report, "block id=2026-12-15T0700")[0], StringComparison.Ordinal);
        Assert.Equal(
            [
                "day date=2026-12-15 new_hours=0.5 replayed_hours=0.6 missing_hours=0.9",
                "day date=2026-12-16 new_hours=0.0 replayed_hours=1.1 missing_hours=0.9",
            ],
            LinesOf(report, "day ")[..2]);
        Assert.Equal(["requests utc_day=2026-12-15 host=media.show-b.example count=2"], [.. LinesOf(report, "requests ").Where(l => l.Contains("host=media.", StringComparison.Ordinal))]);
    }

    /// <summary>
    /// Sentence pairs fill what no episode fills: of two pairs only one fits into a block of 30 minutes, the one with fewer airings in the
    /// broadcast, so they take turns; a block does not take the pair that the block before it still holds.
    /// </summary>
    [Theory]
    [InlineData("2026-12-01.1", "fill=00:18:21", "fill=00:16:41")]
    [InlineData("2026-12-01", "fill=00:16:41", "fill=00:18:21")]
    public async Task RunAsync_PairsAsFill_TakeTurnsAsync(string programmeOfTheSecondPair, string first, string second)
    {
        // Arrange
        await this.PlayedAsync(s_showB);
        await this.WritePairsAsync(1000, 1100);
        AsRunEntry aired = new(programmeOfTheSecondPair, 1, AsRunEvent.Ended, EntryKind.PairJapanese, ["2"], s_now.AddDays(-13), s_now.AddDays(-13), AsRunOutcome.Played, null);
        await JsonLines.AppendAsync(new StateRootPaths(this._stateRoot).AsRun, aired, TestContext.Current.CancellationToken);

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-b"));

        // Assert
        string[] fills = [.. LinesOf(report, "block ").Where(l => !l.Contains("T0700", StringComparison.Ordinal)).Select(l => l.Split(' ').Single(f => f.StartsWith("fill=", StringComparison.Ordinal)))];
        Assert.Equal([first, second], fills[..2]);
        Assert.Equal(14, fills.Length);
        Assert.All(fills.Chunk(2), day => Assert.Equal(["fill=00:16:41", "fill=00:18:21"], day.Order(StringComparer.Ordinal)));
        Assert.DoesNotContain("pair_pool", report, StringComparison.Ordinal);
    }

    /// <summary>
    /// An episode that has started on the day is no planned episode of a later block, but it can be fill there, once more on the day at most.
    /// </summary>
    [Fact]
    public async Task RunAsync_EpisodeStartedEarlierInTheDay_IsOnlyFillAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 900));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "08:30");
            DirectorTestHost.AddBlock(v, 0, s_first);
            DirectorTestHost.AddBlock(v, 1, s_first with { Start = new TimeOnly(6, 30), Shows = ["show-b"] });
            DirectorTestHost.AddBlock(v, 2, s_first with { Start = new TimeOnly(6, 45) });
            DirectorTestHost.AddBlock(v, 3, s_repeat with { Start = new TimeOnly(7, 15), Repeats = new TimeOnly(6, 30) });
        });

        // Assert
        Assert.Equal(["episode block=2026-12-15T0600 show=show-a length=00:15:00 kind=new id=https://podcast.example/episodes/1"], LinesOf(report, "episode block=2026-12-15"));
        Assert.Equal(["fill=00:00:00", "fill=00:00:00", "fill=00:15:01", "fill=00:00:00"], [.. LinesOf(report, "block id=2026-12-15").Select(l => l.Split(' ')[5])]);
    }

    /// <summary>
    /// The repeat of an episode counts as a start to come until it begins, here a repeat from 07:00 on into which the 20 minutes do not fit:
    /// the block after it does not take the episode as fill when it is prepared at 06:55, and takes it when it is prepared at 07:00.
    /// </summary>
    [Theory]
    [InlineData("07:10", "fill=00:00:00")]
    [InlineData("07:15", "fill=00:20:01")]
    public async Task RunAsync_RepeatThatHasNotBegun_CountsAsAStartToComeAsync(string next, string fill)
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1200));
        await this.PlayedAsync(s_showA);
        await this.WritePairsAsync(100);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "08:00");
            DirectorTestHost.AddBlock(v, 0, s_first);
            DirectorTestHost.AddBlock(v, 1, s_first with { Start = new TimeOnly(6, 30), Shows = ["show-b"] });
            DirectorTestHost.AddBlock(v, 2, s_repeat);
            DirectorTestHost.AddBlock(v, 3, s_repeat with { Start = TimeOnly.Parse(next, CultureInfo.InvariantCulture), Repeats = new TimeOnly(6, 30) });
        });

        // Assert
        Assert.Equal(["episode block=2026-12-15T0600 show=show-a length=00:20:00 kind=new id=https://podcast.example/episodes/1"], LinesOf(report, "episode block=2026-12-15"));
        Assert.Equal(["fill=00:01:40", "fill=00:00:00", "fill=00:01:41", fill], [.. LinesOf(report, "block id=2026-12-15").Select(l => l.Split(' ')[5])]);
    }

    /// <summary>
    /// Two episodes of a block fit when they fit with a gap before and after the first one: beside 1800 s and 1 s of gaps 1619 s are left
    /// of the 57 minutes.
    /// </summary>
    [Theory]
    [InlineData(1619, 2)]
    [InlineData(1620, 1)]
    public async Task RunAsync_SecondEpisode_FitsWithTheGapsOfTheFirstAsync(int seconds, int episodes)
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, seconds), NotStored(s_showA, 2, 1800));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Equal(episodes, LinesOf(report, "episode block=2026-12-15T0600").Length);
    }

    /// <summary>A new episode whose feed states more than the largest size, 16 MiB, is not chosen.</summary>
    [Fact]
    public async Task RunAsync_EpisodeOverTheLargestSize_IsNotChosenAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1500) with { FeedBytes = 16777216 }, NotStored(s_showA, 2, 1500) with { FeedBytes = 16777217 });
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Equal(14, LinesOf(report, "episode ").Length);
        Assert.All(LinesOf(report, "episode "), l => Assert.EndsWith("/episodes/1", l, StringComparison.Ordinal));
    }

    /// <summary>
    /// A repeat does not repeat fill: 1700 s leave no 3 minutes free in a block of 30 minutes, so the episode is fill there, and the hour
    /// that repeats the block takes it from the show, where it has aired by then.
    /// </summary>
    [Fact]
    public async Task RunAsync_FillOfTheRepeatedBlock_IsNoRepeatAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, this.Stored(s_showA, 1, 1700));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-b"));

        // Assert
        Assert.Contains("fill=00:28:21", LinesOf(report, "block ")[0], StringComparison.Ordinal);
        Assert.Equal(
            ["episode block=2026-12-15T0700 show=show-a length=00:28:20 kind=replay id=https://podcast.example/episodes/1"],
            LinesOf(report, "episode block=2026-12-15"));
    }

    /// <summary>
    /// Fill after an episode needs no second lead-in: 1798.8 s are left after 30 minutes, and the pair needs 1798.5 s with its margin and
    /// its gap.
    /// </summary>
    [Fact]
    public async Task RunAsync_PairAfterAnEpisode_FitsWithoutALeadInAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1800));
        await this.PlayedAsync(s_showA);
        await this.WritePairsAsync(1793);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Contains("fill=00:29:53 no_content=00:00:05", LinesOf(report, "block ")[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The airings of the report count for the turn of the pairs: with one block a day and one airing of the second pair before, both have
    /// aired four times after seven days.
    /// </summary>
    [Fact]
    public async Task RunAsync_PairsOfSevenDays_AirEquallyOftenAsync()
    {
        // Arrange
        await this.PlayedAsync(s_showB);
        await this.WritePairsAsync(1000, 1100);
        AsRunEntry aired = new("2026-12-01", 1, AsRunEvent.Ended, EntryKind.PairJapanese, ["2"], s_now.AddDays(-13), s_now.AddDays(-13), AsRunOutcome.Played, null);
        await JsonLines.AppendAsync(new StateRootPaths(this._stateRoot).AsRun, aired, TestContext.Current.CancellationToken);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "06:30");
            DirectorTestHost.AddBlock(v, 0, s_first);
        });

        // Assert
        Assert.Equal(4, LinesOf(report, "block ").Count(l => l.Contains("fill=00:16:41", StringComparison.Ordinal)));
        Assert.Equal(3, LinesOf(report, "block ").Count(l => l.Contains("fill=00:18:21", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Stories fill the time without an episode as on the radio: the one that aired longest ago first, none in two blocks that overlap with
    /// their preparation. They count as replayed, never as new, and their host gets no request.
    /// </summary>
    [Fact]
    public async Task RunAsync_TwoStories_TakeTurnsInTheFillAsync()
    {
        // Arrange
        await StoriesSeed.WriteAsync(this._stateRoot, 1000, 1100);

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-b"));

        // Assert
        string[] oneDay = ["fill=00:16:41", "fill=00:18:21", "fill=00:16:41"];
        string[] theNext = ["fill=00:18:21", "fill=00:16:41", "fill=00:18:21"];
        Assert.Equal([.. oneDay, .. theNext, .. oneDay, .. theNext, .. oneDay, .. theNext, .. oneDay], LinesOf(report, "block ").Select(FillOf));
        Assert.StartsWith("day date=2026-12-15 new_hours=0.0 replayed_hours=0.9 ", LinesOf(report, "day ")[0], StringComparison.Ordinal);
        Assert.DoesNotContain("stories.example", report, StringComparison.Ordinal);
    }

    /// <summary>The one story starts in the first and in the third block of a day and in no later one: twice is the most on one day.</summary>
    [Fact]
    public async Task RunAsync_OneStoryInSixBlocks_StartsTwiceADayAsync()
    {
        // Arrange
        await StoriesSeed.WriteAsync(this._stateRoot, 1000);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "09:00");
            TimeOnly start = new(6, 0);
            for (int block = 0; block < 6; block++)
            {
                TimeOnly? repeats = block < 3 ? null : start.AddMinutes(30 * (block - 3));
                DirectorTestHost.AddBlock(v, block, new TimetableEntry(start.AddMinutes(30 * block), News: false, Pairs: true, repeats is null ? ["show-a"] : [], repeats));
            }
        });

        // Assert
        string[] oneDay = ["fill=00:16:41", "fill=00:00:00", "fill=00:16:41", "fill=00:00:00", "fill=00:00:00", "fill=00:00:00"];
        Assert.Equal(Enumerable.Repeat(oneDay, 7).SelectMany(fill => fill), LinesOf(report, "block ").Select(FillOf));
    }

    /// <summary>The first story is the one whose last start is the oldest, by the as-run log and by what a block on air holds now.</summary>
    /// <param name="isOnAir">Whether a block holds the story now; else the as-run log has its start.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_StoryAiredBeforeTheReport_ComesAfterTheOtherAsync(bool isOnAir)
    {
        // Arrange
        await StoriesSeed.WriteAsync(this._stateRoot, 1000, 1100);
        DateTimeOffset start = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
        if (isOnAir)
        {
            RunningOrderEntry entry = new(0, 1, EntryKind.Story, new string('a', 64), 1000, 0, 0, "Placeholder", null, ["story-1"], Fill: true);
            await StateSeed.RunningOrderAsync(this._stateRoot, new RunningOrder("2026-12-14T0600", start, start.AddHours(1), [entry]));
        }
        else
        {
            await StoriesSeed.StartedAsync(this._stateRoot, "story-1", start.AddDays(-9));
            await StoriesSeed.StartedAsync(this._stateRoot, "story-1", start.AddDays(-1));
        }

        await StoriesSeed.StartedAsync(this._stateRoot, "story-2", start.AddDays(-5));

        // Act
        (_, string report, _) = await this.RunAsync(v => ThreeBlocks(v, "show-b"), new FakeTimeProvider(start.AddMinutes(30)));

        // Assert
        Assert.Equal(["fill=00:18:21", "fill=00:16:41", "fill=00:18:21"], LinesOf(report, "block ").Take(3).Select(FillOf));
    }

    /// <summary>An episode that failed in two programmes is not chosen, also after the airings of the report are added.</summary>
    [Fact]
    public async Task RunAsync_EpisodeThatFailedTwice_IsNotChosenAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, this.Stored(s_showA, 1, 1500), this.Stored(s_showA, 2, 1500));
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-01", s_now.AddDays(-13), "show-a", EpisodeStoreSeed.EpisodeId(2), AsRunOutcome.Failed);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-02", s_now.AddDays(-12), "show-a", EpisodeStoreSeed.EpisodeId(2), AsRunOutcome.Failed);
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Equal(14, LinesOf(report, "episode ").Length);
        Assert.All(LinesOf(report, "episode "), l => Assert.EndsWith("/episodes/1", l, StringComparison.Ordinal));
    }

    /// <summary>
    /// The feeds of one host count together with one robots.txt: every 3 hours at the shortest 9 reads and every 4 hours 7; every 12 hours
    /// 3; a dated show one before each block with news, here two of three.
    /// </summary>
    [Fact]
    public async Task RunAsync_SeveralFeeds_CountForTheirHostsAsync()
    {
        // Arrange & Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            DirectorTestHost.AddJapaneseFeed(v, 3);
            DirectorTestHost.AddShow(v, 4, s_showA);
            v[ProgrammeSettings.OnAirEndKey] = "08:00";
            DirectorTestHost.AddBlock(v, 0, s_first);
            DirectorTestHost.AddBlock(v, 1, s_first with { Start = new TimeOnly(6, 30), News = false });
            DirectorTestHost.AddBlock(v, 2, s_repeat with { News = true });
        });

        // Assert
        Assert.Equal(
            [
                "requests utc_day=2026-12-15 host=feed.example count=17",
                "requests utc_day=2026-12-15 host=news.example count=4",
                "requests utc_day=2026-12-15 host=podcast.example count=3",
                "requests utc_day=2026-12-15 host=show-a.example count=2",
            ],
            LinesOf(report, "requests utc_day=2026-12-15"));
    }

    /// <summary>An episode that a block on air now holds counts as aired now, so the first day has it as a replay, after one that aired before.</summary>
    [Fact]
    public async Task RunAsync_EpisodeOfTheBlockOnAir_CountsAsAiredAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, this.Stored(s_showA, 1, 1500), this.Stored(s_showA, 2, 1500));
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-01", s_now.AddDays(-13), "show-a", EpisodeStoreSeed.EpisodeId(2));
        DateTimeOffset start = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
        RunningOrderEntry entry = new(0, 1, EntryKind.Episode, new string('a', 64), 1500, 0, 0, "Placeholder", null, [EpisodeStoreSeed.EpisodeId(1)], FeedId: "show-a");
        await StateSeed.RunningOrderAsync(this._stateRoot, new RunningOrder("2026-12-14T0600", start, start.AddHours(1), [entry]));

        // Act
        (_, string report, _) = await this.RunAsync(TwoBlocks, new FakeTimeProvider(start.AddMinutes(30)));

        // Assert
        Assert.Equal(
            [
                "episode block=2026-12-15T0600 show=show-a length=00:25:00 kind=replay id=https://podcast.example/episodes/2",
                "episode block=2026-12-15T0600 show=show-a length=00:25:00 kind=replay id=https://podcast.example/episodes/1",
            ],
            LinesOf(report, "episode block=2026-12-15T0600"));
    }

    /// <summary>A request counts on the UTC day of the preparation: a block at midnight UTC is prepared on the day before.</summary>
    [Fact]
    public async Task RunAsync_BlockAtMidnightUtc_CountsTheRequestOnTheDayBeforeAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 1500));
        await this.PlayedAsync(s_showA);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "09:00", "10:00");
            v[ProgrammeSettings.TimeZoneKey] = "Asia/Tokyo";
            DirectorTestHost.AddBlock(v, 0, s_first with { Start = new TimeOnly(9, 0) });
        });

        // Assert
        Assert.StartsWith("block id=2026-12-15T0900 start=2026-12-15T00:00:00Z", LinesOf(report, "block ")[0], StringComparison.Ordinal);
        string[] requests = LinesOf(report, "requests ");
        Assert.Equal(["requests utc_day=2026-12-14 host=media.show-a.example count=2"], [.. requests.Where(l => l.Contains("host=media.", StringComparison.Ordinal))]);
        Assert.Equal("requests utc_day=2026-12-14 host=feed.example count=10", requests[0]);
        Assert.StartsWith("requests utc_day=2026-12-21", requests[^1], StringComparison.Ordinal);
    }

    /// <summary>The first part of the gate: 21 hours are 75,600 s of stored episodes that have not aired; one second less is a miss that reads as less.</summary>
    [Theory]
    [InlineData(600, "21.0", "pass")]
    [InlineData(599, "20.9", "miss")]
    public async Task RunAsync_StockAtTheLimit_PassesFromTwentyOneHoursAsync(int seconds, string hours, string result)
    {
        // Arrange
        await this.WriteAsync(s_showA, this.Stored(s_showA, 1, 75000), this.Stored(s_showA, 2, 9000), NotStored(s_showA, 3, 9000));
        await this.WriteAsync(s_showB, this.Stored(s_showB, 4, seconds));
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-01", s_now.AddDays(-13), "show-a", EpisodeStoreSeed.EpisodeId(2));

        // Act
        (int exitCode, string report, _) = await this.RunAsync(v => AddShows(v, "06:00", "08:00"));

        // Assert
        Assert.Equal(["stock not_aired_hours=" + hours], LinesOf(report, "stock "));
        Assert.Equal(["gate part=stock result=" + result + " at_least_hours=21.0"], LinesOf(report, "gate part=stock"));
        Assert.Equal(0, exitCode);
    }

    /// <summary>The second part of the gate: 19 new episodes and robots.txt are 20 requests to their host on one day; one episode more is a miss.</summary>
    [Theory]
    [InlineData(19, "20", "pass")]
    [InlineData(20, "21", "miss")]
    public async Task RunAsync_RequestsAtTheLimit_PassUpToTwentyAsync(int episodes, string count, string result)
    {
        // Arrange
        await this.WriteAsync(s_showA, [.. Enumerable.Range(1, episodes).Select(n => NotStored(s_showA, n, 1200))]);
        await this.PlayedAsync(s_showA);

        // Act
        (int exitCode, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "22:00");
            DirectorTestHost.AddBlock(v, 0, s_first);
        });

        // Assert
        Assert.Equal(["highest_requests utc_day=2026-12-15 host=media.show-a.example count=" + count], LinesOf(report, "highest_requests "));
        Assert.Equal(["gate part=requests result=" + result + " at_most=20"], LinesOf(report, "gate part=requests"));
        Assert.Equal(0, exitCode);
    }

    /// <summary>A store that cannot be read, a store that is not there and lost episode files have a line each, and the other show goes on.</summary>
    [Fact]
    public async Task RunAsync_DamagedAndMissingFiles_HaveALineEachAsync()
    {
        // Arrange
        EpisodeRecord lost = this.Stored(s_showA, 1, 1500);
        File.Delete(new StateRootPaths(this._stateRoot).EpisodeFile(lost.Sha256!));
        await this.WriteAsync(s_showA, lost, this.Stored(s_showA, 2, 1500));
        await this.PlayedAsync(s_showA);
        string damaged = new StateRootPaths(this._stateRoot).EpisodeStore("show-b");
        Directory.CreateDirectory(Path.GetDirectoryName(damaged)!);
        await File.WriteAllTextAsync(damaged, "{ \"episodes\": [", TestContext.Current.CancellationToken);
        IReadOnlyList<PairRecord> pool = await PairPoolSeed.WriteAsync(this._stateRoot, [(1, 5), (2, 5)], withoutClip: 2);

        // Act
        (int exitCode, string report, _) = await this.RunAsync(v =>
        {
            TwoBlocks(v);
            DirectorTestHost.AddShow(v, 3, Lasting("show-c"));
        });

        // Assert
        Assert.Equal(2, pool.Count);
        Assert.Equal(
            [
                "note pair_clips_missing=1",
                "note show=show-a episode_files_missing=1",
                "note show=show-b episode_store=unreadable",
                "note show=show-c episode_store=missing",
            ],
            LinesOf(report, "note "));
        Assert.Equal("episode block=2026-12-15T0600 show=show-a length=00:25:00 kind=new id=https://podcast.example/episodes/2", LinesOf(report, "episode ")[0]);
        Assert.DoesNotContain(LinesOf(report, "episode "), l => l.EndsWith("/episodes/1", StringComparison.Ordinal));
        Assert.Contains("fill=00:00:01", LinesOf(report, "block ")[0], StringComparison.Ordinal);
        Assert.Equal(["stock not_aired_hours=0.4"], LinesOf(report, "stock "));
        Assert.Equal(0, exitCode);
    }

    /// <summary>An empty state root and an empty timetable: a line for each thing that is missing, no block, and only the requests of the feeds.</summary>
    [Fact]
    public async Task RunAsync_EmptyTimetableAndStateRoot_ReportsWhatIsMissingAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this.PoolWithoutRecord(), "no record\n", TestContext.Current.CancellationToken);

        // Act
        (int exitCode, string report, _) = await this.RunAsync(v => AddShows(v, "06:00", "08:00"));

        // Assert
        Assert.Equal(
            [
                "note timetable=empty",
                "note as_run_log=missing",
                "note pair_pool=unreadable",
                "note show=show-a episode_store=missing",
                "note show=show-b episode_store=missing",
            ],
            LinesOf(report, "note "));
        Assert.Empty(LinesOf(report, "block "));
        Assert.Equal("day date=2026-12-15 new_hours=0.0 replayed_hours=0.0 missing_hours=0.0", LinesOf(report, "day ")[0]);
        Assert.Equal(["highest_requests utc_day=2026-12-15 host=feed.example count=10"], LinesOf(report, "highest_requests "));
        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// The median of an odd number of lengths is the middle one, measured before stated; a show that states no length at all has its
    /// episodes left out.
    /// </summary>
    [Fact]
    public async Task RunAsync_EpisodesWithoutAStatedLength_CountWithTheMedianOfTheirShowAsync()
    {
        // Arrange
        await this.WriteAsync(s_showA, NotStored(s_showA, 1, 900), this.Stored(s_showA, 2, 1000) with { FeedSeconds = 5 }, NotStored(s_showA, 3, 2000), NotStored(s_showA, 4, seconds: null));
        await this.WriteAsync(s_showB, NotStored(s_showB, 5, seconds: null), NotStored(s_showB, 6, seconds: null));
        await this.PlayedAsync(s_showA);
        await this.PlayedAsync(s_showB);

        // Act
        (_, string report, _) = await this.RunAsync(v =>
        {
            AddShows(v, "06:00", "08:00");
            DirectorTestHost.AddBlock(v, 0, s_first with { Shows = ["show-a", "show-b"] });
        });

        // Assert
        Assert.Equal(
            ["note pair_pool=missing", "note show=show-a episodes_without_length=1 median=00:16:40", "note show=show-b episodes_without_length=2 median=none"],
            LinesOf(report, "note "));
        Assert.Equal("episode block=2026-12-15T0600 show=show-a length=00:16:40 kind=new id=https://podcast.example/episodes/4", LinesOf(report, "episode ")[0]);
        Assert.DoesNotContain(LinesOf(report, "episode "), l => l.Contains("show=show-b", StringComparison.Ordinal));
    }

    /// <summary>
    /// The names, the bytes and the write times of every file and folder stay as they are, also while another program has the as-run log open
    /// for writing.
    /// </summary>
    [Fact]
    public async Task RunAsync_WholeStateRoot_ChangesNothingAsync()
    {
        // Arrange
        await this.SeedWholeStateRootAsync();
        string[] before = this.Snapshot();
        using FileStream log = new(new StateRootPaths(this._stateRoot).AsRun, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        // Act
        (int exitCode, string report, _) = await this.RunAsync(TwoBlocks);

        // Assert
        Assert.Equal(before, this.Snapshot());
        Assert.NotEmpty(LinesOf(report, "episode "));
        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// The program itself: the report alone on standard output and exit code 0, no change in the state root, and no connection to the
    /// collector, the speech host, the writer or a feed.
    /// </summary>
    [Fact]
    public async Task Program_DryRun_WritesTheReportAndSendsNothingAsync()
    {
        // Arrange
        await this.SeedWholeStateRootAsync();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        string address = "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        Dictionary<string, string?> values = this.Values(TwoBlocks);
        values[HostSettings.OtlpEndpointKey] = "http://" + address;
        values[DirectorSettings.SpeechBaseUrlKey] = "http://" + address + "/";
        values[WriterClientSettings.BaseUrlKey] = "http://" + address + "/";
        values[FeedListSettings.Key(0, FeedListSettings.UrlField)] = "https://" + address + "/rss";
        string[] before = this.Snapshot();

        // Act
        (int exitCode, string output, string errors) = await RunProgramAsync(values);

        // Assert
        Assert.Equal((0, string.Empty), (exitCode, errors));
        Assert.Equal(7, LinesOf(output, "day ").Length);
        Assert.All(output.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.Matches("^(note|block|episode|day|requests|stock|highest_requests|gate|limit) ", line));
        Assert.False(listener.Pending());
        Assert.Equal(before, this.Snapshot());
    }

    /// <summary>A setting on the command line after the switch counts: the switch takes no value.</summary>
    [Fact]
    public async Task Program_DryRunWithASettingAfterIt_ReadsTheSettingAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Values(TwoBlocks);
        values.Remove(HostSettings.StateRootKey);

        // Act
        (int exitCode, string output, string errors) = await RunProgramAsync(values, "--" + HostSettings.StateRootKey, this._stateRoot);

        // Assert
        Assert.Equal((0, string.Empty), (exitCode, errors));
        Assert.Equal(7, LinesOf(output, "day ").Length);
    }

    /// <summary>An as-run log that is there and cannot be opened has a line, and the report is that of an empty log.</summary>
    /// <param name="isLocked">Whether another process holds it; else the permission to read it is missing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_AsRunLogCannotBeOpened_GoesOnAsWithAnEmptyLogAsync(bool isLocked)
    {
        // Arrange
        await this.SeedShowAAsync();
        string log = new StateRootPaths(this._stateRoot).AsRun;
        File.Move(log, log + ".aside");
        (_, string without, _) = await this.RunAsync(TwoBlocks);
        File.Move(log + ".aside", log);
        int exitCode;
        string report;

        // Act
        using (IDisposable held = isLocked ? new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : DeniedAccess.To(log, DeniedRight.Read))
        {
            (exitCode, report, _) = await this.RunAsync(TwoBlocks);
        }

        // Assert
        Assert.Contains("note as_run_log=missing", without, StringComparison.Ordinal);
        Assert.Equal(without.Replace("note as_run_log=missing", "note as_run_log=unreadable", StringComparison.Ordinal), report);
        Assert.Equal(0, exitCode);
    }

    /// <summary>The program with a setting that is missing: exit code 78, the key on standard error and nothing on standard output.</summary>
    [Fact]
    public async Task Program_DryRunWithAMissingSetting_EndsWithExitCode78Async()
    {
        // Arrange
        Dictionary<string, string?> values = this.Values(TwoBlocks);
        values.Remove(PodcastSettings.FitAllowanceKey);

        // Act
        (int exitCode, string output, string errors) = await RunProgramAsync(values);

        // Assert
        Assert.Equal((78, string.Empty), (exitCode, output));
        Assert.Contains("LabRadio:Podcast:FitAllowance", errors, StringComparison.Ordinal);
    }

    /// <summary>One missing key of each group of settings that the radio reads ends the dry run with exit code 78 and the name of the key.</summary>
    [Theory]
    [InlineData(HostSettings.PortKey)]
    [InlineData(HostSettings.StateRootKey)]
    [InlineData(DirectorSettings.LeadInKey)]
    [InlineData(ProgrammeSettings.EntryGapKey)]
    [InlineData(FeedSettings.RequestTimeoutKey)]
    [InlineData(FeedListSettings.FeedsKey + ":0:" + FeedListSettings.UrlField)]
    [InlineData(TimetableSettings.TimetableKey)]
    [InlineData(PodcastSettings.FitAllowanceKey)]
    [InlineData(ArchiveSettings.MaxBytesKey)]
    [InlineData(WriterClientSettings.BaseUrlKey)]
    [InlineData(PlayoutSettings.IdleGapLimitKey)]
    [InlineData(LanPageSettings.TokenKey)]
    [InlineData(ReadOnlyTokenSettings.TokenKey)]
    public async Task RunAsync_MissingSetting_NamesTheKeyAsync(string key)
    {
        // Arrange & Act
        (int exitCode, string report, string errors) = await this.RunAsync(v => v.Remove(key));

        // Assert
        Assert.Equal((78, string.Empty), (exitCode, report));
        Assert.Contains(key, errors, StringComparison.Ordinal);
    }

    /// <summary>A state root that does not exist is a wrong setting, and it is not created.</summary>
    [Fact]
    public async Task RunAsync_StateRootThatDoesNotExist_EndsWithExitCode78Async()
    {
        // Arrange
        string missing = Path.Combine(this._stateRoot, "missing");

        // Act
        (int exitCode, _, string errors) = await this.RunAsync(v => v[HostSettings.StateRootKey] = missing);

        // Assert
        Assert.Equal(78, exitCode);
        Assert.Contains(HostSettings.StateRootKey, errors, StringComparison.Ordinal);
        Assert.False(Directory.Exists(missing));
    }

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>The first news feed and two lasting shows, with on-air hours of the given length.</summary>
    private static void AddShows(Dictionary<string, string?> values, string start, string end)
    {
        DirectorTestHost.ServeOnlyFirstFeed(values, new Uri("https://feed.example/rss"));
        DirectorTestHost.AddShow(values, 1, s_showA);
        DirectorTestHost.AddShow(values, 2, s_showB);
        values[ProgrammeSettings.OnAirStartKey] = start;
        values[ProgrammeSettings.OnAirEndKey] = end;
    }

    /// <summary>One hour from 06:00 with news, pairs and the first show, and its repeat.</summary>
    private static void TwoBlocks(Dictionary<string, string?> values)
    {
        AddShows(values, "06:00", "08:00");
        DirectorTestHost.AddBlock(values, 0, s_first);
        DirectorTestHost.AddBlock(values, 1, s_repeat);
    }

    /// <summary>Half an hour from 06:00 with the first show, half an hour with the given one, and one hour that repeats the first block.</summary>
    private static void ThreeBlocks(Dictionary<string, string?> values, string second)
    {
        AddShows(values, "06:00", "08:00");
        DirectorTestHost.AddBlock(values, 0, s_first);
        DirectorTestHost.AddBlock(values, 1, s_first with { Start = new TimeOnly(6, 30), News = false, Shows = [second] });
        DirectorTestHost.AddBlock(values, 2, s_repeat);
    }

    private static string[] LinesOf(string report, string start) =>
        [.. report.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(start, StringComparison.Ordinal))];

    /// <summary>The field of a block line that has the time of its fill.</summary>
    private static string FillOf(string line) => line.Split(' ').Single(field => field.StartsWith("fill=", StringComparison.Ordinal));

    /// <summary>An episode that was never requested; the higher number is the newer one.</summary>
    private static EpisodeRecord NotStored(FeedDefinition show, int number, int? seconds) =>
        EpisodeStoreSeed.Episode(string.Empty, number, new Uri("https://media." + show.Id + ".example/" + number + ".mp3"), s_now.AddDays(-20).AddHours(number), seconds, show: show);

    /// <summary>Runs the program of the director with these values as its environment.</summary>
    private static async Task<(int ExitCode, string Output, string Errors)> RunProgramAsync(Dictionary<string, string?> values, params string[] more)
    {
        string program = Path.ChangeExtension(typeof(DryRun).Assembly.Location, OperatingSystem.IsWindows() ? ".exe" : null);
        ProcessStartInfo start = new(program, [DryRun.Argument, .. more])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach ((string key, string? value) in values)
        {
            start.Environment[key.Replace(":", "__", StringComparison.Ordinal)] = value;
        }

        using Process process = Process.Start(start)!;
        try
        {
            Task<string> errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            return (process.ExitCode, output, await errors.ConfigureAwait(false));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>An episode with a small file whose record has the given measured length.</summary>
    private EpisodeRecord Stored(FeedDefinition show, int number, double seconds) =>
        EpisodeStoreSeed.Episode(this._stateRoot, number, new Uri("https://media." + show.Id + ".example/" + number + ".mp3"), s_now.AddDays(-20).AddHours(number), storedFrames: 1, tag: show.Id + number, show: show) with { Seconds = seconds };

    private Task WriteAsync(FeedDefinition show, params EpisodeRecord[] episodes) => EpisodeStoreSeed.WriteShowAsync(this._stateRoot, show.Id, episodes);

    /// <summary>One airing of an episode that no store has, so that the show has played.</summary>
    private Task PlayedAsync(FeedDefinition show) => EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-01", s_now.AddDays(-13), show.Id, "earlier");

    /// <summary>Five episodes of the first show: two that aired, one that is only stored, one that is not stored and one that states no length.</summary>
    private async Task SeedShowAAsync()
    {
        await this.WriteAsync(
            s_showA,
            this.Stored(s_showA, 1, 1200),
            this.Stored(s_showA, 2, 1500),
            NotStored(s_showA, 3, 1800),
            NotStored(s_showA, 4, seconds: null) with { PublishedAt = s_now.AddDays(-30) },
            this.Stored(s_showA, 5, 200)).ConfigureAwait(false);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-01", s_now.AddDays(-13), "show-a", EpisodeStoreSeed.EpisodeId(1)).ConfigureAwait(false);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-02", s_now.AddDays(-12), "show-a", EpisodeStoreSeed.EpisodeId(5)).ConfigureAwait(false);
    }

    /// <summary>A state root with a file of each kind that a dry run could read or touch, all of them written long ago.</summary>
    private async Task SeedWholeStateRootAsync()
    {
        await this.SeedShowAAsync().ConfigureAwait(false);
        await PairPoolSeed.WriteAsync(this._stateRoot, [(1, 5), (2, 6)]).ConfigureAwait(false);
        await StoriesSeed.WriteAsync(this._stateRoot, 100).ConfigureAwait(false);
        await StateSeed.PhraseAsync(this._stateRoot, "And now, Title of show-a, from Publisher of show-a.").ConfigureAwait(false);
        await StateSeed.BulletinAsync(this._stateRoot, s_now).ConfigureAwait(false);
        DateTimeOffset start = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
        await StateSeed.RunningOrderAsync(this._stateRoot, new RunningOrder("2026-12-14T0600", start, start.AddHours(1), [new RunningOrderEntry(0, 0, EntryKind.Ident, new string('a', 64), 2, 0, 0, "Placeholder", null, [])])).ConfigureAwait(false);
        Directory.CreateDirectory(new StateRootPaths(this._stateRoot).ProgrammeCheckpoints("2026-12-14T0700"));
        await File.WriteAllTextAsync(new StateRootPaths(this._stateRoot).Choices("2026-12-14T0700"), "damaged", TestContext.Current.CancellationToken).ConfigureAwait(false);
        DateTime written = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        foreach (string entry in this.Entries())
        {
            if (Directory.Exists(entry))
            {
                Directory.SetLastWriteTimeUtc(entry, written);
            }
            else
            {
                File.SetLastWriteTimeUtc(entry, written);
            }
        }
    }

    /// <summary>Pairs with the ids from 1 on whose clips have the given lengths by their records.</summary>
    private async Task WritePairsAsync(params double[] seconds)
    {
        IReadOnlyList<PairRecord> pool = await PairPoolSeed.WriteAsync(this._stateRoot, [.. seconds.Select((_, index) => (index + 1L, 5))]).ConfigureAwait(false);
        await PairPoolSeed.WritePoolAsync(this._stateRoot, pool.Zip(seconds, (record, length) => JsonSerializer.Serialize(record with { Seconds = length }, RecordJson.Options))).ConfigureAwait(false);
    }

    private string PoolWithoutRecord()
    {
        string pool = new StateRootPaths(this._stateRoot).PairPool;
        Directory.CreateDirectory(Path.GetDirectoryName(pool)!);
        return pool;
    }

    private string[] Entries() => [this._stateRoot, .. Directory.EnumerateFileSystemEntries(this._stateRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    /// <summary>The name, the write time and the bytes of every file, and the name and the write time of every folder.</summary>
    private string[] Snapshot() =>
        [.. this.Entries().Select(e => Path.GetRelativePath(this._stateRoot, e) + " " + File.GetLastWriteTimeUtc(e).ToString("O", CultureInfo.InvariantCulture) + " " + (File.Exists(e) ? BytesOf(e) : "folder"))];

    private static string BytesOf(string file)
    {
        // The log is open for writing in one test.
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private Dictionary<string, string?> Values(Action<Dictionary<string, string?>> change)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, new Uri("http://127.0.0.1:18081/"));
        change(values);
        return values;
    }

    private async Task<(int ExitCode, string Report, string Errors)> RunAsync(Action<Dictionary<string, string?>> change, TimeProvider? time = null)
    {
        using StringWriter output = new() { NewLine = "\n" };
        using StringWriter errors = new() { NewLine = "\n" };
        int exitCode = await DryRun.RunAsync(new ConfigurationBuilder().AddInMemoryCollection(this.Values(change)).Build(), time ?? new FakeTimeProvider(s_now), output, errors).ConfigureAwait(false);
        return (exitCode, output.ToString(), errors.ToString());
    }
}
