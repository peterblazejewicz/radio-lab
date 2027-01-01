// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Playout;

/// <summary>Tests for the as-run log service and reader. Field names and texts are literals.</summary>
public sealed class AsRunLogTests : IDisposable
{
    private const string ProgrammeId = "2026-12-15";
    private const string AsRunFile = "as-run/as-run.jsonl";
    private const string ItemA = "https://news.example/articles/a";
    private const string ItemB = "https://news.example/articles/b";
    private const string ItemC = "https://news.example/articles/c";
    private const string Episode1 = "https://podcast.example/episodes/1";
    private const string Episode2 = "https://podcast.example/episodes/2";
    private const string ShowA = "show-a";
    private const string ShowB = "show-b";
    private const string AudioKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string ProgrammeIdField = "programme_id";
    private const string EntryIndexField = "entry_index";
    private const string EventField = "event";
    private const string KindField = "kind";
    private const string RefIdsField = "ref_ids";
    private const string ScheduledAtField = "scheduled_at";
    private const string AtField = "at";
    private const string OutcomeField = "outcome";
    private const string ReasonField = "reason";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-as-run-").FullName;
    private readonly FakeTimeProvider _time = new(s_start.AddSeconds(41));
    private readonly AsRunIndex _reader;
    private readonly AsRunLog _log;

    /// <summary>Initializes a new instance of the <see cref="AsRunLogTests"/> class.</summary>
    public AsRunLogTests()
    {
        StateRootPaths paths = new(this._stateRoot);
        this._reader = new AsRunIndex(paths, this._time, NullLogger<AsRunIndex>.Instance);
        this._log = new AsRunLog(paths, this._reader, TestSettings.CreateNewsroomStatus(this._time), this._time);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._log.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>One entry call writes one <c>ended</c> line with the contract fields; <c>scheduled_at</c> is the programme start and <c>at</c> the write time.</summary>
    [Fact]
    [Skill("record_as_run", typeof(AsRunLog))]
    public async Task RecordEntryAsync_OneCall_WritesOneEndedLineWithContractFieldsAsync()
    {
        // Arrange
        RunningOrder order = Order();

        // Act
        await this._log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        string line = Assert.Single(this.Lines());
        using JsonDocument doc = JsonDocument.Parse(line);
        JsonElement root = doc.RootElement;
        Assert.Equal(
            [ProgrammeIdField, EntryIndexField, EventField, KindField, RefIdsField, ScheduledAtField, AtField, OutcomeField, ReasonField],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(ProgrammeId, root.GetProperty(ProgrammeIdField).GetString());
        Assert.Equal(1, root.GetProperty(EntryIndexField).GetInt32());
        Assert.Equal("ended", root.GetProperty(EventField).GetString());
        Assert.Equal("news_item", root.GetProperty(KindField).GetString());
        Assert.Equal(ItemA, Assert.Single(root.GetProperty(RefIdsField).EnumerateArray()).GetString());
        Assert.Equal("2026-12-15T07:00:00+00:00", root.GetProperty(ScheduledAtField).GetString());
        Assert.Equal("2026-12-15T07:00:41+00:00", root.GetProperty(AtField).GetString());
        Assert.Equal("played", root.GetProperty(OutcomeField).GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty(ReasonField).ValueKind);
    }

    /// <summary>Each entry call writes exactly one line.</summary>
    [Fact]
    public async Task RecordEntryAsync_ThreeCalls_WritesThreeLinesAsync()
    {
        // Arrange
        RunningOrder order = Order();

        // Act
        foreach (RunningOrderEntry entry in order.Entries)
        {
            await this._log.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, AsRunReason.HardOut, TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.Equal(3, this.Lines().Length);
        Assert.Equal(3, this._reader.RecordsOf(ProgrammeId).Count);
    }

    /// <summary>One start call writes one <c>started</c> line with the fields of its entry and the write time, with no outcome and no reason.</summary>
    [Fact]
    public async Task RecordStartedAsync_OneCall_WritesOneStartedLineWithTheEntryFieldsAsync()
    {
        // Arrange
        RunningOrder order = Order();
        const string Expected = """{"programme_id":"2026-12-15","entry_index":1,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/a"],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:41+00:00","outcome":null,"reason":null}""";

        // Act
        await this._log.RecordStartedAsync(order, order.Entries[1], TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Expected, Assert.Single(this.Lines()));
        AsRunEntry record = Assert.Single(this._reader.RecordsOf(ProgrammeId));
        Assert.Equal((1, AsRunEvent.Started, null, null), (record.EntryIndex, record.Event, record.Outcome, record.Reason));
    }

    /// <summary>A programme-level record is refused when the programme has entry records (one or the other).</summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_ProgrammeWithEntryRecords_IsRefusedAsync()
    {
        // Arrange
        RunningOrder order = Order();
        await this._log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(written);
        Assert.Single(this.Lines());
        Assert.DoesNotContain(ProgrammeId, this._reader.TerminalProgrammes().Keys);
    }

    /// <summary>
    /// Records of the fill order alone do not keep a programme-level record away, whether the entry has begun or ended. A second one is refused.
    /// </summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_ProgrammeWithFillRecords_IsWrittenOnceAsync()
    {
        // Arrange
        RunningOrder fill = new(ProgrammeId, s_start, s_start.AddHours(1), [Order().Entries[0] with { Index = 100000, Fill = true }]);
        await this._log.RecordStartedAsync(fill, fill.Entries[0], TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(fill, fill.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.HardOut, TestContext.Current.CancellationToken);
        bool again = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.MissedSlot, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((true, false), (written, again));
        Assert.Equal([(100000, null), (100000, null), (null, AsRunReason.HardOut)], this._reader.RecordsOf(ProgrammeId).Select(r => (r.EntryIndex, r.Reason)));
        Assert.Equal([ProgrammeId], this._reader.TerminalProgrammes().Keys);
    }

    /// <summary>A silence gives one line: its own start, not the time of the write, its length as the last field, and no entry and no outcome.</summary>
    [Fact]
    public async Task RecordSilenceAsync_OneCall_WritesOneSilenceLineAsync()
    {
        // Arrange
        Block block = new(ProgrammeId, new DateOnly(2026, 12, 15), s_start, s_start.AddHours(1), News: true, Pairs: false, Shows: [], Repeats: null, Last: true);
        const string Expected = """{"programme_id":"2026-12-15","entry_index":null,"event":"silence","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:12+00:00","outcome":null,"reason":"sink_unavailable","seconds":28.5}""";

        // Act
        await this._log.RecordSilenceAsync(block, s_start.AddSeconds(12), TimeSpan.FromSeconds(28.5), AsRunReason.SinkUnavailable, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Expected, Assert.Single(this.Lines()));
    }

    /// <summary>A silence of a programme does not keep its programme-level record away.</summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_ProgrammeWithASilence_IsWrittenAsync()
    {
        // Arrange
        await StationRig.RecordsAsync(this._stateRoot, StationRig.Silence(ProgrammeId, s_start));

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(written);
        Assert.Equal(2, this.Lines().Length);
        Assert.Equal([ProgrammeId], this._reader.TerminalProgrammes().Keys);
    }

    /// <summary>The records of an entry of fill carry its mark as their last field.</summary>
    [Fact]
    public async Task RecordEntryAsync_EntryOfFill_WritesTheMarkInBothRecordsAsync()
    {
        // Arrange
        RunningOrder order = Order();
        RunningOrderEntry entry = order.Entries[1] with { Fill = true };

        // Act
        await this._log.RecordStartedAsync(order, entry, TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, this.Lines().Length);
        Assert.All(this.Lines(), line => Assert.EndsWith(""","fill":true}""", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// A programme-level record is refused also when the records of the programme are so old that they are not kept whole any more.
    /// </summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_ProgrammeWithRecordsOfNineDaysAgo_IsRefusedAsync()
    {
        // Arrange
        RunningOrder order = Order();
        await this._log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        this._time.Advance(TimeSpan.FromDays(9));

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(written);
        Assert.Single(this.Lines());
    }

    /// <summary>A second programme-level record is refused.</summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_SecondRecord_IsRefusedAsync()
    {
        // Arrange
        await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.NewsOmitted, TestContext.Current.CancellationToken);

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(written);
        Assert.Equal(AsRunReason.NewsOmitted, Assert.Single(this._reader.RecordsOf(ProgrammeId)).Reason);
    }

    /// <summary>A programme-level record is one <c>skipped</c> line of kind <c>programme</c> with no entry index, and makes its programme terminal.</summary>
    [Fact]
    public async Task RecordProgrammeSkipAsync_FirstRecord_WritesProgrammeLineAndMakesProgrammeTerminalAsync()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-15","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:41+00:00","outcome":"skipped","reason":"missed_slot"}""";

        // Act
        bool written = await this._log.RecordProgrammeSkipAsync(ProgrammeId, s_start, AsRunReason.MissedSlot, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(written);
        Assert.Equal(Expected, Assert.Single(this.Lines()));
        Assert.Equal([ProgrammeId], this._reader.TerminalProgrammes().Keys);
    }

    /// <summary>
    /// A line that parses but is incomplete (no <c>outcome</c>; a null ref id) is skipped like a line that does not parse; the
    /// complete line is read.
    /// </summary>
    [Fact]
    public async Task RecordsOf_IncompleteLines_SkipsThemAsync()
    {
        // Arrange
        string[] lines =
        [
            """{"programme_id":"2026-12-15","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:41+00:00","outcome":"played","reason":null}""",
            """{"programme_id":"2026-12-15","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:52+00:00","reason":null}""",
            """{"programme_id":"2026-12-15","entry_index":5,"event":"ended","kind":"news_item","ref_ids":[null],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:01:03+00:00","outcome":"played","reason":null}""",
        ];
        string path = new StateRootPaths(this._stateRoot).AsRun;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, string.Join('\n', lines) + "\n", TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<AsRunEntry> records = this._reader.RecordsOf(ProgrammeId);

        // Assert
        Assert.Equal([3], records.Select(r => r.EntryIndex ?? -1));
        Assert.Equal(["https://news.example/articles/1"], this._reader.AiredItemIds());
    }

    /// <summary>Entry records alone do not make a programme terminal.</summary>
    [Fact]
    public async Task TerminalProgrammes_EntryRecordsOnly_IsEmptyAsync()
    {
        // Arrange
        RunningOrder order = Order();

        // Act
        await this._log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(this._reader.TerminalProgrammes());
    }

    /// <summary>The aired set holds the ref ids of <c>ended</c> records with outcome <c>played</c> only.</summary>
    [Fact]
    public async Task AiredItemIds_MixedOutcomes_HoldsPlayedRefIdsOnlyAsync()
    {
        // Arrange
        RunningOrder order = Order();

        // Act
        await this._log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(order, order.Entries[2], AsRunOutcome.Skipped, AsRunReason.HardOut, TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(order, order.Entries[2] with { RefIds = [ItemC] }, AsRunOutcome.Failed, AsRunReason.PlayerFailed, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([ItemA], this._reader.AiredItemIds());
    }

    /// <summary>
    /// What a development run played is in the played set but not in the aired set; what a scheduled programme played is in both.
    /// </summary>
    [Fact]
    public async Task AiredItemIds_DevelopmentRunPlayed_IsPlayedButNotAiredAsync()
    {
        // Arrange
        RunningOrder order = Order();
        RunningOrder development = order with { ProgrammeId = "2026-12-15.1" };

        // Act
        await this._log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(development, development.Entries[2], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([ItemA], this._reader.AiredItemIds());
        Assert.Equal([ItemA, ItemB], this._reader.PlayedItemIds().Order(StringComparer.Ordinal));
    }

    /// <summary>Played pair records never enter the played or the aired item ids; played news items still do.</summary>
    [Fact]
    public async Task PlayedItemIds_PlayedPairRecords_HoldsNewsItemsOnlyAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line(ProgrammeId, "pair_japanese", "9000001", "played", null),
            Line(ProgrammeId, "news_item", ItemA, "played", null),
            Line("2026-12-15.1", "news_item", ItemB, "played", null),
            Line("2026-12-15.1", "pair_japanese", "9000002", "played", null));

        // Act
        IReadOnlySet<string> aired = this._reader.AiredItemIds();
        IReadOnlySet<string> played = this._reader.PlayedItemIds();

        // Assert
        Assert.Equal([ItemA], aired);
        Assert.Equal([ItemA, ItemB], played.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The last airing of each episode comes from the <c>ended</c> <c>played</c> <c>episode</c> records under scheduled programmes, with
    /// its feed id and its latest time; a development run's record, a <c>skipped</c> or <c>failed</c> record, a <c>link</c> record and a
    /// <c>news_item</c> record give none.
    /// </summary>
    [Fact]
    public async Task EpisodeAirings_MixedRecords_GivesTheLastScheduledPlayOfEachEpisodeAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "episode", Episode1, "played", null, ShowA, "2026-12-15T07:20:00+00:00"),
            Line("2026-12-16", "episode", Episode2, "played", null, ShowA, "2026-12-16T07:20:00+00:00"),
            Line("2026-12-16.1", "episode", "https://podcast.example/episodes/3", "played", null, ShowA),
            Line("2026-12-16", "episode", "https://podcast.example/episodes/4", "skipped", "hard_out", ShowA),
            Line("2026-12-16", "episode", "https://podcast.example/episodes/5", "failed", "player_failed", ShowA),
            Line("2026-12-16", "link", "https://podcast.example/episodes/6", "played", null),
            Line("2026-12-16", "news_item", "https://podcast.example/episodes/7", "played", null),
            Line("2026-12-17", "episode", Episode1, "played", null, ShowA, "2026-12-17T07:20:00+00:00"));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._reader.EpisodeAirings(ShowB);

        // Assert
        Assert.Equal(
            [
                (ShowA, Episode1, new DateTimeOffset(2026, 12, 17, 7, 20, 0, TimeSpan.Zero)),
                (ShowA, Episode2, new DateTimeOffset(2026, 12, 16, 7, 20, 0, TimeSpan.Zero)),
            ],
            airings.Where(a => a.LastPlayedAt is not null).Select(a => (a.FeedId, a.EpisodeId, a.LastPlayedAt!.Value)).OrderBy(a => a.EpisodeId, StringComparer.Ordinal));
    }

    /// <summary>Two feeds with the same episode id have an airing each, with its own time.</summary>
    [Fact]
    public async Task EpisodeAirings_EqualEpisodeIdsOfTwoFeeds_StayApartAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "episode", Episode1, "played", null, ShowA, "2026-12-15T07:20:00+00:00"),
            Line("2026-12-16", "episode", Episode1, "played", null, ShowB, "2026-12-16T07:20:00+00:00"));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._reader.EpisodeAirings(ShowA);

        // Assert
        Assert.Equal(
            [
                new EpisodeAiring(ShowA, Episode1, new DateTimeOffset(2026, 12, 15, 7, 20, 0, TimeSpan.Zero), 0, null),
                new EpisodeAiring(ShowB, Episode1, new DateTimeOffset(2026, 12, 16, 7, 20, 0, TimeSpan.Zero), 0, null),
            ],
            airings.OrderBy(a => a.FeedId, StringComparer.Ordinal));
    }

    /// <summary>A record with no feed id counts for the feed that the caller names, together with the records that carry that feed id.</summary>
    [Fact]
    public async Task EpisodeAirings_RecordWithoutFeedId_CountsForTheNamedFeedAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "episode", Episode1, "failed", "player_failed", feedId: null, "2026-12-15T07:20:00+00:00"),
            Line("2026-12-16", "episode", Episode1, "played", null, feedId: null, "2026-12-16T07:20:00+00:00"),
            Line("2026-12-17", "episode", Episode1, "failed", "player_failed", ShowB, "2026-12-17T07:20:00+00:00"));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._reader.EpisodeAirings(ShowB);

        // Assert
        Assert.Equal(
            [new EpisodeAiring(ShowB, Episode1, new DateTimeOffset(2026, 12, 16, 7, 20, 0, TimeSpan.Zero), 2, new DateTimeOffset(2026, 12, 17, 7, 20, 0, TimeSpan.Zero))],
            airings);
    }

    /// <summary>With no feed named for them, records with no feed id count for no feed.</summary>
    [Fact]
    public async Task EpisodeAirings_RecordWithoutFeedIdAndNoNamedFeed_CountsForNoFeedAsync()
    {
        // Arrange
        await this.WriteLinesAsync(Line("2026-12-16", "episode", Episode1, "played", null, feedId: null, "2026-12-16T07:20:00+00:00"));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._reader.EpisodeAirings(unnamedFeedId: null);
        IReadOnlySet<string> played = this._reader.PlayedFeedIds(unnamedFeedId: null);

        // Assert
        Assert.Empty(airings);
        Assert.Empty(played);
    }

    /// <summary>
    /// The failed plays of an episode are the scheduled programmes in which it ended <c>failed</c> with <c>player_failed</c>, each counted
    /// once, with the latest time; a development run and another reason do not count.
    /// </summary>
    [Fact]
    public async Task EpisodeAirings_PlayerFailedRecords_CountsTheScheduledProgrammesAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "episode", Episode1, "failed", "player_failed", ShowA, "2026-12-15T07:20:00+00:00"),
            Line("2026-12-15", "episode", Episode1, "failed", "player_failed", ShowA, "2026-12-15T07:30:00+00:00"),
            Line("2026-12-16", "episode", Episode1, "failed", "player_failed", ShowA, "2026-12-16T07:20:00+00:00"),
            Line("2026-12-17.1", "episode", Episode1, "failed", "player_failed", ShowA, "2026-12-17T07:20:00+00:00"),
            Line("2026-12-17", "episode", Episode1, "failed", "sink_unavailable", ShowA, "2026-12-17T08:20:00+00:00"),
            Line("2026-12-17.1", "episode", Episode2, "failed", "player_failed", ShowA, "2026-12-17T07:20:00+00:00"));

        // Act
        IReadOnlyList<EpisodeAiring> airings = this._reader.EpisodeAirings(ShowB);

        // Assert
        Assert.Equal([new EpisodeAiring(ShowA, Episode1, null, 2, new DateTimeOffset(2026, 12, 16, 7, 20, 0, TimeSpan.Zero))], airings);
    }

    /// <summary>
    /// The feeds that have played are those with a <c>played</c> <c>episode</c> record of any run, development runs included; a record with
    /// no feed id counts for the feed that the caller names, and a failed or skipped play for none.
    /// </summary>
    [Fact]
    public async Task PlayedFeedIds_MixedRecords_HoldsTheFeedsWithAPlayOfAnyRunAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "episode", Episode1, "played", null),
            Line("2026-12-16.1", "episode", Episode1, "played", null, ShowA),
            Line("2026-12-16", "episode", Episode1, "failed", "player_failed", "failed-show"),
            Line("2026-12-16", "episode", Episode2, "skipped", "hard_out", "skipped-show"),
            Line("2026-12-16", "news_item", ItemA, "played", null, "news-feed"));

        // Act
        IReadOnlySet<string> played = this._reader.PlayedFeedIds(ShowB);

        // Assert
        Assert.Equal([ShowA, ShowB], played.Order(StringComparer.Ordinal));
    }

    /// <summary>The <c>started</c> and the <c>ended</c> record of an entry with a feed id carry that feed id, as the last field.</summary>
    [Fact]
    public async Task RecordEntryAsync_EntryWithFeedId_WritesTheFeedIdInBothRecordsAsync()
    {
        // Arrange
        RunningOrder order = Order();
        RunningOrderEntry episode = order.Entries[2] with { Kind = EntryKind.Episode, RefIds = [Episode1], FeedId = ShowA };

        // Act
        await this._log.RecordStartedAsync(order, episode, TestContext.Current.CancellationToken);
        await this._log.RecordEntryAsync(order, episode, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, this.Lines().Length);
        Assert.All(this.Lines(), line => Assert.EndsWith(",\"reason\":null,\"feed_id\":\"show-a\"}", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// Pair airings count the <c>ended</c> <c>played</c> <c>pair_japanese</c> records per pair id: under scheduled programmes only, or
    /// under every run; a <c>pair_english</c> record of the same pair and a <c>skipped</c> or <c>failed</c> record are not counted.
    /// </summary>
    /// <param name="scheduledOnly">Whether only scheduled programmes count.</param>
    /// <param name="expected">The expected counts, <c>id=count</c> pairs separated by <c>;</c>, in ordinal id order.</param>
    [Theory]
    [InlineData(true, "9000001=2;9000002=1")]
    [InlineData(false, "9000001=2;9000002=2;9000005=1")]
    public async Task PairAirings_MixedRecords_CountsPlayedJapaneseEntriesAsync(bool scheduledOnly, string expected)
    {
        // Arrange
        await this.WriteLinesAsync(
            Line("2026-12-15", "pair_japanese", "9000001", "played", null),
            Line("2026-12-15", "pair_english", "9000001", "played", null),
            Line("2026-12-16", "pair_japanese", "9000001", "played", null),
            Line("2026-12-16", "pair_japanese", "9000002", "played", null),
            Line("2026-12-16", "pair_japanese", "9000003", "skipped", "hard_out"),
            Line("2026-12-16", "pair_japanese", "9000004", "failed", "player_failed"),
            Line("2026-12-16.1", "pair_japanese", "9000002", "played", null),
            Line("2026-12-16.1", "pair_japanese", "9000005", "played", null),
            Line("2026-12-16.1", "news_item", ItemA, "played", null));

        // Act
        IReadOnlyDictionary<string, int> airings = this._reader.PairAirings(scheduledOnly);

        // Assert
        Assert.Equal(expected, string.Join(';', airings.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + "=" + a.Value)));
    }

    /// <summary>A torn last line is closed with <c>\n</c> before the next record, and the reader skips it.</summary>
    [Fact]
    public async Task RecordEntryAsync_TornLastLine_ClosesItBeforeNextRecordAsync()
    {
        // Arrange
        RunningOrder order = Order();
        string path = Path.Combine(this._stateRoot, AsRunFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string Torn = """{"programme_id":"2026-12-15","entry_in""";
        await File.WriteAllTextAsync(path, Torn, TestContext.Current.CancellationToken);

        // Act
        await this._log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Assert
        string[] lines = this.Lines();
        Assert.Equal(2, lines.Length);
        Assert.Equal(Torn, lines[0]);
        Assert.Equal(0, Assert.Single(this._reader.RecordsOf(ProgrammeId)).EntryIndex);
    }

    /// <summary>A start call also closes a torn last line with <c>\n</c> before its own record.</summary>
    [Fact]
    public async Task RecordStartedAsync_TornLastLine_ClosesItBeforeItsRecordAsync()
    {
        // Arrange
        RunningOrder order = Order();
        string path = Path.Combine(this._stateRoot, AsRunFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string Torn = """{"programme_id":"2026-12-15","entry_in""";
        await File.WriteAllTextAsync(path, Torn, TestContext.Current.CancellationToken);

        // Act
        await this._log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);

        // Assert
        string[] lines = this.Lines();
        Assert.Equal(2, lines.Length);
        Assert.Equal(Torn, lines[0]);
        AsRunEntry record = Assert.Single(this._reader.RecordsOf(ProgrammeId));
        Assert.Equal((0, AsRunEvent.Started), (record.EntryIndex, record.Event));
    }

    /// <summary>
    /// A read of the whole file gives all records in file order across programmes and skips an unparsable line; the records of one
    /// programme equal <see cref="AsRunIndex.RecordsOf"/>.
    /// </summary>
    [Fact]
    public async Task Records_TwoProgrammesAndABadLine_ReturnsEveryRecordInFileOrderAsync()
    {
        // Arrange
        await this.WriteLinesAsync(
            Line(ProgrammeId, "news_item", ItemA, "played", null),
            "{not json",
            Line("2026-12-16", "news_item", ItemB, "played", null),
            Line(ProgrammeId, "news_item", ItemC, "skipped", "hard_out"));

        // Act
        IReadOnlyList<AsRunEntry> records = JsonLines.Read<AsRunEntry>(new StateRootPaths(this._stateRoot).AsRun, NullLogger.Instance);

        // Assert
        Assert.Equal([ItemA, ItemB, ItemC], records.Select(r => r.RefIds.Single()));
        Assert.Equal(
            this._reader.RecordsOf(ProgrammeId).Select(r => (r.RefIds.Single(), r.Outcome)),
            records.Where(r => r.ProgrammeId == ProgrammeId).Select(r => (r.RefIds.Single(), r.Outcome)));
    }

    private static RunningOrder Order() => new(
        ProgrammeId,
        s_start,
        s_start.AddHours(15),
        [
            new RunningOrderEntry(0, 0, EntryKind.Ident, AudioKey, 4, 0.5, 0, "An invented ident.", null, []),
            new RunningOrderEntry(1, 1, EntryKind.NewsItem, AudioKey, 3.5, 0.5, 0, "An invented brief.", "The Mainichi", [ItemA]),
            new RunningOrderEntry(2, 2, EntryKind.NewsItem, AudioKey, 3.5, 0, 0, "Another invented brief.", "The Mainichi", [ItemB]),
        ]);

    private static string Line(string programmeId, string kind, string refId, string outcome, string? reason, string? feedId = null, string at = "2026-12-15T07:00:52+00:00") =>
        "{\"programme_id\":\"" + programmeId + "\",\"entry_index\":4,\"event\":\"ended\",\"kind\":\"" + kind + "\",\"ref_ids\":[\"" + refId
        + "\"],\"scheduled_at\":\"2026-12-15T07:00:00+00:00\",\"at\":\"" + at + "\",\"outcome\":\"" + outcome + "\",\"reason\":"
        + (reason is null ? "null" : "\"" + reason + "\"") + (feedId is null ? string.Empty : ",\"feed_id\":\"" + feedId + "\"") + "}";

    private async Task WriteLinesAsync(params string[] lines)
    {
        string path = Path.Combine(this._stateRoot, AsRunFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, string.Join('\n', lines) + "\n", TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private string[] Lines()
    {
        string text = File.ReadAllText(Path.Combine(this._stateRoot, AsRunFile));
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        return text[..^1].Split('\n');
    }
}
