// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using static LabRadio.Tests.Support.DayChecks;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// Whole broadcast days from 07:00 to 21:00 on a fake clock: fourteen blocks of an hour, four of them with news, the second half of the
/// day repeating the first one. The feeds, the enclosures, the speech host, the writer host and the player are fakes; everything between
/// them is the director as it runs.
/// </summary>
public sealed class BroadcastDayTests
{
    /// <summary>The director runs for the whole UTC day, so that the requests of the day are all there.</summary>
    private static readonly DateTimeOffset s_start = SimulatedBroadcast.At(0);

    /// <summary>
    /// The new bulletins at the fetches before the four blocks with news, as a dated show has them: several on a day, and at times none since
    /// the last fetch.
    /// </summary>
    private static readonly (int Number, DateTimeOffset PublishedAt)[][] s_bulletins =
    [
        [(301, SimulatedBroadcast.At(5))],
        [(302, SimulatedBroadcast.At(8)), (303, SimulatedBroadcast.At(9))],
        [],
        [(304, SimulatedBroadcast.At(16)), (305, SimulatedBroadcast.At(17))],
    ];

    /// <summary>
    /// A day with new stories at every fetch and fourteen new episodes, which the stock and the preparations download, so that each block of
    /// the first half has one. Each block with news airs the stories of the last fetch before it, and no bulletin takes their place.
    /// </summary>
    [Fact]
    public async Task Broadcast_NewEpisodes_HasNoGapAsync()
    {
        // Arrange
        BroadcastContent content = new() { News = BroadcastContent.NewStories(s_start), Bulletins = s_bulletins };
        content.New.AddRange(BroadcastContent.LongEpisodes);
        content.Aired.AddRange(BroadcastContent.ShortEpisodes);
        using SimulatedBroadcast broadcast = await SimulatedBroadcast.StartAsync(s_start, ADay, content);

        // Act
        await AirTheDayAsync(broadcast);

        // Assert
        AssertHasNoGap(broadcast);
        AssertAirsNewStories(broadcast);
        string[] fresh = [.. BroadcastContent.LongEpisodes.Select(e => EpisodeStoreSeed.EpisodeId(e.Number))];
        Assert.All(broadcast.Blocks.Take(7), block => Assert.Contains(broadcast.Left().Records, r => r.ProgrammeId == block.Id && r.Event == AsRunEvent.Started && r.RefIds.Intersect(fresh).Any()));
    }

    /// <summary>A second request for an episode that the stock has downloaded is one that the day has left behind.</summary>
    [Fact]
    public async Task Left_SecondRequestForAStockedEpisode_IsListedAsync()
    {
        // Arrange
        BroadcastContent content = new() { News = BroadcastContent.NewStories(s_start) };
        content.New.AddRange(BroadcastContent.LongEpisodes);
        content.Aired.AddRange(BroadcastContent.ShortEpisodes);
        using SimulatedBroadcast broadcast = await SimulatedBroadcast.StartAsync(s_start, ADay, content);
        await broadcast.RunToAsync(SimulatedBroadcast.At(9));
        string[] stocked = [.. broadcast.Host.Host.Logs.Messages.Where(m => m.StartsWith("Episode for the stock:", StringComparison.Ordinal))];
        ClipRequest first = broadcast.Host.Enclosures.Requests.First(r =>
            stocked.Any(m => m.Contains(EpisodeStoreSeed.EpisodeIdOrigin + Path.GetFileNameWithoutExtension(r.Path) + ";", StringComparison.Ordinal)));
        IReadOnlyList<string> before = broadcast.Left().Requested;
        using HttpClientHandler handler = new() { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator };
        using HttpClient client = new(handler);

        // Act
        _ = await client.GetByteArrayAsync(new Uri(broadcast.Host.Enclosures.LocalhostOrigin, first.Path), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            before.Append(EpisodeStoreSeed.EpisodeIdOrigin + Path.GetFileNameWithoutExtension(first.Path)).Order(),
            broadcast.Left().Requested.Order());
    }

    /// <summary>A day on which the shows have no new episode, so that every episode comes from the archive.</summary>
    [Fact]
    public async Task Broadcast_ReplaysOnly_HasNoGapAsync()
    {
        // Arrange
        BroadcastContent content = new() { News = BroadcastContent.NewStories(s_start), Bulletins = s_bulletins };
        content.Aired.AddRange([.. BroadcastContent.LongEpisodes, .. BroadcastContent.ShortEpisodes]);
        using SimulatedBroadcast broadcast = await SimulatedBroadcast.StartAsync(s_start, ADay, content);

        // Act
        await AirTheDayAsync(broadcast);

        // Assert
        AssertHasNoGap(broadcast);
        AssertAirsNewStories(broadcast);
        Assert.DoesNotContain(broadcast.Host.Enclosures.Requests, r => r.Path.StartsWith(ProgrammeRig.EnclosurePathPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// A day on which the news feed gives the same five stories at every fetch. The first news block takes them. Each later one airs a bulletin
    /// of the dated show, the newest that has not aired: the block at 14:00, before which the feed has no new one, takes the older one of the
    /// two that the fetch before 10:00 found.
    /// </summary>
    [Fact]
    public async Task Broadcast_NoNewStory_HasNoGapAsync()
    {
        // Arrange
        FeedItem[] stories = BroadcastContent.NewStories(s_start)[0][..5];
        BroadcastContent content = new() { News = [stories], Bulletins = s_bulletins };
        content.New.AddRange(BroadcastContent.LongEpisodes);
        content.Aired.AddRange(BroadcastContent.ShortEpisodes);
        using SimulatedBroadcast broadcast = await SimulatedBroadcast.StartAsync(s_start, ADay, content);

        // Act
        await AirTheDayAsync(broadcast);

        // Assert
        AssertHasNoGap(broadcast);
        Assert.Equal(
            [
                .. stories.Select(s => ("2026-12-15T0700", s.ItemId)),
                ("2026-12-15T1000", EpisodeStoreSeed.EpisodeId(303)), ("2026-12-15T1400", EpisodeStoreSeed.EpisodeId(302)), ("2026-12-15T1800", EpisodeStoreSeed.EpisodeId(305)),
            ],
            NewsOf(broadcast.Left()));
    }

    /// <summary>
    /// The checks of a day without a gap find each wrong record in a day of two blocks that is right but for it, and nothing in the day that
    /// is right, also when it is at the limits.
    /// </summary>
    /// <param name="wrong">What is wrong.</param>
    /// <param name="faults">The faults that the checks report.</param>
    [Theory]
    [InlineData("nothing")]
    [InlineData("nothing, at the limits")]
    [InlineData("a gap", "Nothing was on air from 07:59:49 to 08:00:00.")]
    [InlineData("an early start", "2026-12-15T0800 started at 07:58:59.")]
    [InlineData("a late start", "2026-12-15T0800 started at 08:00:11.")]
    [InlineData("a block that did not start", "2026-12-15T0700 did not start.")]
    [InlineData("a block without its ident", "2026-12-15T0800 started with Episode.")]
    [InlineData("no sign-off", "The day had 0 sign-offs.", "A silence of 28 s is recorded at 08:59:32: NothingFits.")]
    [InlineData("a second sign-off", "The day had 2 sign-offs.")]
    [InlineData("an early sign-off", "The day signed off at 08:58:59.")]
    [InlineData("a silence", "A silence of 28 s is recorded at 07:30:00: NothingFits.")]
    [InlineData("a gap that is recorded", "A silence of 11 s is recorded at 07:59:49: NothingFits.")]
    [InlineData("a gap with a shorter record", "Nothing was on air from 07:59:49 to 08:00:00.", "A silence of 8 s is recorded at 07:59:49: NothingFits.")]
    [InlineData("an episode for the third time", "https://podcast.example/episodes/1 started 3 times in the day.")]
    public void AirFaultsOf_OneWrongRecord_NamesIt(string wrong, params string[] faults)
    {
        // Arrange
        Block[] blocks = [BlockAt(7, last: false), BlockAt(8, last: true)];
        AsRunEntry[] first = [.. Aired(0, 0, EntryKind.Ident, "07:00:00", "07:00:01"), .. Aired(0, 1, EntryKind.Episode, "07:00:02", "07:59:49")];
        AsRunEntry[] ident = Aired(1, 0, EntryKind.Ident, "07:59:50", "07:59:51");
        AsRunEntry[] episode = Aired(1, 1, EntryKind.Episode, "07:59:52", "08:59:30");
        AsRunEntry[] signOff = [.. Aired(1, 2, EntryKind.SignOff, "08:59:31", "08:59:32"), Silence(1, "08:59:32")];
        AsRunEntry[] records = wrong switch
        {
            "nothing" => [.. first, .. ident, .. episode, .. signOff],
            "nothing, at the limits" =>
            [
                .. Aired(0, 0, EntryKind.Ident, "07:00:10", "07:00:11"), .. Aired(0, 1, EntryKind.Episode, "07:00:21", "07:58:59"),
                .. Aired(1, 0, EntryKind.Ident, "07:59:00", "07:59:01"), .. Aired(1, 1, EntryKind.Episode, "07:59:02", "08:59:00"), .. Aired(1, 2, EntryKind.SignOff, "08:59:00", "08:59:01"),
            ],
            "a gap" => [.. first, .. Aired(1, 0, EntryKind.Ident, "08:00:00", "08:00:01"), .. Aired(1, 1, EntryKind.Episode, "08:00:02", "08:59:30"), .. signOff],
            "a gap that is recorded" => [.. first, Silence(0, "07:59:49", 11), .. Aired(1, 0, EntryKind.Ident, "08:00:00", "08:00:01"), .. Aired(1, 1, EntryKind.Episode, "08:00:02", "08:59:30"), .. signOff],
            "a gap with a shorter record" => [.. first, Silence(0, "07:59:49", 8), .. Aired(1, 0, EntryKind.Ident, "08:00:00", "08:00:01"), .. Aired(1, 1, EntryKind.Episode, "08:00:02", "08:59:30"), .. signOff],
            "an early start" =>
            [
                .. Aired(0, 0, EntryKind.Ident, "07:00:00", "07:00:01"), .. Aired(0, 1, EntryKind.Episode, "07:00:02", "07:58:58"),
                .. Aired(1, 0, EntryKind.Ident, "07:58:59", "07:59:00"), .. Aired(1, 1, EntryKind.Episode, "07:59:01", "08:59:30"), .. signOff,
            ],
            "a late start" =>
            [
                .. first[..2], .. Aired(0, 1, EntryKind.Episode, "07:00:02", "08:00:10"),
                .. Aired(1, 0, EntryKind.Ident, "08:00:11", "08:00:12"), .. Aired(1, 1, EntryKind.Episode, "08:00:13", "08:59:30"), .. signOff,
            ],
            "a block that did not start" => [.. ident, .. episode, .. signOff],
            "a block without its ident" => [.. first, .. episode, .. signOff],
            "no sign-off" => [.. first, .. ident, .. episode, signOff[^1]],
            "a second sign-off" => [.. first, .. ident, .. episode, .. signOff[..2], .. Aired(1, 3, EntryKind.SignOff, "08:59:33", "08:59:34")],
            "an early sign-off" => [.. first, .. ident, .. Aired(1, 1, EntryKind.Episode, "07:59:52", "08:58:58"), .. Aired(1, 2, EntryKind.SignOff, "08:58:59", "08:59:00")],
            "a silence" => [.. first, Silence(0, "07:30:00"), .. ident, .. episode, .. signOff],
            "an episode for the third time" => [.. first, .. ident, .. Aired(1, 1, EntryKind.Episode, "07:59:52", "08:30:00"), .. Aired(1, 2, EntryKind.Episode, "08:30:01", "08:59:30"), .. signOff],
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "No such record."),
        };

        // Act
        List<string> found = AirFaultsOf(blocks, records);

        // Assert
        Assert.Equal(faults, found);

        static Block BlockAt(int hour, bool last) =>
            new($"2026-12-15T{hour:D2}00", new DateOnly(2026, 12, 15), SimulatedBroadcast.At(hour), SimulatedBroadcast.At(hour + 1), News: false, Pairs: false, ["show-a"], Repeats: null, last);

        static DateTimeOffset At(string time) => new(new DateOnly(2026, 12, 15), TimeOnly.Parse(time, CultureInfo.InvariantCulture), TimeSpan.Zero);

        AsRunEntry[] Aired(int block, int index, EntryKind kind, string from, string to)
        {
            string[] refIds = kind == EntryKind.Episode ? ["https://podcast.example/episodes/1"] : [];
            AsRunEntry ended = new(blocks[block].Id, index, AsRunEvent.Ended, kind, refIds, blocks[block].PlannedStart, At(to), AsRunOutcome.Played, null);
            return [ended with { Event = AsRunEvent.Started, At = At(from), Outcome = null }, ended];
        }

        AsRunEntry Silence(int block, string from, int seconds = 28) =>
            new(blocks[block].Id, null, AsRunEvent.Silence, EntryKind.Programme, [], blocks[block].PlannedStart, At(from), null, AsRunReason.NothingFits, Seconds: seconds);
    }

    /// <summary>The check of the requests counts each host and each UTC day for itself, and allows twenty.</summary>
    /// <param name="today">The requests to one host before midnight.</param>
    /// <param name="tomorrow">Those from midnight on.</param>
    /// <param name="faults">The faults that the check reports.</param>
    [Theory]
    [InlineData(20, 20)]
    [InlineData(21, 0, "feed.example had 21 requests on 2026-12-15.")]
    [InlineData(0, 21, "feed.example had 21 requests on 2026-12-16.")]
    public void RequestFaultsOf_TwoDaysOfOneHost_CountsEachDay(int today, int tomorrow, params string[] faults)
    {
        // Arrange
        DateTimeOffset midnight = SimulatedBroadcast.At(0).AddDays(1);
        IEnumerable<(string Host, DateTimeOffset At)> requests =
        [
            .. Enumerable.Range(1, today).Select(n => ("feed.example", midnight.AddSeconds(-n))),
            .. Enumerable.Range(0, tomorrow).Select(n => ("feed.example", midnight.AddSeconds(n))),
            ("news.example", midnight.AddSeconds(-1)),
        ];

        // Act
        List<string> found = RequestFaultsOf(requests);

        // Assert
        Assert.Equal(faults, found);
    }

    /// <summary>Fourteen blocks of an hour from 07:00, each with pairs and the shows, four with news; the last seven repeat the first seven.</summary>
    private static void ADay(IDictionary<string, string?> values)
    {
        BroadcastContent.AddShows(values);
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        values[ProgrammeSettings.OnAirEndKey] = "21:00";
        string[] shows = [.. BroadcastContent.Shows.Select(s => s.Id)];
        for (int index = 0; index < 14; index++)
        {
            bool isRepeat = index >= 7;
            DirectorTestHost.AddBlock(values, index, new TimetableEntry(new TimeOnly(7 + index, 0), News: index is 0 or 3 or 7 or 11, Pairs: true, isRepeat ? [] : shows, isRepeat ? new TimeOnly(index, 0) : null));
        }
    }

    /// <summary>Runs the clock to midnight. In the middle of each block the status is asked for, which reads both logs.</summary>
    private static async Task AirTheDayAsync(SimulatedBroadcast broadcast)
    {
        foreach (Block block in broadcast.Blocks)
        {
            await broadcast.RunToAsync(block.PlannedStart.AddMinutes(30)).ConfigureAwait(false);
            _ = await broadcast.Host.Services.GetRequiredService<StationStatus>().ReadAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        await broadcast.RunToAsync(s_start.AddDays(1)).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the whole day: nothing is wrong on air, no story and no bulletin is in two running orders or on air twice, no host gets too many
    /// requests, and each log is read from its start once.
    /// </summary>
    private static void AssertHasNoGap(SimulatedBroadcast broadcast)
    {
        DayLeft left = broadcast.Left();
        Assert.Empty(AirFaultsOf(broadcast.Blocks, left.Records));
        Assert.Empty(FaultsOf(left));
        Assert.Empty(RequestFaultsOf(broadcast.Host.Enclosures.Requests.Select(r => (r.Host, r.Start))));
        Assert.Equal((1, 1), (broadcast.AsRun.CompleteReads, broadcast.Host.Services.GetRequiredService<GateResultIndex>().CompleteReads));
    }

    /// <summary>Checks that each of the four blocks with news airs the five newest stories of the last fetch before it, and no bulletin.</summary>
    private static void AssertAirsNewStories(SimulatedBroadcast broadcast)
    {
        FeedItem[][] stories = BroadcastContent.NewStories(s_start);
        Assert.Equal(
            [
                .. stories[2][..5].Select(s => ("2026-12-15T0700", s.ItemId)), .. stories[3][..5].Select(s => ("2026-12-15T1000", s.ItemId)),
                .. stories[4][..5].Select(s => ("2026-12-15T1400", s.ItemId)), .. stories[5][..5].Select(s => ("2026-12-15T1800", s.ItemId)),
            ],
            NewsOf(broadcast.Left()));
    }
}
