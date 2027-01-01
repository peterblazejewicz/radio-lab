// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Tests for what the director keeps of the as-run log: the facts of the whole log, the whole records of the programmes of the last
/// 8 days, and one read of the whole log.
/// </summary>
public sealed class AsRunIndexTests : IDisposable
{
    private const string Yesterday = "2026-12-14";
    private const string Today = "2026-12-15";
    private const string Development = "2026-12-15.1";
    private const string YearAgo = "2025-12-15";
    private const string ShowA = "show-a";
    private const string UnnamedShow = "first-show";

    /// <summary>A log of every kind of fact, one programme of a year ago included.</summary>
    private static readonly string[] s_lines =
    [
        Line(YearAgo, 0, "ended", "news_item", "item-old", "2025-12-15T07:01:00", "played"),
        Line(YearAgo, 1, "ended", "pair_japanese", "pair-1", "2025-12-15T07:02:00", "played"),
        Line(YearAgo, 2, "ended", "episode", "episode-1", "2025-12-15T07:30:00", "failed", "player_failed"),
        Line(Yesterday, 0, "started", "news_item", "item-1", "2026-12-14T07:00:00"),
        Line(Yesterday, 0, "ended", "news_item", "item-1", "2026-12-14T07:01:00", "played"),
        Line(Yesterday, 1, "ended", "news_item", "item-skipped", "2026-12-14T07:01:00", "skipped", "hard_out"),
        Line(Yesterday, 2, "ended", "pair_japanese", "pair-1", "2026-12-14T07:02:00", "played"),
        Line(Yesterday, 3, "ended", "episode", "episode-1", "2026-12-14T07:30:00", "played"),
        Line(Yesterday, 4, "ended", "episode", "episode-1", "2026-12-14T07:40:00", "played", feedId: ShowA),
        Line(Yesterday, 5, "started", "story", "story-1", "2026-12-14T07:41:00"),
        Line(Yesterday, 5, "ended", "story", "story-1", "2026-12-14T07:45:00", "played"),

        // These count for no fact: they did not play to the end, or they are not the end.
        Line(Yesterday, 6, "ended", "pair_japanese", "pair-skipped", "2026-12-14T07:46:00", "skipped", "hard_out"),
        Line(Yesterday, 7, "ended", "episode", "episode-skipped", "2026-12-14T07:46:00", "skipped", "player_failed", "show-skipped"),
        Line(Yesterday, 8, "started", "episode", "episode-started", "2026-12-14T07:46:00", "failed", "player_failed"),
        Line(Yesterday, 9, "started", "news_item", "item-started", "2026-12-14T07:46:00", "played"),
        Line(Development, 0, "ended", "news_item", "item-development", "2026-12-15T06:01:00", "played"),
        Line(Development, 1, "ended", "pair_japanese", "pair-2", "2026-12-15T06:02:00", "played"),
        Line(Development, 2, "ended", "episode", "episode-2", "2026-12-15T06:30:00", "played", feedId: "show-of-a-development-run"),
        Line(Development, 3, "started", "story", "story-1", "2026-12-15T06:31:00"),
        Line(Today, null, "ended", "programme", null, "2026-12-15T07:00:00", "skipped", "missed_slot"),
        Line(Today, null, "silence", "programme", null, "2026-12-15T07:00:00", outcome: null, "nothing_fits"),
        Line(Today, 100_000, "started", "story", "story-1", "2026-12-15T08:00:00"),
    ];

    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A running order of two entries.</summary>
    private static readonly RunningOrder s_order = new(
        Today,
        s_now.AddHours(-1),
        s_now,
        [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0)]);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-as-run-index-").FullName;
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly StateRootPaths _paths;
    private readonly AsRunIndex _index;

    /// <summary>Initializes a new instance of the <see cref="AsRunIndexTests"/> class.</summary>
    public AsRunIndexTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(this._paths.AsRun)!);
        this._index = this.Create();
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// The facts of a log of every kind of record, a year old one included: they are the same when the log is there at the first question
    /// and when a question comes after each line, and each index reads the whole log once.
    /// </summary>
    [Fact]
    public async Task Facts_LogOfEveryKindOfRecord_AreThoseOfTheWholeLogAsync()
    {
        // Arrange
        foreach (string line in s_lines)
        {
            await this.WriteAsync(line);
            _ = this._index.ProgrammeIds();
        }

        AsRunIndex late = this.Create();

        // Act
        string[] facts = Facts(this._index);
        string[] factsOfOneRead = Facts(late);

        // Assert
        Assert.Equal(
            [
                "programmes 2025-12-15 2026-12-14 2026-12-15 2026-12-15.1",
                "terminal 2026-12-15=MissedSlot",
                "played item-1 item-development item-old",
                "aired item-1 item-old",
                "pairs of scheduled programmes pair-1=2",
                "pairs of every run pair-1=2 pair-2=1",
                "episode first-show/episode-1 2026-12-14T07:30:00 failed 1 2025-12-15T07:30:00",
                "episode show-a/episode-1 2026-12-14T07:40:00 failed 0 ",
                "shows first-show show-a show-of-a-development-run",
                "story story-1 2026-12-14T07:41:00 2026-12-15T08:00:00",
            ],
            facts);
        Assert.Equal(facts, factsOfOneRead);
        Assert.Equal((1, 1), (this._index.CompleteReads, late.CompleteReads));
    }

    /// <summary>
    /// The records without a feed id and those of the named feed are one show: the last airing and the last failure are the latest of both,
    /// also when an earlier time is written later, and a programme with a failure in both counts once.
    /// </summary>
    [Fact]
    public async Task EpisodeAirings_RecordsWithAndWithoutTheFeedId_AreOneEpisodeAsync()
    {
        // Arrange
        await this.WriteAsync(
            Line(Yesterday, 1, "ended", "episode", "episode-1", "2026-12-14T07:30:00", "played"),
            Line(Yesterday, 2, "ended", "episode", "episode-1", "2026-12-14T07:20:00", "played"),
            Line(Yesterday, 3, "ended", "episode", "episode-1", "2026-12-14T07:10:00", "played", feedId: ShowA),
            Line(Yesterday, 4, "ended", "episode", "episode-1", "2026-12-14T08:30:00", "failed", "player_failed"),
            Line(Yesterday, 5, "ended", "episode", "episode-1", "2026-12-14T08:20:00", "failed", "player_failed"),
            Line(Yesterday, 6, "ended", "episode", "episode-1", "2026-12-14T08:10:00", "failed", "player_failed", ShowA),
            Line(Today, 1, "ended", "episode", "episode-1", "2026-12-15T07:30:00", "failed", "sink_unavailable", ShowA));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._index.EpisodeAirings(ShowA);

        // Assert
        Assert.Equal([new EpisodeAiring(ShowA, "episode-1", At("2026-12-14T07:30:00"), 1, At("2026-12-14T08:30:00"))], airings);
    }

    /// <summary>
    /// The items aired in the last hours go by the last airing of each: at the edge it still counts, a minute later it does not, and an
    /// earlier time that is written later changes nothing.
    /// </summary>
    /// <param name="minutes">The minutes from the last airing to the question.</param>
    /// <param name="counts">Whether the item counts.</param>
    [Theory]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public async Task AiredItemIdsWithin_LastAiringAtTheEdge_CountsAsync(int minutes, bool counts)
    {
        // Arrange
        await this.WriteAsync(
            Line(Today, 1, "ended", "news_item", "item-1", "2026-12-15T09:00:00", "played"),
            Line(Today, 2, "ended", "news_item", "item-1", "2026-12-15T08:00:00", "played"),
            Line(Development, 1, "ended", "news_item", "item-development", "2026-12-15T09:00:00", "played"));

        // Act
        IReadOnlySet<string> aired = this._index.AiredItemIdsWithin(At("2026-12-15T09:00:00").AddMinutes(minutes), TimeSpan.FromHours(2));

        // Assert
        Assert.Equal(counts ? ["item-1"] : [], aired);
    }

    /// <summary>
    /// The records of a programme are kept whole while its last one is at most 8 days old, and leave together, also when they were read
    /// long before; that the programme has records stays known.
    /// </summary>
    /// <param name="secondsOverEightDays">The age of the last record beyond 8 days.</param>
    /// <param name="kept">The number of whole records at the question.</param>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    public async Task RecordsOf_LastRecordEightDaysOld_LeavesTheProgrammeWholeOrGoneAsync(int secondsOverEightDays, int kept)
    {
        // Arrange
        await this.WriteAsync(
            Line(Today, 0, "ended", "ident", null, "2026-12-15T10:00:00", "played"),
            Line(Today, 1, "ended", "news_item", "item-1", "2026-12-15T11:00:00", "played"));
        int before = this._index.RecordsOf(Today).Count;

        // Act
        this._time.SetUtcNow(At("2026-12-15T11:00:00").AddDays(8).AddSeconds(secondsOverEightDays));
        IReadOnlyList<AsRunEntry> after = this._index.RecordsOf(Today);
        IReadOnlyList<AsRunEntry> afterARestart = this.Create().RecordsOf(Today);

        // Assert
        Assert.Equal((2, kept, kept), (before, after.Count, afterARestart.Count));
        Assert.True(this._index.HasRecord(Today));
        Assert.Equal([Today], this._index.ProgrammeIds());
    }

    /// <summary>
    /// A programme whose records left before a later one of it was read does not come back in part: it would look unfinished.
    /// </summary>
    [Fact]
    public async Task RecordsOf_LaterRecordOfAnOldProgramme_GivesNoPartOfItAsync()
    {
        // Arrange
        await this.WriteAsync(
            Line("2026-12-05", 0, "ended", "ident", null, "2026-12-05T07:00:00", "played"),
            Line(Yesterday, 0, "ended", "ident", null, "2026-12-14T07:00:00", "played"),
            Line("2026-12-05", 1, "ended", "news_item", "item-1", "2026-12-14T08:00:00", "played"));

        // Act
        IReadOnlyList<AsRunEntry> records = this._index.RecordsOf("2026-12-05");

        // Assert
        Assert.Empty(records);
        Assert.True(this._index.HasEnded("2026-12-05", s_order));
        Assert.Equal(["item-1"], this._index.AiredItemIds());
    }

    /// <summary>
    /// A programme has ended by its whole records and its running order; one whose records are over 8 days old has ended whatever they
    /// were, and one without a record has not.
    /// </summary>
    /// <param name="records">The entries of the running order with an <c>ended</c> record, 0 for none.</param>
    /// <param name="daysLater">The days from the records to the question.</param>
    /// <param name="expected">Whether the programme has ended.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(2, 0, true)]
    [InlineData(1, 9, true)]
    [InlineData(0, 9, false)]
    public async Task HasEnded_RecordsAndAge_DecideAsync(int records, int daysLater, bool expected)
    {
        // Arrange
        await this.WriteAsync([.. Enumerable.Range(0, records).Select(i => Line(Today, i, "ended", "ident", null, "2026-12-15T11:00:00", "played"))]);
        this._time.Advance(TimeSpan.FromDays(daysLater));

        // Act
        bool ended = this._index.HasEnded(Today, s_order);

        // Assert
        Assert.Equal(expected, ended);
    }

    /// <summary>A silence is one of the whole records of its programme and ends nothing.</summary>
    [Fact]
    public async Task HasEnded_SilenceRecordOnly_IsFalseAsync()
    {
        // Arrange
        await this.WriteAsync(Line(Today, null, "silence", "programme", null, "2026-12-15T07:00:00", outcome: null, "nothing_fits"));

        // Act
        bool ended = this._index.HasEnded(Today, s_order);

        // Assert
        Assert.False(ended);
        Assert.Empty(this._index.TerminalProgrammes());
        Assert.Equal(AsRunEvent.Silence, Assert.Single(this._index.RecordsOf(Today)).Event);
    }

    /// <summary>
    /// A programme with silences alone counts as one without a record of its own, also when they are so old that they are not kept whole; its id
    /// is taken all the same. One other record of it, of fill too, is a record.
    /// </summary>
    /// <param name="daysLater">The days from the silence to the question.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public async Task HasRecord_SilenceRecordOnly_IsFalseAsync(int daysLater)
    {
        // Arrange
        await this.WriteAsync(
            Line(Today, null, "silence", "programme", null, "2026-12-15T07:00:00", outcome: null, "nothing_fits"),
            Line(Development, null, "silence", "programme", null, "2026-12-15T07:00:00", outcome: null, "nothing_fits"),
            Line(Development, 100000, "ended", "pair_japanese", "pair-1", "2026-12-15T07:01:00", "played"));
        this._time.Advance(TimeSpan.FromDays(daysLater));

        // Act
        (bool Any, bool Planned, bool Ended) silent = (this._index.HasRecord(Today), this._index.HasPlannedRecord(Today), this._index.HasEnded(Today, order: null));
        (bool Any, bool Planned, bool Ended) filled = (this._index.HasRecord(Development), this._index.HasPlannedRecord(Development), this._index.HasEnded(Development, order: null));

        // Assert
        Assert.Equal((false, false, false), silent);
        Assert.Equal((true, false, daysLater > 8), filled);
        Assert.Equal([Today, Development], this._index.ProgrammeIds().Order(StringComparer.Ordinal));
    }

    /// <summary>The last programme-level record of a programme gives the reason.</summary>
    [Fact]
    public async Task TerminalProgrammes_TwoRecords_GivesTheReasonOfTheLastAsync()
    {
        // Arrange
        await this.WriteAsync(
            Line(Today, null, "ended", "programme", null, "2026-12-15T07:00:00", "skipped", "preparation_timeout"),
            Line(Today, null, "ended", "programme", null, "2026-12-15T07:00:00", "skipped", "hard_out"));

        // Act
        IReadOnlyDictionary<string, AsRunReason?> terminal = this._index.TerminalProgrammes();

        // Assert
        Assert.Equal([KeyValuePair.Create<string, AsRunReason?>(Today, AsRunReason.HardOut)], terminal);
    }

    /// <summary>What a question gave does not change with the records that follow.</summary>
    [Fact]
    public async Task Facts_RecordsWrittenAfterTheAnswer_DoNotChangeItAsync()
    {
        // Arrange
        await this.WriteAsync(s_lines);
        IReadOnlyList<AsRunEntry> records = this._index.RecordsOf(Yesterday);
        IReadOnlySet<string> programmes = this._index.ProgrammeIds();
        IReadOnlySet<string> played = this._index.PlayedItemIds();
        IReadOnlySet<string> aired = this._index.AiredItemIds();
        IReadOnlyDictionary<string, AsRunReason?> terminal = this._index.TerminalProgrammes();
        IReadOnlyDictionary<string, int> scheduledPairs = this._index.PairAirings(scheduledOnly: true);
        IReadOnlyDictionary<string, int> pairs = this._index.PairAirings(scheduledOnly: false);
        IReadOnlyList<DateTimeOffset> starts = this._index.StoryStarts()["story-1"];
        int[] before = Counts();

        // Act
        await this.WriteAsync(
            Line(Yesterday, 6, "ended", "news_item", "item-new", "2026-12-14T08:00:00", "played"),
            Line(Yesterday, 7, "ended", "pair_japanese", "pair-new", "2026-12-14T08:01:00", "played"),
            Line(Yesterday, 8, "started", "story", "story-1", "2026-12-14T08:02:00"),
            Line("2026-12-16", null, "ended", "programme", null, "2026-12-15T08:00:00", "skipped", "hard_out"));
        _ = this._index.ProgrammeIds();

        // Assert
        Assert.Equal(before, Counts());

        int[] Counts() => [records.Count, programmes.Count, played.Count, aired.Count, terminal.Count, scheduledPairs.Count, pairs.Count, starts.Count];
    }

    /// <summary>A record is seen by the question that follows its write, and no write after the first question causes a second whole read.</summary>
    [Fact]
    public async Task RecordsOf_RecordJustWritten_IsSeenAsync()
    {
        // Arrange
        using AsRunLog log = new(this._paths, this._index, TestSettings.CreateNewsroomStatus(this._time), this._time);
        List<int> seen = [];

        // Act
        foreach (RunningOrderEntry entry in s_order.Entries)
        {
            await log.RecordStartedAsync(s_order, entry, TestContext.Current.CancellationToken);
            seen.Add(this._index.RecordsOf(Today).Count);
            await log.RecordEntryAsync(s_order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            seen.Add(this._index.RecordsOf(Today).Count);
        }

        // Assert
        Assert.Equal([1, 2, 3, 4], seen);
        Assert.Equal(1, this._index.CompleteReads);
    }

    /// <summary>A log that got shorter is folded again from its start: nothing of the earlier facts stays.</summary>
    [Fact]
    public async Task Facts_LogGotShorter_StartAgainAsync()
    {
        // Arrange
        await this.WriteAsync(s_lines);
        _ = this._index.ProgrammeIds();

        // Act
        await File.WriteAllTextAsync(this._paths.AsRun, Line("2026-12-13", 0, "ended", "ident", null, "2026-12-13T07:00:00", "played") + "\n", TestContext.Current.CancellationToken);
        string[] facts = Facts(this._index);

        // Assert
        Assert.Equal(["programmes 2026-12-13", "terminal", "played", "aired", "pairs of scheduled programmes", "pairs of every run", "shows"], facts);
        Assert.Empty(this._index.RecordsOf(Yesterday));
        Assert.False(this._index.HasRecord(Yesterday));
        Assert.Single(this._index.RecordsOf("2026-12-13"));
    }

    /// <summary>Questions of several threads at once each get the facts of the whole log, from one read of it.</summary>
    [Fact]
    public async Task Facts_AskedByManyThreadsAtOnce_CountEachRecordOnceAsync()
    {
        // Arrange
        await this.WriteAsync([.. Enumerable.Range(0, 2_000).Select(i => Line(Today, i, "ended", "pair_japanese", "pair-" + (i % 10), "2026-12-15T07:00:00", "played"))]);
        int[] counts = new int[16];

        // Act
        Parallel.For(0, counts.Length, new ParallelOptions { MaxDegreeOfParallelism = counts.Length }, i => counts[i] = i % 2 == 0 ? this._index.RecordsOf(Today).Count : this._index.PairAirings(scheduledOnly: true).Values.Sum());

        // Assert
        Assert.All(counts, count => Assert.Equal(2_000, count));
        Assert.Equal(1, this._index.CompleteReads);
    }

    /// <summary>Every fact of an index as text, in ordinal order within a fact.</summary>
    private static string[] Facts(AsRunIndex index) =>
    [
        Join("programmes", index.ProgrammeIds()),
        Join("terminal", index.TerminalProgrammes().Select(t => $"{t.Key}={t.Value}")),
        Join("played", index.PlayedItemIds()),
        Join("aired", index.AiredItemIds()),
        Join("pairs of scheduled programmes", index.PairAirings(scheduledOnly: true).Select(p => $"{p.Key}={p.Value}")),
        Join("pairs of every run", index.PairAirings(scheduledOnly: false).Select(p => $"{p.Key}={p.Value}")),
        .. index.EpisodeAirings(UnnamedShow).Select(a => $"episode {a.FeedId}/{a.EpisodeId} {a.LastPlayedAt:s} failed {a.FailedProgrammes} {a.LastFailedAt:s}").Order(StringComparer.Ordinal),
        Join("shows", index.PlayedFeedIds(UnnamedShow)),
        .. index.StoryStarts().Select(s => Join("story " + s.Key, s.Value.Select(at => at.ToString("s", CultureInfo.InvariantCulture)))),
    ];

    private static string Join(string name, IEnumerable<string> values) => string.Join(' ', values.Order(StringComparer.Ordinal).Prepend(name));

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time + "+00:00", CultureInfo.InvariantCulture);

    private static string Line(string programmeId, int? entryIndex, string asRunEvent, string kind, string? refId, string at, string? outcome = null, string? reason = null, string? feedId = null) =>
        $$"""{"programme_id":"{{programmeId}}","entry_index":{{entryIndex?.ToString(CultureInfo.InvariantCulture) ?? "null"}},"event":"{{asRunEvent}}","kind":"{{kind}}","ref_ids":[{{Quoted(refId)}}],"scheduled_at":"{{at}}+00:00","at":"{{at}}+00:00","outcome":{{Quoted(outcome) ?? "null"}},"reason":{{Quoted(reason) ?? "null"}}{{(feedId is null ? string.Empty : ",\"feed_id\":" + Quoted(feedId))}}}""";

    private static string? Quoted(string? text) => text is null ? null : "\"" + text + "\"";

    private AsRunIndex Create() => new(this._paths, this._time, NullLogger<AsRunIndex>.Instance);

    private Task WriteAsync(params string[] lines) => File.AppendAllLinesAsync(this._paths.AsRun, lines, TestContext.Current.CancellationToken);
}
