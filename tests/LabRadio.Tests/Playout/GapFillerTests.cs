// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using LabRadio.Contracts;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Tests for the filler of the gaps, alone and in playout: each piece is in the fill order of its block before it can play, what a fill order
/// names is held until the end of the block, also after a restart, and the ident and the sign-off come from the stored phrases. The stored
/// phrases of these tests take 2.5 s, the clip of a pair 1 s; the rig has no speech host, so a call of it would fail the test.
/// </summary>
public sealed class GapFillerTests
{
    private const string FirstId = "2026-12-15T0700";
    private const string SecondId = "2026-12-15T0900";
    private const string Ident = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOff = "This is Lab Radio. That is the end of today's programme.";
    private const string EpisodeLink = "And now, Example Show, from Example Publisher.";
    private const string EarlierId = "2026-12-13T0700";

    /// <summary>The frames of a generated episode of about a minute.</summary>
    private const int EpisodeFrames = 2500;
    private static readonly TimeSpan s_longTime = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);
    private static readonly DateTimeOffset s_second = PlayoutRig.StartAt.AddHours(2);
    private static readonly DateTimeOffset s_end = PlayoutRig.StartAt.AddHours(15);
    private static readonly Uri s_enclosure = new("https://media.example/episode.mp3");

    /// <summary>
    /// A stored episode of a lasting show goes to the fill order with its link, both with the mark of fill, and what the caller gets is what
    /// the file has.
    /// </summary>
    [Fact]
    [Skill("fill_gap", typeof(GapFiller))]
    public async Task FillAsync_StoredEpisode_IsInTheFillOrderWithItsLinkAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        string link = await StateSeed.PhraseAsync(rig.StateRoot, EpisodeLink);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        RunningOrder? read = await new RunningOrderStore(rig.Paths).ReadFillAsync(FirstId, TestContext.Current.CancellationToken);
        Assert.Equivalent(fill, read, strict: true);
        Assert.Equal(
            [(100000, 100000, EntryKind.Link, link, true), (100001, 100000, EntryKind.Episode, fill!.Entries[1].AudioKey, true)],
            fill.Entries.Select(e => (e.Index, e.Unit, e.Kind, e.AudioKey, e.Fill)));
        Assert.Equal([EpisodeStoreSeed.EpisodeId(1)], fill.Entries[1].RefIds);
        Assert.Equal((PlayoutRig.StartAt, PlayoutRig.StartAt.AddHours(2)), (fill.StartAt, fill.HardOutAt));
    }

    /// <summary>In the time of a late block a pair comes before an episode that fits.</summary>
    /// <param name="isLate">Whether the block is late.</param>
    /// <param name="kind">The kind of the piece.</param>
    [Theory]
    [InlineData(true, EntryKind.PairJapanese)]
    [InlineData(false, EntryKind.Episode)]
    public async Task FillAsync_LateBlock_TakesPairsFirstAsync(bool isLate, EntryKind kind)
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);

        // Act
        RunningOrder? fill = await FillAsync(rig, isLate: isLate);

        // Assert
        Assert.Equal([kind], fill!.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// An ident that is given stands in the fill order before the piece, as a unit of its own and without the mark of fill. The time left is
    /// that after the ident; when the clip, 6.5 s, does not fit into it, nothing is written, the ident neither.
    /// </summary>
    /// <param name="milliseconds">The time left.</param>
    /// <param name="expected">The kinds in the fill order.</param>
    [Theory]
    [InlineData(6500, EntryKind.Ident, EntryKind.PairJapanese)]
    [InlineData(6499)]
    public async Task FillAsync_IdentIsGiven_StandsBeforeThePieceAsync(int milliseconds, params EntryKind[] expected)
    {
        // Arrange
        using PlayoutRig rig = Create();
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        RunningOrderEntry? ident = await rig.Filler.FindAsync(EntryKind.Ident, TestContext.Current.CancellationToken);

        // Act
        RunningOrder? fill = await FillAsync(rig, TimeSpan.FromMilliseconds(milliseconds), ident: ident);

        // Assert
        Assert.Equal(expected, fill?.Entries.Select(e => e.Kind) ?? []);
        Assert.Equal(expected.Length, fill?.Entries.Select(e => e.Unit).Distinct().Count() ?? 0);
        Assert.Equal(expected.Select(kind => kind != EntryKind.Ident), fill?.Entries.Select(e => e.Fill) ?? []);
        Assert.Equal(expected.Length > 0 ? [FirstId] : [], new RunningOrderStore(rig.Paths).FillIds());
    }

    /// <summary>With empty stores there is no piece, and no file is written.</summary>
    [Fact]
    public async Task FillAsync_NothingStored_WritesNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Null(fill);
        Assert.Empty(new RunningOrderStore(rig.Paths).FillIds());
    }

    /// <summary>A piece does not come again in its block, also after a restart: the fill order holds what it names. With one episode and one pair the third piece is none.</summary>
    /// <param name="restart">Whether the host starts again before each piece.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FillAsync_PieceAfterPiece_NoneComesAgainAsync(bool restart)
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);

        // Act
        List<RunningOrder?> orders = [];
        for (int piece = 0; piece < 3; piece++)
        {
            using PlayoutRig? restarted = restart ? rig.Restart(PlayoutRig.StartAt.AddMinutes(piece)) : null;
            orders.Add(await FillAsync(restarted ?? rig));
        }

        // Assert
        Assert.Equal([EntryKind.Episode, EntryKind.PairJapanese], orders[1]!.Entries.Select(e => e.Kind));
        Assert.Null(orders[2]);
    }

    /// <summary>One search reads the phrase index once, however many pairs are free; the index warns at each read, because it cannot be read.</summary>
    [Fact]
    public async Task FillAsync_NoPairFits_ReadsTheIndexOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await PairPoolSeed.WriteAsync(rig.StateRoot, [.. Enumerable.Range(1, 20).Select(n => ((long)9000000 + n, 5))]);
        DamagePhraseIndex(rig);

        // Act
        RunningOrder? fill = await FillAsync(rig, TimeSpan.FromSeconds(1));

        // Assert
        Assert.Null(fill);
        Assert.Equal(1, PhraseIndexReads(rig));
    }

    /// <summary>An episode is chosen again after the check of its file; its link is not looked up a second time.</summary>
    [Fact]
    public async Task FillAsync_EpisodeIsChosenAgain_LooksItsLinkUpOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        DamagePhraseIndex(rig);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Equal([EntryKind.Episode], fill!.Entries.Select(e => e.Kind));
        Assert.Equal(1, PhraseIndexReads(rig));
    }

    /// <summary>
    /// The pair that alone fits is found also behind many others, and airs with its English: the recording of its English sentence takes 2.5 s,
    /// that of each other pair 10 s.
    /// </summary>
    [Fact]
    public async Task FillAsync_OnlyTheLastPairFits_AirsItWithItsEnglishAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(rig.StateRoot, [.. Enumerable.Range(1, 14).Select(n => ((long)9000000 + n, 5))]);
        PairRecord last = PairSelection.Ranked(FirstId, pairs, new Dictionary<string, int>()).Last();
        foreach (PairRecord pair in pairs)
        {
            await EnglishAsync(rig, pair, pair == last ? 2.5 : 10);
        }

        // Act
        RunningOrder? fill = await FillAsync(rig, TimeSpan.FromSeconds(18));

        // Assert
        Assert.Equal([EntryKind.PairJapanese, EntryKind.PairEnglish], fill!.Entries.Select(e => e.Kind));
        Assert.Equal([PairRecord.RefId(last.PairId)], fill.Entries[0].RefIds);
    }

    /// <summary>A pair whose English sentence has no recording airs with its Japanese clip alone; a recording over the segment limit of 60 s is none.</summary>
    /// <param name="seconds">The length of the English recording; 0 for none.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task FillAsync_EnglishHasNoRecording_AirsTheClipAloneAsync(int seconds)
    {
        // Arrange
        using PlayoutRig rig = Create();
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        if (seconds > 0)
        {
            await EnglishAsync(rig, pairs[0], seconds);
        }

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Equal([EntryKind.PairJapanese], fill!.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// A preparation frees an episode file after its check and before the piece is chosen with that check: the episode is passed over. Each
    /// choice reads the running order of the second block, which warns here, so the second warning is at the second choice.
    /// </summary>
    [Fact]
    public async Task FillAsync_FileGoesAfterItsCheck_TakesTheNextAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        EpisodeRecord[] episodes = await SeedEpisodesAsync(rig, 2);
        Directory.CreateDirectory(rig.Paths.RunningOrders);
        await File.WriteAllTextAsync(rig.Paths.RunningOrder(SecondId), "not json", TestContext.Current.CancellationToken);
        await rig.Reservations.ReadAsync(new DateOnly(2026, 12, 15), Task.FromResult, TestContext.Current.CancellationToken);
        int choices = 0;
        rig.Warnings.Logged = message =>
        {
            if (message.StartsWith("Running order of " + SecondId, StringComparison.Ordinal) && ++choices == 2)
            {
                File.Delete(rig.Paths.EpisodeFile(episodes[0].Sha256!));
            }
        };

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2)], fill!.Entries[^1].RefIds);
    }

    /// <summary>A damaged episode file is passed over for the next episode.</summary>
    [Fact]
    public async Task FillAsync_EpisodeFileIsDamaged_TakesTheNextAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        EpisodeRecord[] episodes = await SeedEpisodesAsync(rig, 2);
        await File.WriteAllTextAsync(rig.Paths.EpisodeFile(episodes[0].Sha256!), "damaged", TestContext.Current.CancellationToken);

        // Act
        RunningOrder? fill = await FillAsync(rig);

        // Assert
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2)], fill!.Entries[^1].RefIds);
    }

    /// <summary>
    /// What a fill order names is held against the preparation of its own block and of every other one, also after a restart, and until the
    /// block has ended: the end of the preparation frees nothing of it, with a running order or without.
    /// </summary>
    /// <param name="chooserId">The block whose preparation chooses.</param>
    /// <param name="minutes">The time of the choice, in minutes after the start of the block.</param>
    /// <param name="restart">Whether the host starts again before the choice.</param>
    /// <param name="isHeld">Whether the pair and the episode of the fill order are held.</param>
    [Theory]
    [InlineData(SecondId, 119, false, true)]
    [InlineData(SecondId, 119, true, true)]
    [InlineData(FirstId, 119, false, true)]
    [InlineData(FirstId, 119, true, true)]
    [InlineData(SecondId, 120, false, false)]
    [InlineData(SecondId, 120, true, false)]
    public async Task FillAsync_PreparationChoosesAfterIt_TheFillOrderHoldsAsync(string chooserId, int minutes, bool restart, bool isHeld)
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await FillAsync(rig);
        await FillAsync(rig);
        await rig.Reservations.ReleaseAsync(FirstId);
        await rig.Reservations.OrderWrittenAsync(PlayoutRig.Order(PlayoutRig.StartAt.AddHours(2)));
        rig.Time.Advance(TimeSpan.FromMinutes(minutes));
        using PlayoutRig? restarted = restart ? rig.Restart(PlayoutRig.StartAt.AddMinutes(minutes)) : null;
        PlayoutRig last = restarted ?? rig;

        // Act
        HeldChoices held = await last.Reservations.ChooseAsync(BlockOf(last, chooserId), (held, own) => Task.FromResult((own, held)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(isHeld ? ["9000001"] : [], held.Pairs);
        Assert.Equal(isHeld ? [new HeldEpisode(FirstId, new ChosenEpisode(EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(1)))] : [], held.Episodes);
        Assert.Equal(isHeld ? [new ChosenEpisode(EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(1))] : [], held.Day[0].Held);
        Assert.Empty(held.Day[0].Planned);
    }

    /// <summary>
    /// A piece takes nothing that a preparation has chosen: neither that of another block nor that of the late block itself, which can still
    /// air it as planned.
    /// </summary>
    /// <param name="holderId">The block whose preparation has chosen the pair.</param>
    [Theory]
    [InlineData(FirstId)]
    [InlineData(SecondId)]
    public async Task FillAsync_PreparationHasChosenAPair_TakesAnotherAsync(string holderId)
    {
        // Arrange
        using PlayoutRig rig = Create();
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5), (9000002, 5)]);
        await rig.Reservations.ChooseAsync(BlockOf(rig, holderId), (_, own) => Task.FromResult((own with { Pairs = ["9000001"] }, true)), TestContext.Current.CancellationToken);

        // Act
        RunningOrder? fill = await FillAsync(rig, isLate: true);

        // Assert
        Assert.Equal(["9000002"], fill!.Entries.SelectMany(e => e.RefIds));
        ChoiceFile? file = await AtomicFile.ReadJsonAsync<ChoiceFile>(rig.Paths.Choices(holderId), TestContext.Current.CancellationToken);
        Assert.Equal(["9000001"], file!.Pairs);
    }

    /// <summary>The ident and the sign-off come from the stored phrases, as entries that are no fill; without a recording there is none.</summary>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="text">Its text.</param>
    /// <param name="gapAfter">The gap after it: nothing follows the sign-off.</param>
    [Theory]
    [InlineData(EntryKind.Ident, Ident, 0.5)]
    [InlineData(EntryKind.SignOff, SignOff, 0)]
    public async Task FindAsync_PhraseOfTheStation_GivesAnEntryAsync(EntryKind kind, string text, double gapAfter)
    {
        // Arrange
        using PlayoutRig rig = Create();
        RunningOrderEntry? missing = await rig.Filler.FindAsync(kind, TestContext.Current.CancellationToken);
        string audioKey = await StateSeed.PhraseAsync(rig.StateRoot, text);

        // Act
        RunningOrderEntry? found = await rig.Filler.FindAsync(kind, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(missing);
        Assert.Equivalent(new RunningOrderEntry(0, 0, kind, audioKey, 2.5, gapAfter, 0, text, null, []), found, strict: true);
    }

    /// <summary>
    /// While a block is in preparation its ident airs, then a short piece, although an episode fits too. The running order comes in that
    /// piece: the block starts when it has ended, with its own ident, and the episode comes after its units.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_LateBlock_StartsAfterOnePieceAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        rig.IsPreparing = id => id == FirstId;
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_gap);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.WriteAsync(OneItem());
        rig.IsPreparing = _ => false;
        rig.Control.Signal();
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_second);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                (100000, EntryKind.Ident, false),
                (100001, EntryKind.PairJapanese, true),
                (0, EntryKind.Ident, false),
                (1, EntryKind.NewsItem, false),
                (100002, EntryKind.Episode, true),
            ],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Kind, r.Fill)));
        Assert.All(rig.Records(), r => Assert.Equal((AsRunOutcome.Played, PlayoutRig.StartAt), (r.Outcome, r.ScheduledAt)));
        Assert.Equal(rig.Scripted.Plays[2].EndedAt + s_gap, rig.Scripted.Plays[3].StartedAt);
        Assert.Equal(["9000001"], rig.Index.PairAirings(scheduledOnly: true).Keys);
        Assert.True(rig.Index.EpisodeAirings(unnamedFeedId: null).Single().LastPlayedAt > PlayoutRig.StartAt);
    }

    /// <summary>
    /// A block that its preparation has given up is filled: its ident, then the pieces that fit. Its one record as a block stands beside
    /// those of the fill, and the next block starts 60 s early, because nothing is left to play.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockHasFailed_IsFilledToItsEndAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5), (9000002, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        await rig.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        await rig.WriteAsync(OneItem(SecondId, s_second, s_end));

        // Act
        await rig.RunUntilIdleAsync(s_end);

        // Assert
        Assert.Equal(
            [
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout),
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (100001, EntryKind.PairJapanese, AsRunOutcome.Played, null),
                (100002, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(rig));
        Assert.InRange(rig.AllRecords(SecondId)[0].At, s_second.AddSeconds(-60), s_second.AddSeconds(-60).AddMilliseconds(1));
    }

    /// <summary>
    /// A story in the time of a block that failed: its announcement airs, then its recording from the folder of the stories, and the log has
    /// its start. The address of its source leads to a listener of the test, which gets no connection.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_StoryInTheFill_AirsWithItsAnnouncementAndSendsNothingAsync()
    {
        // Arrange
        using TcpListener source = new(IPAddress.Loopback, 0);
        source.Start();
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        StoryRecord story = (await StoriesSeed.WriteAsync(rig.StateRoot, 100))[0] with { Source = "http://" + source.LocalEndpoint + "/" };
        await JsonLines.WriteAllAsync(rig.Paths.Stories, [story], TestContext.Current.CancellationToken);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        string link = await StateSeed.PhraseAsync(rig.StateRoot, "And now, Placeholder story 1, a story in Japanese.");
        await rig.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(
            [
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout),
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (100001, EntryKind.Link, AsRunOutcome.Played, null),
                (100002, EntryKind.Story, AsRunOutcome.Played, null),
            ],
            Ended(rig));
        Assert.Equal(
            [(rig.Paths.AudioFile(link), 2.5), (Path.Combine(rig.StateRoot, "stories", "audio", story.AudioKey + ".wav"), 100)],
            rig.Scripted.Plays.TakeLast(2).Select(p => (p.Path, p.Seconds)));
        Assert.Equal((true, "story-1"), (rig.Records()[^1].Fill, rig.Records()[^1].RefIds.Single()));
        Assert.Equal(["story-1"], rig.Index.StoryStarts().Keys);
        Assert.False(source.Pending());
    }

    /// <summary>A story that a crash of the director cut does not play again; the fill goes on with the next piece.</summary>
    [Fact]
    public async Task ExecuteAsync_RestartInAStory_GoesOnWithTheNextPieceAsync()
    {
        // Arrange
        using PlayoutRig first = Create(s_second.AddMinutes(-3));
        await StoriesSeed.WriteAsync(first.StateRoot, 60);
        await PairPoolSeed.WriteAsync(first.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(first.StateRoot, Ident);
        await first.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        first.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await first.Service.StartAsync(TestContext.Current.CancellationToken);
        await first.Time.AdvanceTimerAsync(s_gap);
        await first.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        using PlayoutRig second = first.RestartOnCopy(first.Time.GetUtcNow().AddSeconds(10));

        // Act
        await second.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(
            [
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout),
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (100001, EntryKind.Story, AsRunOutcome.Interrupted, null),
                (100002, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(second));
    }

    /// <summary>
    /// The preparation gives the block up while its fill plays: the record of the block is written beside the fill, and the fill goes on
    /// with no second ident.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlockFailsInItsFill_GoesOnWithTheFillAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await SeedEpisodesAsync(rig, 1);
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_gap);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        bool written = await rig.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.WorkflowFailed, TestContext.Current.CancellationToken);
        rig.Control.Signal();
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_second);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(written);
        Assert.Equal(
            [
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed),
                (100001, EntryKind.PairJapanese, AsRunOutcome.Played, null),
                (100002, EntryKind.Episode, AsRunOutcome.Played, null),
            ],
            Ended(rig));
    }

    /// <summary>The time of an entry that failed, or that no longer fits, is filled; the ident does not come again.</summary>
    /// <param name="fails">Whether the player fails the entry; else it is too long for the time that is left.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_EntryDoesNotPlay_FillFollowsAsync(bool fails)
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            FirstId,
            PlayoutRig.StartAt,
            s_second,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.Episode, fails ? 20 : 1200, 0.5),
            ]));
        if (fails)
        {
            rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);
        }

        // Act
        await rig.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(
            [
                (0, EntryKind.Ident, AsRunOutcome.Played, null),
                (1, EntryKind.NewsItem, AsRunOutcome.Played, null),
                (2, EntryKind.Episode, fails ? AsRunOutcome.Failed : AsRunOutcome.Skipped, fails ? AsRunReason.PlayerFailed : AsRunReason.HardOut),
                (100000, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(rig));
        Assert.Equal(fails ? 2 : 1, rig.Scripted.Plays.Count(p => Path.GetFileName(p.Path).StartsWith("lead-in-", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The director crashes in a piece of fill, or before the piece that is in the fill order has begun: the next start goes on with that
    /// piece. The clip that was cut does not play again, and no piece is chosen twice.
    /// </summary>
    /// <param name="begun">Whether the first of the two clips was on air.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_RestartInTheFill_GoesOnWithItAsync(bool begun)
    {
        // Arrange
        using PlayoutRig first = Create(s_second.AddMinutes(-3));
        await PairPoolSeed.WriteAsync(first.StateRoot, [(9000001, 5), (9000002, 5)]);
        await StateSeed.PhraseAsync(first.StateRoot, Ident);
        await first.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        first.Scripted.Script(begun ? [ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held] : [ScriptedResult.Played, ScriptedResult.Held]);
        await first.Service.StartAsync(TestContext.Current.CancellationToken);
        if (begun)
        {
            await first.Time.AdvanceTimerAsync(s_gap);
        }

        await first.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        string[] chosen = [.. (await new RunningOrderStore(first.Paths).ReadFillAsync(FirstId, TestContext.Current.CancellationToken))!.Entries.SelectMany(e => e.RefIds)];
        using PlayoutRig second = first.RestartOnCopy(first.Time.GetUtcNow().AddSeconds(10));

        // Act
        await second.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(["9000001", "9000002"], chosen.Order());
        Assert.Equal(
            [
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout),
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (100001, EntryKind.PairJapanese, begun ? AsRunOutcome.Interrupted : AsRunOutcome.Played, null),
                (100002, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(second));
        Assert.Equal(chosen, second.Records().SelectMany(r => r.RefIds));
    }

    /// <summary>
    /// After a pause in a block its units that still fit air first, then fill; the unit that no longer fits is left out. The next block starts
    /// 60 s early, as after any other.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ResumeInABlock_GoesOnWithItsUnitsThenFillAsync()
    {
        // Arrange
        using PlayoutRig rig = Create();
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            FirstId,
            PlayoutRig.StartAt,
            s_second,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.Episode, 1200, 0.5),
                PlayoutRig.Entry(3, 3, EntryKind.Episode, 60, 0.5),
            ]));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_gap);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_second);
        int playsInThePause = rig.Scripted.Plays.Count;
        rig.Time.Advance(s_second.AddMinutes(-10) - rig.Time.GetUtcNow());
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_second);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, playsInThePause);
        Assert.Equal(
            [
                (0, EntryKind.Ident, AsRunOutcome.Played, null),
                (1, EntryKind.NewsItem, AsRunOutcome.Played, null),
                (2, EntryKind.Episode, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (3, EntryKind.Episode, AsRunOutcome.Played, null),
                (100000, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(rig));
    }

    /// <summary>
    /// Near the end of a block a piece airs only when all of it ends in time: the probe and the lead-in, 0.7 s each, the ident, 8 s, and the
    /// clip, 6.5 s. The last block of the day keeps 7.5 s for its sign-off, before which the ident airs in any case, so there the 5 s of
    /// margin after the ident are free for the clip.
    /// </summary>
    /// <param name="isLast">Whether the block is the last one of the day.</param>
    /// <param name="secondsLeft">The time from the start of playout to the end of the block.</param>
    /// <param name="expected">The kinds that play.</param>
    [Theory]
    [InlineData(false, 15.9, EntryKind.Ident, EntryKind.PairJapanese)]
    [InlineData(false, 15.8)]
    [InlineData(true, 18.5, EntryKind.Ident, EntryKind.PairJapanese, EntryKind.SignOff)]
    [InlineData(true, 18.3, EntryKind.Ident, EntryKind.SignOff)]
    public async Task ExecuteAsync_LittleTimeForFill_AirsOnlyWhatEndsInTimeAsync(bool isLast, double secondsLeft, params EntryKind[] expected)
    {
        // Arrange
        DateTimeOffset end = isLast ? s_end : s_second;
        string id = isLast ? SecondId : FirstId;
        using PlayoutRig rig = Create(end.AddSeconds(-secondsLeft));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        await StateSeed.PhraseAsync(rig.StateRoot, "This is Lab Radio. That is the end of today's programme.");
        await rig.Log.RecordProgrammeSkipAsync(id, end.AddHours(-1), AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(end);

        // Assert
        Assert.Equal(expected.Select(kind => (kind, AsRunOutcome.Played)), rig.Records(id).Skip(1).Select(r => (r.Kind, r.Outcome!.Value)));
    }

    /// <summary>
    /// A restart in a block whose fill order still has an open piece, when its running order has come: the units of the running order air
    /// first, then the piece.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RunningOrderAndAnOpenPiece_AirsTheRunningOrderFirstAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await AddOpenPieceAsync(rig);
        await rig.WriteAsync(OneItem());

        // Act
        await rig.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(
            [
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (0, EntryKind.Ident, AsRunOutcome.Played, null),
                (1, EntryKind.NewsItem, AsRunOutcome.Played, null),
                (100001, EntryKind.PairJapanese, AsRunOutcome.Played, null),
            ],
            Ended(rig));
    }

    /// <summary>
    /// A piece of fill is still open when playout starts after the end of its block: it gets its record beside the one that the block has,
    /// with a running order or without.
    /// </summary>
    /// <param name="hasOrder">Whether the block has a running order.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_OpenPieceOfAPassedBlock_IsRecordedHardOutAsync(bool hasOrder)
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(1));
        await AddOpenPieceAsync(rig);
        if (hasOrder)
        {
            await rig.WriteAsync(OneItem());
        }

        await rig.Log.RecordProgrammeSkipAsync(FirstId, PlayoutRig.StartAt, AsRunReason.HardOut, TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_end);

        // Assert
        Assert.Equal([(100001, EntryKind.PairJapanese, AsRunOutcome.Skipped, AsRunReason.HardOut)], Ended(rig).Skip(2));
    }

    /// <summary>A fill order that cannot be read costs the block its fill only: the running order airs.</summary>
    [Fact]
    public async Task ExecuteAsync_FillOrderIsUnreadable_AirsTheRunningOrderAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await AddOpenPieceAsync(rig);
        await File.WriteAllTextAsync(rig.Paths.FillOrder(FirstId), "not json", TestContext.Current.CancellationToken);
        await rig.WriteAsync(OneItem());

        // Act
        await rig.RunUntilIdleAsync(s_second);

        // Assert
        Assert.Equal(
            [
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (0, EntryKind.Ident, AsRunOutcome.Played, null),
                (1, EntryKind.NewsItem, AsRunOutcome.Played, null),
            ],
            Ended(rig));
    }

    /// <summary>
    /// A piece cannot be added to the fill order: one error line, and playout goes on. It looks again after the interval of the probe, and
    /// the block still gets its last records.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_FillOrderCannotBeWritten_LooksAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await rig.WriteAsync(new RunningOrder(
            FirstId,
            PlayoutRig.StartAt,
            s_second,
            [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5), PlayoutRig.Entry(2, 2, EntryKind.SignOff, 3, 0)]));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_gap);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        Directory.CreateDirectory(rig.Paths.FillOrder(FirstId));
        rig.Scripted.ReleaseHeld();
        await rig.Time.AdvanceTimerAsync(s_gap);
        TimeSpan wait = await rig.Time.NextTimerAsync(Timeout.InfiniteTimeSpan, rig.Service.ExecuteTask!);
        Directory.Delete(rig.Paths.FillOrder(FirstId));
        rig.Time.Advance(wait);
        await rig.AdvanceUntilIdleAsync(s_second);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(30), wait);
        Assert.Single(rig.PlayoutErrors);
        Assert.Equal(
            [
                (0, EntryKind.Ident, AsRunOutcome.Played, null),
                (1, EntryKind.NewsItem, AsRunOutcome.Played, null),
                (100000, EntryKind.PairJapanese, AsRunOutcome.Played, null),
                (2, EntryKind.SignOff, AsRunOutcome.Skipped, AsRunReason.HardOut),
            ],
            Ended(rig));
    }

    /// <summary>
    /// The running order of a late block comes when the block has passed: the block gets its one record beside those of its fill, and playout
    /// had waited for the end of the block, not looked again and again.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RunningOrderComesAfterTheFill_RecordsTheBlockBesideItAsync()
    {
        // Arrange
        using PlayoutRig rig = Create(s_second.AddMinutes(-3));
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_second);
        rig.Time.Advance(s_second - rig.Time.GetUtcNow());
        await rig.AdvanceUntilIdleAsync(s_end);

        // Act
        await rig.WriteAsync(OneItem());
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                (100000, EntryKind.Ident, AsRunOutcome.Played, null),
                (100001, EntryKind.PairJapanese, AsRunOutcome.Played, null),
                (null, EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut),
            ],
            Ended(rig));
    }

    /// <summary>A rig with two blocks, 07:00 to 09:00 and 09:00 to 22:00, whose show is a lasting one; it starts with the first one when no time is given.</summary>
    private static PlayoutRig Create(DateTimeOffset? now = null) =>
        PlayoutRig.Create(now ?? PlayoutRig.StartAt, values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "09:00"));

    /// <summary>A running order of the ident and one news item, that of the first block when nothing else is given.</summary>
    private static RunningOrder OneItem(string id = FirstId, DateTimeOffset? startAt = null, DateTimeOffset? end = null) =>
        new(id, startAt ?? PlayoutRig.StartAt, end ?? s_second, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5)]);

    private static IEnumerable<(int?, EntryKind, AsRunOutcome, AsRunReason?)> Ended(PlayoutRig rig) =>
        rig.Records().Select(r => (r.EntryIndex, r.Kind, r.Outcome!.Value, r.Reason));

    private static Block BlockOf(PlayoutRig rig, string id) => rig.Timetable.BlocksOf(new DateOnly(2026, 12, 15)).Single(b => b.Id == id);

    /// <summary>One piece for the first block, whose ident has played.</summary>
    private static Task<RunningOrder?> FillAsync(PlayoutRig rig, TimeSpan? timeLeft = null, bool leadInDue = false, bool isLate = false, RunningOrderEntry? ident = null) =>
        rig.Filler.FillAsync(new FillGap(BlockOf(rig, FirstId), timeLeft ?? s_longTime, leadInDue, isLate, HasIdentPlayed: true), ident, TestContext.Current.CancellationToken);

    /// <summary>Gives the first block a fill order of the ident, which has played, and a clip of the pool, which has not.</summary>
    private static async Task AddOpenPieceAsync(PlayoutRig rig)
    {
        await PairPoolSeed.WriteAsync(rig.StateRoot, [(9000001, 5)]).ConfigureAwait(false);
        await StateSeed.PhraseAsync(rig.StateRoot, Ident).ConfigureAwait(false);
        RunningOrderEntry? ident = await rig.Filler.FindAsync(EntryKind.Ident, TestContext.Current.CancellationToken).ConfigureAwait(false);
        RunningOrder? fill = await FillAsync(rig, ident: ident).ConfigureAwait(false);
        await rig.Log.RecordEntryAsync(fill!, fill!.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static async Task EnglishAsync(PlayoutRig rig, PairRecord pair, double seconds)
    {
        string audioKey = await StateSeed.PhraseAsync(rig.StateRoot, pair.En).ConfigureAwait(false);
        using PhraseIndex phrases = new(rig.Paths, TestSettings.CreateSpeechFiles(rig.StateRoot, TimeProvider.System), NullLogger<PhraseIndex>.Instance);
        await phrases.UpdateAsync(pair.En, audioKey, seconds, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static void DamagePhraseIndex(PlayoutRig rig)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.PhraseIndex)!);
        File.WriteAllText(rig.Paths.PhraseIndex, "not json");
    }

    private static int PhraseIndexReads(PlayoutRig rig) => rig.Warnings.Messages.Count(m => m.StartsWith("Phrase index not readable", StringComparison.Ordinal));

    /// <summary>Stores episodes of the lasting show, numbered from 1; each aired on an earlier day, the first one longest ago.</summary>
    private static async Task<EpisodeRecord[]> SeedEpisodesAsync(PlayoutRig rig, int count)
    {
        EpisodeRecord[] episodes = [.. Enumerable.Range(1, count).Select(n => EpisodeStoreSeed.Episode(rig.StateRoot, n, s_enclosure, PlayoutRig.StartAt.AddDays(-5), storedFrames: EpisodeFrames, tag: "episode " + n))];
        await EpisodeStoreSeed.WriteAsync(rig.StateRoot, episodes).ConfigureAwait(false);
        for (int i = 0; i < count; i++)
        {
            await EpisodeStoreSeed.AsRunShowAsync(rig.StateRoot, EarlierId, PlayoutRig.StartAt.AddDays(-2).AddMinutes(i), EpisodeStoreSeed.FeedId, episodes[i].EpisodeId, index: i).ConfigureAwait(false);
        }

        return episodes;
    }
}
