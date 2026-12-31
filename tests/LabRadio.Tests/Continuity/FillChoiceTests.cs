// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Continuity;

/// <summary>
/// Tests for the choice of one piece of fill: an episode aired longest ago first, then sentence pairs; what keeps an episode or a pair out;
/// how much time a piece needs; and what changes while a block is late, before its ident has played and in the last block. In the test
/// configuration an entry needs its seconds and 5 s, then a gap of 0.5 s or, inside a pair, of 3 s, after which a lead-in of 0.7 s is due.
/// </summary>
public sealed class FillChoiceTests : IDisposable
{
    private const string BlockId = "2026-12-15T0900";
    private const string EarlierId = "2026-12-15T0700";
    private const string LaterId = "2026-12-15T1400";
    private const string LinkA = "And now, Title of show-a, from Publisher of show-a.";
    private const string LinkB = "And now, Title of show-b, from Publisher of show-b.";
    private const string OnePair = "Now, one sentence in Japanese.";
    private const string TwoPairs = "Now, two sentences in Japanese.";
    private const string SignOff = "This is Lab Radio. That is the end of today's programme.";
    private const string EpisodeKind = "episode";
    private const string PairKind = "pair";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_longTime = TimeSpan.FromHours(4);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-fill-").FullName;

    /// <summary>The recordings by text: each link of 3 s, the sign-off of 4 s; a pair of these tests adds its English sentence.</summary>
    private readonly Dictionary<string, PhraseEntry> _recordings = new(StringComparer.Ordinal)
    {
        [LinkA] = new("link-a", 3),
        [LinkB] = new("link-b", 3),
        [OnePair] = new("link-1", 3),
        [TwoPairs] = new("link-2", 3),
        ["Now, three sentences in Japanese."] = new("link-3", 3),
        ["Now, four sentences in Japanese."] = new("link-4", 3),
        ["Now, five sentences in Japanese."] = new("link-5", 3),
        [SignOff] = new("sign-off", 4),
    };

    private readonly HashSet<string> _lostFiles = [];
    private readonly List<string> _checkedFiles = [];
    private readonly List<ShowEpisodes> _shows = [];
    private readonly List<EpisodeAiring> _airings = [];
    private readonly HashSet<string> _playedFeedIds = [s_showA.Id, s_showB.Id];
    private readonly List<PairRecord> _pairs = [];
    private readonly Dictionary<string, int> _pairAirings = [];

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// The episode that aired longest ago comes first, also when the block does not name its show and when a newer one has never aired; it
    /// comes with the link, the credit and the gain of its show, as a replay and as fill.
    /// </summary>
    [Fact]
    [Skill("supply_fill", typeof(FillChoice))]
    public async Task ChooseAsync_SeveralEpisodes_TakesTheOneAiredLongestAgoAsync()
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("recent"), Episode("new")]));
        this._shows.Add(new(s_showB with { Gain = -3 }, [Episode("oldest")]));
        this.Aired(s_showA, "recent", daysAgo: 3);
        this.Aired(s_showB, "oldest", daysAgo: 5);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        Assert.Equivalent(
            new RunningOrderEntry[]
            {
                new(0, 0, EntryKind.Link, "link-b", 3, 0.5, 0, LinkB, null, [], Fill: true),
                new(1, 0, EntryKind.Episode, "sha-oldest", 600, 0.5, -12, "Title of show-b: Part oldest", "Credit line of show-b", ["oldest"], "https://publisher.show-b.example/show", "show-b", Replay: true, Fill: true),
            },
            piece,
            strict: true);
    }

    /// <summary>
    /// An episode of 600 s with its link fits when the time left is the sum of both play limits and gaps, 614 s; with less it is passed over
    /// for the next one.
    /// </summary>
    /// <param name="milliseconds">The time left.</param>
    /// <param name="leadInDue">Whether the lead-in of 0.7 s is due before the piece.</param>
    /// <param name="chosen">The episode that is chosen.</param>
    [Theory]
    [InlineData(614000, false, "long")]
    [InlineData(613999, false, "short")]
    [InlineData(614700, true, "long")]
    [InlineData(614699, true, "short")]
    public async Task ChooseAsync_EpisodeDoesNotFit_TakesTheNextAsync(int milliseconds, bool leadInDue, string chosen)
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("short", seconds: 300), Episode("long")]));
        this.Aired(s_showA, "long", daysAgo: 5);
        this.Aired(s_showA, "short", daysAgo: 3);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(milliseconds), leadInDue: leadInDue);

        // Assert
        Assert.Equal(["link:" + LinkA, "episode:" + chosen], Names(piece));
    }

    /// <summary>An episode that has not aired is taken only when no aired one fits; it is no replay.</summary>
    /// <param name="airedSeconds">The seconds of the aired episode; 600 s are left for the episode itself.</param>
    /// <param name="chosen">The episode that is chosen.</param>
    /// <param name="replay">Whether it is a replay.</param>
    [Theory]
    [InlineData(600, "aired", true)]
    [InlineData(601, "new", false)]
    public async Task ChooseAsync_EpisodeThatHasNotAired_IsTakenOnlyWhenNoAiredOneFitsAsync(double airedSeconds, string chosen, bool replay)
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("new", seconds: 300)]));
        this._shows.Add(new(s_showB, [Episode("aired", airedSeconds)]));
        this.Aired(s_showB, "aired", daysAgo: 1);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromSeconds(614));

        // Assert
        Assert.Equal([chosen], piece![^1].RefIds);
        Assert.Equal(replay, piece[^1].Replay);
    }

    /// <summary>Of the episodes that have not aired the newest over all shows comes first, by publication time.</summary>
    [Fact]
    public async Task ChooseAsync_NothingAired_TakesTheNewestAsync()
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("old", daysOld: 9), Episode("middle", daysOld: 4)]));
        this._shows.Add(new(s_showB, [Episode("older", daysOld: 7), Episode("newest", daysOld: 2)]));

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        Assert.Equal(["newest"], piece![^1].RefIds);
    }

    /// <summary>A lasting show of which no run has played an episode gives no piece, although its episode is stored and the newest of all.</summary>
    /// <param name="other">What else there is.</param>
    /// <param name="chosen">The last entry of the piece.</param>
    [Theory]
    [InlineData("aired episode", "episode:other")]
    [InlineData("new episode of a played show", "episode:other")]
    [InlineData("pair", "pair_english:1")]
    [InlineData("nothing", null)]
    public async Task ChooseAsync_ShowThatNoRunHasPlayed_GivesNoPieceAsync(string other, string? chosen)
    {
        // Arrange
        this._playedFeedIds.Remove(s_showA.Id);
        this._shows.Add(new(s_showA, [Episode("first", daysOld: 1)]));
        switch (other)
        {
            case "aired episode":
                this._shows.Add(new(s_showB, [Episode("other")]));
                this.Aired(s_showB, "other", daysAgo: 1);
                break;
            case "new episode of a played show":
                this._shows.Add(new(s_showB, [Episode("other")]));
                break;
            case "pair":
                this.AddPairs(1);
                break;
            default:
                break;
        }

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        Assert.Equal(chosen, Names(piece).LastOrDefault());
    }

    /// <summary>What keeps an episode that aired longest ago out: the next one is taken.</summary>
    /// <param name="reason">What is with the episode.</param>
    [Theory]
    [InlineData("held by another block")]
    [InlineData("held by the block itself")]
    [InlineData("failed in two scheduled runs")]
    [InlineData("started twice on the day")]
    [InlineData("started once and to come in a repeat")]
    [InlineData("file missing or damaged")]
    [InlineData("no file was ever stored")]
    [InlineData("length not known")]
    public async Task ChooseAsync_EpisodeMayNotPlay_TakesTheNextAsync(string reason)
    {
        // Arrange
        EpisodeRecord first = Episode("first");
        ChosenEpisode chosen = new(s_showA.Id, "first");
        List<HeldEpisode> held = [];
        List<ChosenEpisode> own = [];
        List<BlockEpisodes> day = [];
        int failed = 0;
        switch (reason)
        {
            case "held by another block":
                held.Add(new HeldEpisode(EarlierId, chosen));
                break;
            case "held by the block itself":
                own.Add(chosen);
                break;
            case "failed in two scheduled runs":
                failed = 2;
                break;
            case "started twice on the day":
                day.Add(new BlockEpisodes(BlockOf(EarlierId), [Started("first"), Started("first")], [], []));
                break;
            case "started once and to come in a repeat":
                day.Add(new BlockEpisodes(BlockOf(EarlierId), [Started("first")], [], [chosen]));
                day.Add(new BlockEpisodes(BlockOf(LaterId) with { Repeats = EarlierId }, [], [], []));
                break;
            case "file missing or damaged":
                this._lostFiles.Add("sha-first");
                break;
            case "no file was ever stored":
                first = first with { Sha256 = null };
                break;
            default:
                first = first with { Seconds = null };
                break;
        }

        this._shows.Add(new(s_showA, [first, Episode("second")]));
        this._airings.Add(new EpisodeAiring(s_showA.Id, "first", s_now.AddDays(-9), failed, null));
        this.Aired(s_showA, "second", daysAgo: 1);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(held: Held(episodes: held, day: day), own: new Choices([], [], own, 0));

        // Assert
        Assert.Equal(["second"], piece![^1].RefIds);
    }

    /// <summary>An episode that started once on the day, or failed in one scheduled run, may air as fill.</summary>
    /// <param name="started">Whether it started once on the day; else it failed once.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChooseAsync_EpisodeStartedOrFailedOnce_TakesItAsync(bool started)
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("first"), Episode("second")]));
        this._airings.Add(new EpisodeAiring(s_showA.Id, "first", s_now.AddDays(-9), started ? 0 : 1, null));
        this.Aired(s_showA, "second", daysAgo: 1);
        BlockEpisodes earlier = new(BlockOf(EarlierId), started ? [Started("first")] : [], [], []);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(held: Held(day: [earlier]));

        // Assert
        Assert.Equal(["first"], piece![^1].RefIds);
    }

    /// <summary>An episode of a dated show is no fill, and a show whose store cannot be read has none.</summary>
    [Fact]
    public async Task ChooseAsync_DatedShowAndUnreadableStore_GivesNothingAsync()
    {
        // Arrange
        this._shows.Add(new(s_showA with { Kind = ShowKind.Dated }, [Episode("dated")]));
        this._shows.Add(new(s_showB, null));

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        Assert.Null(piece);
    }

    /// <summary>A file is read as a whole for its check, so only one that would be taken is checked.</summary>
    [Fact]
    public async Task ChooseAsync_FileCheck_IsMadeOnlyForAnEpisodeThatWouldBeTakenAsync()
    {
        // Arrange
        this._shows.Add(new(s_showA, [Episode("too long", seconds: 601), Episode("lost"), Episode("taken"), Episode("later")]));
        this.Aired(s_showA, "too long", daysAgo: 9);
        this.Aired(s_showA, "lost", daysAgo: 8);
        this.Aired(s_showA, "taken", daysAgo: 7);
        this.Aired(s_showA, "later", daysAgo: 6);
        this._lostFiles.Add("sha-lost");

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromSeconds(614));

        // Assert
        Assert.Equal(["taken"], piece![^1].RefIds);
        Assert.Equal(["sha-lost", "sha-taken"], this._checkedFiles);
    }

    /// <summary>
    /// With no episode a piece has as many pairs as fit, five at most, down to one: with a link of 3 s, clips of 2 s and English sentences of
    /// 2.5 s it needs 8.5 s and 18.7 s for each pair.
    /// </summary>
    /// <param name="milliseconds">The time left.</param>
    /// <param name="count">The pairs of the piece; 0 for no piece.</param>
    [Theory]
    [InlineData(1000000, 5)]
    [InlineData(102000, 5)]
    [InlineData(101999, 4)]
    [InlineData(83300, 4)]
    [InlineData(83299, 3)]
    [InlineData(64600, 3)]
    [InlineData(64599, 2)]
    [InlineData(45900, 2)]
    [InlineData(45899, 1)]
    [InlineData(27200, 1)]
    [InlineData(27199, 0)]
    public async Task ChooseAsync_NoEpisode_TakesAsManyPairsAsFitAsync(int milliseconds, int count)
    {
        // Arrange
        this.AddPairs(1, 2, 3, 4, 5, 6);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(milliseconds));

        // Assert
        Assert.Equal(count, piece?.Count(e => e.Kind == EntryKind.PairJapanese) ?? 0);
        Assert.Equal(count > 0, piece is not null);
    }

    /// <summary>A piece of pairs has the entries, gaps and gains of a planned one, and says that it is fill.</summary>
    [Fact]
    public async Task ChooseAsync_OnePair_HasItsLinkBothSentencesAndTheirGapsAsync()
    {
        // Arrange
        this.AddPairs(1);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        PairRecord pair = this._pairs[0];
        Assert.Equivalent(
            new RunningOrderEntry[]
            {
                new(0, 0, EntryKind.Link, "link-1", 3, 0.5, 0, OnePair, null, [], Fill: true),
                new(1, 0, EntryKind.PairJapanese, "clip-1", 2, 3, -9, pair.Ja, pair.Credit, ["1"], Fill: true),
                new(2, 0, EntryKind.PairEnglish, "english-1", 2.5, 0.5, 0, "Placeholder sentence 1.", pair.Credit, ["1"], Fill: true),
            },
            piece,
            strict: true);
    }

    /// <summary>The pairs with the fewest airings are taken, and they air from the shortest sentence to the longest.</summary>
    [Fact]
    public async Task ChooseAsync_Pairs_TakesTheFewestAiringsAsync()
    {
        // Arrange
        this.AddPairs(9, 8, 7, 6, 5, 4, 3);
        this._pairAirings.Add("3", 2);
        this._pairAirings.Add("5", 1);
        this._pairAirings.Add("9", 2);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync();

        // Assert
        Assert.Equal(["4", "5", "6", "7", "8"], piece!.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds));
    }

    /// <summary>Among pairs with the same number of airings the id of the block decides, as for its planned pairs, so two blocks take different ones.</summary>
    /// <param name="blockId">The id of the block.</param>
    /// <param name="ids">The pairs of the piece.</param>
    [Theory]
    [InlineData(BlockId, new[] { "1", "2", "5", "7", "8" })]
    [InlineData(LaterId, new[] { "1", "4", "6", "7", "8" })]
    public async Task ChooseAsync_PairsWithEqualAirings_FollowTheBlockIdAsync(string blockId, string[] ids)
    {
        // Arrange
        this.AddPairs(1, 2, 3, 4, 5, 6, 7, 8);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(blockId: blockId);

        // Assert
        Assert.Equal(ids, piece!.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds));
    }

    /// <summary>A single pair that does not fit is passed over for the next one that does.</summary>
    [Fact]
    public async Task ChooseAsync_FirstPairTooLong_TakesTheNextAsync()
    {
        // Arrange
        this.AddPairs(1, 2);
        this._pairs[0] = this._pairs[0] with { Seconds = 2.001 };
        this._pairAirings.Add("2", 7);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(27200));

        // Assert
        Assert.Equal(["2"], piece![1].RefIds);
    }

    /// <summary>A pair that a block holds is not taken.</summary>
    [Fact]
    public async Task ChooseAsync_PairsHeld_TakesTheOthersAsync()
    {
        // Arrange
        this.AddPairs(1, 2, 3);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(held: Held(pairs: ["1"]), own: new Choices([], ["3"], [], 0));

        // Assert
        Assert.Equal(["link:" + OnePair, "pair_japanese:2", "pair_english:2"], Names(piece));
    }

    /// <summary>A link without a recording is left out, and its time with it: the piece airs without it.</summary>
    /// <param name="kind">The piece.</param>
    /// <param name="milliseconds">The time that it needs without the link.</param>
    /// <param name="names">Its entries.</param>
    [Theory]
    [InlineData(EpisodeKind, 605500, new[] { "episode:one" })]
    [InlineData(PairKind, 18700, new[] { "pair_japanese:1", "pair_english:1" })]
    public async Task ChooseAsync_LinkWithoutRecording_LeavesItOutAsync(string kind, int milliseconds, string[] names)
    {
        // Arrange
        this.AddPiece(kind);
        this._recordings.Remove(LinkA);
        this._recordings.Remove(OnePair);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(milliseconds));

        // Assert
        Assert.Equal(names, Names(piece));
    }

    /// <summary>One English sentence without a recording makes the whole piece Japanese only, which needs less time: 23.5 s for two pairs.</summary>
    [Fact]
    public async Task ChooseAsync_EnglishWithoutRecording_IsJapaneseOnlyAsync()
    {
        // Arrange
        this.AddPairs(1, 2);
        this._recordings.Remove("Placeholder sentence 2.");

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(23500));

        // Assert
        Assert.Equal(["link:" + TwoPairs, "pair_japanese:1", "pair_japanese:2"], Names(piece));
        Assert.All(piece!, e => Assert.Equal(0.5, e.GapAfter));
    }

    /// <summary>While the block is late, pairs come first, and an episode, of any length, only when there is no pair; else an episode comes first.</summary>
    /// <param name="late">Whether the block is late.</param>
    /// <param name="pairs">Whether there is a pair.</param>
    /// <param name="first">The kind of the last entry of the piece.</param>
    [Theory]
    [InlineData(false, true, EntryKind.Episode)]
    [InlineData(true, true, EntryKind.PairEnglish)]
    [InlineData(true, false, EntryKind.Episode)]
    public async Task ChooseAsync_LateBlock_TakesPairsFirstAsync(bool late, bool pairs, EntryKind first)
    {
        // Arrange
        this.AddPiece(EpisodeKind);
        if (pairs)
        {
            this.AddPiece(PairKind);
        }

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(late: late);

        // Assert
        Assert.Equal(first, piece![^1].Kind);
    }

    /// <summary>
    /// Before the ident of the block has played no synthetic voice airs, although every recording is there: an episode has no link, and of
    /// the pairs one Japanese clip is a piece.
    /// </summary>
    /// <param name="late">Whether the block is late, so that the clip comes first.</param>
    /// <param name="milliseconds">The time left; a clip of 2 s needs 7.5 s, the episode 605.5 s.</param>
    /// <param name="names">The entries of the piece.</param>
    [Theory]
    [InlineData(false, 605500, new[] { "episode:one" })]
    [InlineData(false, 605499, new[] { "pair_japanese:2" })]
    [InlineData(true, 605500, new[] { "pair_japanese:2" })]
    [InlineData(false, 7500, new[] { "pair_japanese:2" })]
    [InlineData(false, 7499, new string[0])]
    public async Task ChooseAsync_IdentNotPlayed_HasNoSyntheticVoiceAsync(bool late, int milliseconds, string[] names)
    {
        // Arrange
        this.AddPiece(EpisodeKind);
        this.AddPairs(1, 2);

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(milliseconds), late: late, identPlayed: false);

        // Assert
        Assert.Equal(names, Names(piece));
    }

    /// <summary>
    /// In the last block the play limit of the sign-off, 9 s for its 4 s, stays free after the piece, which itself needs 614 s; in another
    /// block, or when the sign-off has no recording and does not air, it does not.
    /// </summary>
    /// <param name="last">Whether the block is the last one of the day.</param>
    /// <param name="signOff">Whether the sign-off has a recording.</param>
    /// <param name="milliseconds">The time left.</param>
    /// <param name="fits">Whether the piece fits.</param>
    [Theory]
    [InlineData(true, true, 623000, true)]
    [InlineData(true, true, 622999, false)]
    [InlineData(true, false, 614000, true)]
    [InlineData(false, true, 614000, true)]
    public async Task ChooseAsync_LastBlock_KeepsTheTimeOfTheSignOffFreeAsync(bool last, bool signOff, int milliseconds, bool fits)
    {
        // Arrange
        this.AddPiece(EpisodeKind);
        if (!signOff)
        {
            this._recordings.Remove(SignOff);
        }

        // Act
        IReadOnlyList<RunningOrderEntry>? piece = await this.ChooseAsync(TimeSpan.FromMilliseconds(milliseconds), last: last);

        // Assert
        Assert.Equal(fits ? ["link:" + LinkA, "episode:one"] : [], Names(piece));
    }

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>A stored episode.</summary>
    private static EpisodeRecord Episode(string id, double seconds = 600, int daysOld = 20) =>
        new(id, "Example Show", "Part " + id, "https://podcast.example/" + id + ".mp3", 60, s_now.AddDays(-daysOld), s_now, "Example credit line", "https://other.example/show", new DateOnly(2000, 1, 1), s_now, "sha-" + id, seconds);

    private static Block BlockOf(string id) => new(id, new DateOnly(2026, 12, 15), s_now, s_now.AddHours(4), News: false, Pairs: false, Shows: ["show-c"], Repeats: null, Last: false);

    private static AsRunEntry Started(string episodeId) =>
        new(EarlierId, 3, AsRunEvent.Started, EntryKind.Episode, [episodeId], s_now, s_now, null, null, s_showA.Id);

    private static HeldChoices Held(IReadOnlyList<HeldEpisode>? episodes = null, string[]? pairs = null, IReadOnlyList<BlockEpisodes>? day = null) =>
        new(new HashSet<string>(), new HashSet<string>(pairs ?? []), episodes ?? [], day ?? []);

    /// <summary>The entries of a piece as kind and id, a link with its text; empty for no piece.</summary>
    private static IEnumerable<string> Names(IReadOnlyList<RunningOrderEntry>? piece) =>
        (piece ?? []).Select(e => RecordJson.NameOf(e.Kind) + ":" + (e.RefIds.Count > 0 ? e.RefIds[0] : e.DisplayText));

    private void Aired(FeedDefinition show, string episodeId, int daysAgo) => this._airings.Add(new EpisodeAiring(show.Id, episodeId, s_now.AddDays(-daysAgo), 0, null));

    /// <summary>Adds pairs whose Japanese sentence has as many characters as the id, with a clip of 2 s and an English sentence of 2.5 s.</summary>
    private void AddPairs(params int[] ids)
    {
        foreach (int id in ids)
        {
            PairRecord pair = PairPoolSeed.Record(id, id, "clip-" + id, 2);
            this._pairs.Add(pair);
            this._recordings.Add(pair.En, new PhraseEntry("english-" + id, 2.5));
        }
    }

    /// <summary>Adds an episode of 600 s that has aired, or one pair.</summary>
    private void AddPiece(string kind)
    {
        if (kind == PairKind)
        {
            this.AddPairs(1);
        }
        else
        {
            this._shows.Add(new(s_showA, [Episode("one")]));
            this.Aired(s_showA, "one", daysAgo: 1);
        }
    }

    private Task<IReadOnlyList<RunningOrderEntry>?> ChooseAsync(
        TimeSpan? timeLeft = null,
        bool leadInDue = false,
        bool late = false,
        bool identPlayed = true,
        bool last = false,
        string blockId = BlockId,
        HeldChoices? held = null,
        Choices? own = null)
    {
        IConfiguration configuration = TestSettings.Configuration(this._stateRoot);
        FillChoice choice = new(
            TestSettings.Director(configuration),
            TestSettings.Programme(configuration),
            TestSettings.Playout(configuration),
            (sha256, _) =>
            {
                this._checkedFiles.Add(sha256);
                return Task.FromResult(!this._lostFiles.Contains(sha256));
            },
            (text, _) => Task.FromResult(this._recordings.GetValueOrDefault(text)));
        return choice.ChooseAsync(
            new FillGap(BlockOf(blockId) with { Last = last }, timeLeft ?? s_longTime, leadInDue, late, identPlayed),
            new FillMaterial(this._shows, this._airings, this._playedFeedIds, this._pairs, this._pairAirings),
            held ?? Held(),
            own ?? new Choices([], [], [], 0),
            TestContext.Current.CancellationToken);
    }
}
