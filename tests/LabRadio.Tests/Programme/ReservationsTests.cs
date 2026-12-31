// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for what a block holds from its preparation to its end: no other block gets it, also after a restart. The day has three blocks,
/// at 06:00, 09:00 and 14:00; the last one repeats the first. A choice of these tests takes the first item, the first pair and the first
/// episode that no other block holds.
/// </summary>
public sealed class ReservationsTests : IDisposable
{
    private const string ProgrammeId = "2026-12-15";
    private const string DevelopmentId = "2026-12-15.1";
    private const string FirstId = "2026-12-15T0600";
    private const string SecondId = "2026-12-15T0900";
    private const string RepeatId = "2026-12-15T1400";
    private const string ShowA = "show-a";
    private static readonly string[] s_items = ["item-1", "item-2", "item-3"];
    private static readonly string[] s_pairs = ["9000001", "9000002", "9000003"];
    private static readonly ChosenEpisode[] s_episodes = [new(ShowA, "episode-1"), new(ShowA, "episode-2"), new(ShowA, "episode-3")];
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 5, 45, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = new(2026, 12, 15, 14, 0, 0, TimeSpan.Zero);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-reservations-").FullName;
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly ListLoggerProvider _logs = new(LogLevel.Warning);
    private readonly LoggerFactory _loggers;
    private readonly StateRootPaths _paths;
    private readonly AsRunLog _log;
    private readonly BroadcastControl _control;
    private readonly List<Reservations> _created = [];
    private readonly Reservations _reservations;

    /// <summary>Initializes a new instance of the <see cref="ReservationsTests"/> class.</summary>
    public ReservationsTests()
    {
        this._loggers = new LoggerFactory([this._logs]);
        this._paths = new StateRootPaths(this._stateRoot);
        this._log = new AsRunLog(this._paths, new AsRunIndex(this._paths, this._time, NullLogger<AsRunIndex>.Instance), TestSettings.CreateNewsroomStatus(this._time), this._time);
        this._control = TestSettings.CreateBroadcastControl(this._stateRoot, this._time, SetBlocks);
        this._reservations = this.Create();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._created.ForEach(r => r.Dispose());
        this._control.Dispose();
        this._log.Dispose();
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>While a block is on air, the next one gets neither its news item nor its pair nor its episode.</summary>
    [Fact]
    public async Task ChooseAsync_AnotherBlockIsOnAir_GetsNothingOfItAsync()
    {
        // Arrange
        await this.PutOnAirAsync(FirstId);

        // Act
        Choices next = await TakeAsync(this._reservations, SecondId);

        // Assert
        Assert.Equal(["item-2"], next.Items);
        Assert.Equal(["9000002"], next.Pairs);
        Assert.Equal([new ChosenEpisode("show-a", "episode-2")], next.Episodes);
    }

    /// <summary>
    /// A story that the running order or the fill order of a block names is held until the end of the block, also after a restart; one that a
    /// step has only chosen is held as well, and it is not in the choice file, because a step that runs again chooses its fill anew.
    /// </summary>
    /// <param name="namedBy">What names the story.</param>
    /// <param name="restart">Whether the host starts again before the question.</param>
    /// <param name="isHeld">Whether the story is held.</param>
    [Theory]
    [InlineData("choice", false, true)]
    [InlineData("choice", true, false)]
    [InlineData("running order", false, true)]
    [InlineData("running order", true, true)]
    [InlineData("fill order", false, true)]
    [InlineData("fill order", true, true)]
    public async Task ChooseAsync_StoryOfAnotherBlock_IsHeldAsync(string namedBy, bool restart, bool isHeld)
    {
        // Arrange
        RunningOrderEntry story = PlayoutRig.Entry(1, 1, EntryKind.Story, 60, 0) with { RefIds = ["story-1"], Fill = true };
        await ChangeAsync(this._reservations, FirstId, own => own with { Stories = namedBy == "choice" ? ["story-1"] : [] });
        if (namedBy == "running order")
        {
            RunningOrder order = new(FirstId, s_now, s_end, [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0), story]);
            await this.WriteOrderAsync(order);
            await this._reservations.OrderWrittenAsync(order);
        }
        else if (namedBy == "fill order")
        {
            await this._reservations.AddFillAsync(
                BlockOf(FirstId),
                async _ => await new RunningOrderStore(this._paths).AddFillAsync(BlockOf(FirstId), [[story]], TestContext.Current.CancellationToken).ConfigureAwait(false),
                TestContext.Current.CancellationToken);
        }

        // Act
        HeldChoices held = await HeldForAsync(restart ? this.Create() : this._reservations, SecondId);

        // Assert
        Assert.Equal(isHeld ? ["story-1"] : [], held.Stories);
        Assert.Empty(held.Episodes);
    }

    /// <summary>
    /// The next block sees the episode that a block on air has still to play, with its show, so that the turn of the shows can count it.
    /// The block on air is not repeated, so the episode has that one start to come and no second one.
    /// </summary>
    [Fact]
    public async Task ChooseAsync_EpisodeOfAnotherBlockIsStillToPlay_IsHeldWithItsShowAsync()
    {
        // Arrange
        await this.PutOnAirAsync(SecondId);

        // Act
        HeldChoices held = await HeldForAsync(this._reservations, RepeatId);

        // Assert
        Assert.Equal([new HeldEpisode("2026-12-15T0900", new ChosenEpisode("show-a", "episode-1"))], held.Episodes);
        Assert.Equal((0, 1), StartsOfEpisode(1, held));
    }

    /// <summary>
    /// A reader that is no block gets what every block holds and the blocks of the day that it names, and changes nothing: it leaves no
    /// choice file, and the next choice finds the same.
    /// </summary>
    [Fact]
    public async Task ReadAsync_TwoBlocksHoldEpisodes_GivesAllOfThemAndTheDayAsync()
    {
        // Arrange
        await TakeAsync(this._reservations, SecondId);
        await TakeAsync(this._reservations, DevelopmentId);
        string checkpoints = Path.Combine(this._stateRoot, "checkpoints");
        string[] before = Directory.GetFiles(checkpoints, "*", SearchOption.AllDirectories);

        // Act
        HeldChoices held = await this._reservations.ReadAsync(new DateOnly(2026, 12, 15), Task.FromResult, TestContext.Current.CancellationToken);
        HeldChoices nextDay = await this._reservations.ReadAsync(new DateOnly(2026, 12, 16), Task.FromResult, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new HeldEpisode("2026-12-15.1", new ChosenEpisode("show-a", "episode-2")),
                new HeldEpisode("2026-12-15T0900", new ChosenEpisode("show-a", "episode-1")),
            ],
            held.Episodes);
        Assert.Equal(["2026-12-15T0600", "2026-12-15T0900", "2026-12-15T1400"], held.Day.Select(b => b.Block.Id));
        Assert.Equal([new ChosenEpisode("show-a", "episode-1")], held.Day[1].Planned);
        Assert.Equal(["2026-12-16T0600", "2026-12-16T0900", "2026-12-16T1400"], nextDay.Day.Select(b => b.Block.Id));
        Assert.Equal(before, Directory.GetFiles(checkpoints, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// The end of a block and the write of a running order before the first choice after a start change nothing: that choice finds both in
    /// the state root.
    /// </summary>
    [Fact]
    public async Task ReleaseAsync_BeforeTheFirstChoice_LeavesItToTheStateRootAsync()
    {
        // Arrange
        RunningOrder order = Order(SecondId, 1);
        await this.WriteOrderAsync(order);

        // Act
        await this._reservations.ReleaseAsync(FirstId);
        await this._reservations.OrderWrittenAsync(order);

        // Assert
        Assert.Equal(["item-1"], (await HeldForAsync(this._reservations, RepeatId)).Items);
    }

    /// <summary>What a block did not air is free after its end: its item, its pair and its episode.</summary>
    [Fact]
    public async Task ReleaseAsync_BlockIsNotRepeated_FreesEverythingAsync()
    {
        // Arrange
        await this.PutOnAirAsync(SecondId);

        // Act
        await this._reservations.ReleaseAsync(SecondId);

        // Assert
        HeldChoices held = await HeldForAsync(this._reservations, RepeatId);
        Assert.Empty(held.Items);
        Assert.Empty(held.Pairs);
        Assert.Empty(held.Episodes);
        Assert.Equal((0, 0), StartsOfEpisode(1, held));
    }

    /// <summary>
    /// After the end of a block whose repeat is still to come its item and its pair are free. Its episode has one start to come, that of
    /// the repeat: too many for a block with shows of its own, which needs none, and not too many for a fill, which may have one. This
    /// holds also after a restart, and it ends when the repeat has begun.
    /// </summary>
    /// <param name="restart">Whether the host starts again after the end of the block.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReleaseAsync_RepeatIsToCome_LeavesOneStartOfTheEpisodeAsync(bool restart)
    {
        // Arrange
        RunningOrder order = await this.PutOnAirAsync(FirstId);
        await this.RecordEndAsync(order);

        // Act
        await this._reservations.ReleaseAsync(FirstId);

        // Assert
        Reservations reservations = restart ? this.Create() : this._reservations;
        HeldChoices held = await HeldForAsync(reservations, SecondId);
        Assert.Empty(held.Items);
        Assert.Empty(held.Pairs);
        Assert.Empty(held.Episodes);
        Assert.Equal((0, 1), StartsOfEpisode(1, held));
        await this._log.RecordProgrammeSkipAsync(RepeatId, s_now, AsRunReason.MissedSlot, TestContext.Current.CancellationToken);
        Assert.Equal((0, 0), StartsOfEpisode(1, await HeldForAsync(reservations, SecondId)));
    }

    /// <summary>
    /// An episode of a block that is repeated later has a second start to come from the choice on, before and after the running order is
    /// written; an episode that is only a fill has none. When the repeat holds the episode itself, that start is not counted twice.
    /// </summary>
    [Fact]
    public async Task ChooseAsync_RepeatIsToCome_GivesTheEpisodeASecondStartAsync()
    {
        // Arrange
        await TakeAsync(this._reservations, FirstId);
        HeldChoices chosen = await HeldForAsync(this._reservations, SecondId);
        RunningOrder order = Order(FirstId, 1);
        order = order with { Entries = [.. order.Entries, EpisodeEntry(5, 2) with { Fill = true }] };
        await this.WriteOrderAsync(order);
        await this._reservations.OrderWrittenAsync(order);
        HeldChoices written = await HeldForAsync(this._reservations, SecondId);

        // Act
        await ChangeAsync(this._reservations, RepeatId, own => own with { Episodes = [s_episodes[0]] });

        // Assert
        HeldChoices taken = await HeldForAsync(this._reservations, SecondId);
        Assert.Equal((0, 2), StartsOfEpisode(1, chosen));
        Assert.Equal((0, 2), StartsOfEpisode(1, written));
        Assert.Equal((0, 1), StartsOfEpisode(2, written));
        Assert.Equal((0, 2), StartsOfEpisode(1, taken));
        Assert.Equal(
            ["2026-12-15T0600 episode-1", "2026-12-15T0600 episode-2", "2026-12-15T1400 episode-1"],
            taken.Episodes.Select(e => e.BlockId + " " + e.Episode.EpisodeId));
    }

    /// <summary>The running order of the repeated block cannot be read: no episode is known for its repeat, and the choice goes on.</summary>
    [Fact]
    public async Task ChooseAsync_RunningOrderIsDamaged_HoldsNothingOfItAsync()
    {
        // Arrange
        await this.WriteOrderAsync(Order(FirstId, 1));
        await File.WriteAllTextAsync(this._paths.RunningOrder(FirstId), "not json", TestContext.Current.CancellationToken);

        // Act
        Choices next = await TakeAsync(this._reservations, SecondId);

        // Assert
        Assert.Equal("item-1 9000001 episode-1", Text(next));
    }

    /// <summary>What a block of the day holds is held for a development run too; the repeats of the day are not those of the run.</summary>
    [Fact]
    public async Task ChooseAsync_DevelopmentRun_SeesWhatIsHeldAndNoRepeatAsync()
    {
        // Arrange
        await this.PutOnAirAsync(FirstId);
        await PlayoutRig.StartRunAsync(this._control, PlayoutRig.Run(DevelopmentId));

        // Act
        HeldChoices held = await HeldForAsync(this._reservations, DevelopmentId);

        // Assert
        Assert.Equal(["item-1"], held.Items);
        Assert.Equal(["9000001"], held.Pairs);
        Assert.Equal([new HeldEpisode("2026-12-15T0600", new ChosenEpisode("show-a", "episode-1"))], held.Episodes);
        Assert.Equal((0, 0), StartsOfEpisode(1, held));
        Assert.Equal(["2026-12-15.1"], held.Day.Select(b => b.Block.Id));
    }

    /// <summary>
    /// What a preparation chose stays held over a restart, also with no checkpoint beside the choice file: the other blocks do not get it,
    /// and the preparation, which then starts from its beginning, may take it again. A development run holds in the same way.
    /// </summary>
    /// <param name="blockId">The id of the block in preparation.</param>
    [Theory]
    [InlineData("2026-12-15T0600")]
    [InlineData("2026-12-15.1")]
    public async Task ChooseAsync_AfterARestart_KeepsWhatAPreparationChoseAsync(string blockId)
    {
        // Arrange
        await TakeAsync(this._reservations, blockId);
        Reservations restarted = this.Create();

        // Act
        Choices next = await TakeAsync(restarted, SecondId);
        Choices again = await TakeAsync(restarted, blockId);

        // Assert
        Assert.Equal([Path.Combine(this._stateRoot, "checkpoints", blockId, "choices.json")], Directory.EnumerateFiles(Path.Combine(this._stateRoot, "checkpoints", blockId)));
        Assert.Equal("item-2 9000002 episode-2", Text(next));
        Assert.Equal("item-1 9000001 episode-1", Text(again));
    }

    /// <summary>
    /// After a restart the running order of a development run holds what it names while that run is on, because playout goes on with it; that of
    /// a run that is lost holds nothing.
    /// </summary>
    /// <param name="isOn">Whether the run is on.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChooseAsync_AfterARestartWithTheOrderOfARun_HoldsItWhileTheRunIsOnAsync(bool isOn)
    {
        // Arrange
        await this.WriteOrderAsync(Order(DevelopmentId, 1));
        if (isOn)
        {
            await PlayoutRig.StartRunAsync(this._control, PlayoutRig.Run(DevelopmentId));
        }

        // Act
        HeldChoices held = await HeldForAsync(this.Create(), FirstId);

        // Assert
        Assert.Equal(isOn ? ["item-1"] : [], held.Items);
        Assert.Equal(isOn ? ["9000001"] : [], held.Pairs);
        Assert.Equal(isOn ? [new HeldEpisode(DevelopmentId, new ChosenEpisode("show-a", "episode-1"))] : [], held.Episodes);
    }

    /// <summary>
    /// After a restart a block with a running order holds what that names and not what a choice file beside it has. A block that has ended
    /// holds nothing: by the records of its entries, by a record of the whole block, or because the end in its choice file has passed. The
    /// running order of one with a record of the whole block is not read any more.
    /// </summary>
    [Fact]
    public async Task ChooseAsync_AfterARestart_HoldsOnlyForBlocksThatHaveNotEndedAsync()
    {
        // Arrange
        await TakeAsync(this._reservations, SecondId);
        await this.WriteOrderAsync(Order(SecondId, 2));
        RunningOrder ended = Order("2026-12-14T1400", 3);
        await this.WriteOrderAsync(ended);
        await this.RecordEndAsync(ended);
        await ChangeAsync(this._reservations, "2026-12-14T0600", own => own with { Items = ["item-of-a-recorded-block"] });
        await this._log.RecordProgrammeSkipAsync("2026-12-14T0600", s_now, AsRunReason.WorkflowFailed, TestContext.Current.CancellationToken);
        await this.WriteOrderAsync(Order("2026-12-13T0600", 1));
        await File.WriteAllTextAsync(this._paths.RunningOrder("2026-12-13T0600"), "not json", TestContext.Current.CancellationToken);
        await this._log.RecordProgrammeSkipAsync("2026-12-13T0600", s_now, AsRunReason.RunningOrderUnreadable, TestContext.Current.CancellationToken);
        await this._reservations.ChooseAsync(
            BlockOf("2026-12-14T0900") with { End = s_now },
            (_, own) => Task.FromResult((own with { Items = ["item-of-a-past-block"] }, true)),
            TestContext.Current.CancellationToken);

        // Act
        HeldChoices held = await HeldForAsync(this.Create(), FirstId);

        // Assert
        Assert.Equal(["item-2"], held.Items);
        Assert.Equal(["9000002"], held.Pairs);
        Assert.Equal([new HeldEpisode("2026-12-15T0900", new ChosenEpisode("show-a", "episode-2"))], held.Episodes);
        Assert.Empty(this._logs.Messages);
    }

    /// <summary>
    /// Two preparations that choose at the same moment share nothing: the second one reads what is held only after the first one has
    /// claimed its choice.
    /// </summary>
    [Fact]
    public async Task ChooseAsync_TwoAtTheSameMoment_ShareNothingAsync()
    {
        // Arrange
        await HeldForAsync(this._reservations, RepeatId);
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource claim = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Choices> first = this._reservations.ChooseAsync(
            BlockOf(FirstId),
            async (held, own) =>
            {
                Choices taken = FirstFree(held, own);
                reading.SetResult();
                await claim.Task.ConfigureAwait(false);
                return (taken, taken);
            },
            TestContext.Current.CancellationToken);
        await reading.Task.ConfigureAwait(true);

        // Act
        Task<Choices> second = TakeAsync(this._reservations, SecondId);
        bool secondHasEnded = second.IsCompleted;
        claim.SetResult();

        // Assert
        Assert.Equal("item-1 9000001 episode-1", Text(await first.ConfigureAwait(true)));
        Assert.Equal("item-2 9000002 episode-2", Text(await second.ConfigureAwait(true)));
        Assert.False(secondHasEnded);
    }

    /// <summary>A step that runs again takes the place of its own claims, and those of the other steps of the block stay.</summary>
    [Fact]
    public async Task ChooseAsync_StepRunsAgain_TakesThePlaceOfItsOwnClaimsAsync()
    {
        // Arrange
        await TakeAsync(this._reservations, FirstId);

        // Act
        await ChangeAsync(this._reservations, FirstId, own => own with { Pairs = ["9000003"] });

        // Assert
        HeldChoices held = await HeldForAsync(this._reservations, SecondId);
        Assert.Equal(["item-1"], held.Items);
        Assert.Equal(["9000003"], held.Pairs);
        Assert.Equal(["episode-1"], held.Episodes.Select(e => e.Episode.EpisodeId));
    }

    /// <summary>A choice file that is cut or that lacks a member is logged: its block holds nothing and starts its choices again.</summary>
    /// <param name="content">The content of the file.</param>
    [Theory]
    [InlineData("""{"block_id":"2026-12-15T0600","items":["item-1" """)]
    [InlineData("""{"block_id":"2026-12-15T0600","items":["item-1"],"pairs":[],"episodes":[],"downloads":2}""")]
    public async Task ChooseAsync_ChoiceFileIsDamaged_StartsTheChoicesAgainAsync(string content)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(this._stateRoot, "checkpoints", FirstId));
        await File.WriteAllTextAsync(Path.Combine(this._stateRoot, "checkpoints", FirstId, "choices.json"), content, TestContext.Current.CancellationToken);

        // Act
        HeldChoices held = await HeldForAsync(this._reservations, SecondId);
        Choices own = await ChangeAsync(this._reservations, FirstId, own => own);

        // Assert
        Assert.Empty(held.Items);
        Assert.Empty(own.Items);
        Assert.Equal(0, own.Downloads);
        Assert.Equal(["Choices of 2026-12-15T0600 not readable (JsonException); the block starts them again."], this._logs.Messages);
    }

    /// <summary>
    /// The choice file is there when the preparation starts, with the block as the timetable has it, and each choice and each counted
    /// download is in it when the step goes on. Another start keeps the choices and the count and writes the block as it is then.
    /// </summary>
    [Fact]
    public async Task StartAsync_ThenChoices_WritesTheChoiceFileAsync()
    {
        // Arrange
        Block block = BlockOf(SecondId) with { News = false, Shows = ["show-a", "show-b"] };

        // Act
        await this._reservations.StartAsync(block, TestContext.Current.CancellationToken);
        string started = await this.ChoiceTextAsync(SecondId);
        await this._reservations.ChooseAsync(block, (held, own) => Task.FromResult((FirstFree(held, own) with { Downloads = own.Downloads + 1 }, true)), TestContext.Current.CancellationToken);
        string chosen = await this.ChoiceTextAsync(SecondId);
        await this.Create().StartAsync(block with { End = s_end.AddHours(1), News = true, Pairs = false, Shows = [], Repeats = FirstId }, TestContext.Current.CancellationToken);

        // Assert
        const string Taken = "\"items\":[\"item-1\"],\"pairs\":[\"9000001\"],\"episodes\":[{\"feed_id\":\"show-a\",\"episode_id\":\"episode-1\"}],\"downloads\":1}";
        Assert.Equal(
            """{"block_id":"2026-12-15T0900","block":{"end_at":"2026-12-15T14:00:00+00:00","news":false,"pairs":true,"shows":["show-a","show-b"],"repeats":null},"items":[],"pairs":[],"episodes":[],"downloads":0}""",
            started);
        Assert.Equal(
            """{"block_id":"2026-12-15T0900","block":{"end_at":"2026-12-15T14:00:00+00:00","news":false,"pairs":true,"shows":["show-a","show-b"],"repeats":null},""" + Taken,
            chosen);
        Assert.Equal(
            """{"block_id":"2026-12-15T0900","block":{"end_at":"2026-12-15T15:00:00+00:00","news":true,"pairs":false,"shows":[],"repeats":"2026-12-15T0600"},""" + Taken,
            await this.ChoiceTextAsync(SecondId));
    }

    /// <summary>
    /// The choice file cannot be written: the step gets the failure, and its block holds what it held before and not what the step chose.
    /// </summary>
    [Fact]
    public async Task ChooseAsync_FileCannotBeWritten_ThrowsAndHoldsNothingNewAsync()
    {
        // Arrange
        await ChangeAsync(this._reservations, FirstId, own => own with { Items = ["item-3"] });
        string file = Path.Combine(this._stateRoot, "checkpoints", FirstId, "choices.json");
        File.Delete(file);
        Directory.CreateDirectory(file);

        // Act
        Exception? failure = await Record.ExceptionAsync(() => TakeAsync(this._reservations, FirstId));

        // Assert
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        HeldChoices held = await HeldForAsync(this._reservations, SecondId);
        Assert.Equal(["item-3"], held.Items);
        Assert.Empty(held.Pairs);
        Assert.Empty(held.Episodes);
    }

    /// <summary>A choice that throws claims nothing, and the next one gets its turn.</summary>
    [Fact]
    public async Task ChooseAsync_ChoiceThrows_ClaimsNothingAndLetsTheNextOneInAsync()
    {
        // Arrange
        InvalidOperationException fault = new("No choice.");

        // Act
        Exception? failure = await Record.ExceptionAsync(() => ChangeAsync(this._reservations, FirstId, _ => throw fault));

        // Assert
        Assert.Same(fault, failure);
        Assert.False(Directory.Exists(Path.Combine(this._stateRoot, "checkpoints", FirstId)));
        Assert.Equal("item-1 9000001 episode-1", Text(await TakeAsync(this._reservations, SecondId)));
    }

    /// <summary>
    /// When the running order is written, what it names takes the place of the claims: what did not get into it is free. A pair is held once,
    /// also when both of its sentences are in the order.
    /// </summary>
    [Fact]
    public async Task OrderWrittenAsync_ClaimsNotInTheOrder_AreFreeAsync()
    {
        // Arrange
        await ChangeAsync(this._reservations, SecondId, own => own with { Items = s_items, Pairs = s_pairs, Episodes = s_episodes });

        // Act
        await this._reservations.OrderWrittenAsync(Order(SecondId, 2));

        // Assert
        HeldChoices held = await HeldForAsync(this._reservations, RepeatId);
        Assert.Equal(["item-2"], held.Items);
        Assert.Equal(["9000002"], held.Pairs);
        Assert.Equal([new HeldEpisode("2026-12-15T0900", new ChosenEpisode("show-a", "episode-2"))], held.Episodes);
    }

    /// <summary>
    /// A preparation that starts from its beginning deletes the checkpoints of the earlier run and keeps its choices with the count of the
    /// downloads; the block in the file is the present one. When it ends with nothing to air, its choices are free and its folder is gone.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_StartsFromTheBeginning_KeepsTheChoicesUntilItEndsAsync()
    {
        // Arrange
        const string Choices = "\"items\":[],\"pairs\":[],\"episodes\":[{\"feed_id\":\"show-a\",\"episode_id\":\"episode-1\"}],\"downloads\":2}";
        List<string> filesAtTheBuild = [];
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values => DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(ShowA) with { Kind = ShowKind.Lasting, MaxItemAge = null }),
            b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(services => resumed =>
            {
                string folder = services.GetRequiredService<StateRootPaths>().ProgrammeCheckpoints(ProgrammeId);
                filesAtTheBuild.AddRange(Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file) + " " + File.ReadAllText(file)));
                return ProgrammeWorkflow.Build(services, resumed);
            }));
        string checkpoints = Path.Combine(rig.Host.StateRoot, "checkpoints", ProgrammeId);
        Directory.CreateDirectory(checkpoints);
        await File.WriteAllTextAsync(Path.Combine(checkpoints, "000001-left.json"), "{}", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(checkpoints, "choices.json"),
            """{"block_id":"2026-12-15","block":{"end_at":"2026-12-15T21:00:00+00:00","news":true,"pairs":true,"shows":["show-of-before"],"repeats":null},""" + Choices,
            TestContext.Current.CancellationToken);
        await rig.Services.GetRequiredService<PreparationCounter>().WriteAsync(ProgrammeId, 1, TestContext.Current.CancellationToken);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(
            ["""choices.json {"block_id":"2026-12-15","block":{"end_at":"2026-12-15T22:00:00+00:00","news":true,"pairs":true,"shows":["show-a"],"repeats":null},""" + Choices],
            filesAtTheBuild);
        Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId)).Reason);
        Assert.Empty((await HeldForAsync(rig.Services.GetRequiredService<Reservations>(), SecondId)).Episodes);
        Assert.False(Directory.Exists(checkpoints));
    }

    /// <summary>A programme with its running order goes on holding what its preparation chose until it has aired, also when its folder is gone.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_OrderWritten_GoesOnHoldingItsContentAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEverySegmentAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        HeldChoices held = await HeldForAsync(rig.Services.GetRequiredService<Reservations>(), SecondId);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, "checkpoints", ProgrammeId)));
        Assert.Equal(["https://feed.example/a"], held.Items);
        Assert.Equal(["9000001", "9000002", "9000003", "9000004", "9000005"], held.Pairs.Order(StringComparer.Ordinal));
    }

    /// <summary>A preparation that throws frees the choices of its programme.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_Throws_FreesTheChoicesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        await TakeAsync(reservations, ProgrammeId);
        Directory.CreateDirectory(rig.CounterPath);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(AsRunReason.WorkflowFailed, Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(ProgrammeId)).Reason);
        Assert.Empty((await HeldForAsync(reservations, SecondId)).Items);
    }

    /// <summary>A start that finds the running order of its programme prepares nothing, and the programme goes on holding what the order names.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_RunningOrderExists_KeepsWhatItNamesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(Order(rig.Scheduled.Id, 1), TestContext.Current.CancellationToken);
        await HeldForAsync(reservations, SecondId);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(["item-1"], (await HeldForAsync(reservations, SecondId)).Items);
    }

    /// <summary>
    /// A running order whose id no block has holds nothing: no start airs it, so the content that it names would never be free. That of a
    /// block without a record holds what it names.
    /// </summary>
    /// <param name="id">The id of the running order.</param>
    /// <param name="held">The items that it holds.</param>
    [Theory]
    [InlineData("2026-12-15T0600", "item-1")]
    [InlineData("2026-12-15")]
    [InlineData("2026-12-14")]
    [InlineData("2026-12-15.1")]
    public async Task ChooseAsync_RunningOrderOfAnEarlierProcess_HoldsOnlyForABlockAsync(string id, params string[] held)
    {
        // Arrange
        await new RunningOrderStore(this._paths).WriteAsync(Order(id, 1), TestContext.Current.CancellationToken);

        // Act
        HeldChoices choices = await HeldForAsync(this._reservations, SecondId);

        // Assert
        Assert.Equal(held, choices.Items);
    }

    /// <summary>A block of these tests; only its id, its broadcast day, its end and its parts matter here.</summary>
    private static Block BlockOf(string id) =>
        new(id, ProgrammeIds.DateOf(id)!.Value, s_now, s_end, News: true, Pairs: true, [ShowA], Repeats: null, Last: false);

    /// <summary>What the other blocks hold when a block chooses; the block itself chooses nothing.</summary>
    private static Task<HeldChoices> HeldForAsync(Reservations reservations, string blockId) =>
        reservations.ChooseAsync(BlockOf(blockId), (held, own) => Task.FromResult((own, held)), TestContext.Current.CancellationToken);

    /// <summary>Changes the choices of a block, whatever the others hold.</summary>
    private static Task<Choices> ChangeAsync(Reservations reservations, string blockId, Func<Choices, Choices> change) =>
        reservations.ChooseAsync(
            BlockOf(blockId),
            (_, own) =>
            {
                Choices changed = change(own);
                return Task.FromResult((changed, changed));
            },
            TestContext.Current.CancellationToken);

    /// <summary>Lets a block choose the first item, pair and episode that no other block holds.</summary>
    private static Task<Choices> TakeAsync(Reservations reservations, string blockId) =>
        reservations.ChooseAsync(
            BlockOf(blockId),
            (held, own) =>
            {
                Choices taken = FirstFree(held, own);
                return Task.FromResult((taken, taken));
            },
            TestContext.Current.CancellationToken);

    private static Choices FirstFree(HeldChoices held, Choices own) => own with
    {
        Items = [s_items.First(i => !held.Items.Contains(i))],
        Pairs = [s_pairs.First(p => !held.Pairs.Contains(p))],
        Episodes = [s_episodes.First(e => held.Episodes.All(h => h.Episode != e))],
    };

    /// <summary>The starts, made and to come, of the episode of this number, from 1, on the day of the choice.</summary>
    private static (int Started, int ToCome) StartsOfEpisode(int number, HeldChoices held) => EpisodeChoice.StartsOf(s_episodes[number - 1], held.Day);

    private static string Text(Choices choices) => string.Join(' ', [.. choices.Items, .. choices.Pairs, .. choices.Episodes.Select(e => e.EpisodeId)]);

    /// <summary>A running order with an ident and one item, one pair and one episode of this number, from 1.</summary>
    private static RunningOrder Order(string id, int number) =>
        new(
            id,
            s_now,
            s_end,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0) with { RefIds = [s_items[number - 1]] },
                PlayoutRig.Entry(2, 2, EntryKind.PairJapanese, 2, 0) with { RefIds = [s_pairs[number - 1]] },
                PlayoutRig.Entry(3, 2, EntryKind.PairEnglish, 2, 0) with { RefIds = [s_pairs[number - 1]] },
                EpisodeEntry(4, number),
            ]);

    private static RunningOrderEntry EpisodeEntry(int index, int number) =>
        PlayoutRig.Entry(index, index, EntryKind.Episode, 60, 0) with { RefIds = [s_episodes[number - 1].EpisodeId], FeedId = ShowA };

    private static void SetBlocks(Dictionary<string, string?> values)
    {
        values[ProgrammeSettings.OnAirStartKey] = "06:00";
        DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show(ShowA) with { Kind = ShowKind.Lasting, MaxItemAge = null });
        DirectorTestHost.AddRepeatDay(values, new TimeOnly(9, 0), [ShowA], [ShowA]);
    }

    private Reservations Create()
    {
        Reservations reservations = TestSettings.CreateReservations(this._stateRoot, this._time, SetBlocks, this._loggers.CreateLogger<Reservations>(), this._control);
        this._created.Add(reservations);
        return reservations;
    }

    private Task WriteOrderAsync(RunningOrder order) => new RunningOrderStore(this._paths).WriteAsync(order, TestContext.Current.CancellationToken);

    private Task<string> ChoiceTextAsync(string blockId) =>
        File.ReadAllTextAsync(Path.Combine(this._stateRoot, "checkpoints", blockId, "choices.json"), TestContext.Current.CancellationToken);

    /// <summary>Leaves a block on air: it chose the first item, pair and episode, its running order names them, and its ident has started.</summary>
    /// <returns>The running order.</returns>
    private async Task<RunningOrder> PutOnAirAsync(string blockId)
    {
        await TakeAsync(this._reservations, blockId).ConfigureAwait(false);
        RunningOrder order = Order(blockId, 1);
        await this.WriteOrderAsync(order).ConfigureAwait(false);
        await this._reservations.OrderWrittenAsync(order).ConfigureAwait(false);
        await this._log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken).ConfigureAwait(false);
        return order;
    }

    /// <summary>Records the end of each entry of a running order; none of them played.</summary>
    private async Task RecordEndAsync(RunningOrder order)
    {
        foreach (RunningOrderEntry entry in order.Entries)
        {
            await this._log.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, AsRunReason.HardOut, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
