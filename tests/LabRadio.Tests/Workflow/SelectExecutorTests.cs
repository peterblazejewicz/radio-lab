// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for <c>Select</c>: order, the 8-item cap, the empty list, the items of earlier runs and the catch-all.</summary>
public sealed class SelectExecutorTests : IDisposable
{
    private const string FeedId = "mainichi-en";
    private const string SecondFeedId = "nippon-en";
    private const string JapaneseFeedId = "mainichi-ja";
    private const string Headline = "図書館が再開";
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);
    private static readonly PrepareProgramme s_start = ProgrammeRig.Window();
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-select-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Items are ordered newest first by <c>published_at</c>, else <c>fetched_at</c>, then by feed order.</summary>
    [Fact]
    public async Task HandleAsync_StoredItems_OrdersNewestFirstThenFeedOrderAsync()
    {
        // Arrange
        ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(
            FeedId,
            [
                Item("a", s_fetched.AddHours(-3)),
                Item("b", null),
                Item("c", s_fetched.AddHours(-1)),
                Item("d", s_fetched.AddHours(-3)),
            ],
            TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["b", "c", "a", "d"], selected.Items.Select(i => i.ItemId[^1..]));
    }

    /// <summary>At most 8 items are sent.</summary>
    [Fact]
    public async Task HandleAsync_TwelveItems_SendsEightAsync()
    {
        // Arrange
        ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(FeedId, [.. Enumerable.Range(0, 12).Select(i => Item(i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), s_fetched.AddMinutes(-i)))], TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(8, selected.Items.Count);
    }

    /// <summary>An empty store sends an empty list, and the programme window is written to the shared scope <c>programme</c>.</summary>
    [Fact]
    public async Task HandleAsync_EmptyStore_SendsAnEmptyListAndWritesTheWindowAsync()
    {
        // Arrange
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new();

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
        Assert.Equal(s_start, context.State<PrepareProgramme>("window", "programme"));
    }

    /// <summary>An exception while reading the store sends an empty list.</summary>
    [Fact]
    public async Task HandleAsync_StoreUnreadable_SendsAnEmptyListAsync()
    {
        // Arrange
        string items = Path.Combine(this._stateRoot, "source", FeedId, "items.json");
        Directory.CreateDirectory(Path.GetDirectoryName(items)!);
        await File.WriteAllTextAsync(items, "{ not json", TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
    }

    /// <summary>A failed window write sends an empty list.</summary>
    [Fact]
    public async Task HandleAsync_StateWriteFails_SendsAnEmptyListAsync()
    {
        // Arrange
        ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(FeedId, [Item("a", s_fetched.AddHours(-1))], TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new() { WriteFailure = new InvalidOperationException("state store failed") };

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
    }

    /// <summary>A window write that fails because the run token is cancelled propagates.</summary>
    [Fact]
    public async Task HandleAsync_StateWriteCancelledByRunToken_ThrowsAsync()
    {
        // Arrange
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new() { WriteFailure = new OperationCanceledException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<SelectedItems> run = select.HandleAsync(s_start, context, runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>
    /// A failure in the work on the Japanese headlines, in the read of their store or in the read of a news store for the stories that
    /// aired, costs the headlines and no English story.
    /// </summary>
    /// <param name="heldFeedId">The feed whose store cannot be opened.</param>
    [Theory]
    [InlineData(JapaneseFeedId)]
    [InlineData(SecondFeedId)]
    public async Task HandleAsync_WorkOnTheHeadlinesFails_KeepsTheEnglishStoriesAsync(string heldFeedId)
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        await this.StoreAsync(SecondFeedId, Item("n", s_fetched.AddHours(-1)));
        await this.StoreAsync(JapaneseFeedId, Item("ja", s_fetched.AddHours(-1)) with { Title = "図書館が開館", Url = "https://feed.example/articles/20261215/k00/00m/010/000001000c" });
        using ListLoggerProvider logs = new();
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(logs));
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched), values => DirectorTestHost.AddJapaneseFeed(values, 3), loggers.CreateLogger<SelectExecutor>());
        using FileStream held = Hold(new StateRootPaths(this._stateRoot).Items(heldFeedId));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((FeedId, "https://feed.example/a"), (selected.FeedId, Assert.Single(selected.Items).ItemId));
        Assert.Empty(selected.FromJapanese);
        Assert.Equal(
            ["Select read no items of mainichi-ja (IOException).", "Select chose mainichi-en; mainichi-en: 1 stored, 1 usable; mainichi-ja: 0 stored, 0 usable."],
            logs.Messages);
    }

    /// <summary>A stop of the run during the work on the headlines ends the run; it is not taken for a failure of that work.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledInTheWorkOnTheHeadlines_ThrowsAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        string headlines = new StateRootPaths(this._stateRoot).Items(JapaneseFeedId);
        Directory.CreateDirectory(Path.GetDirectoryName(headlines)!);
        await File.WriteAllTextAsync(headlines, "{", TestContext.Current.CancellationToken);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        CancellingClock clock = new(runToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, clock, values => DirectorTestHost.AddJapaneseFeed(values, 3));

        // The step reads the clock once at its start and once for the results of the checks, then the item store when it renames the store of the
        // headlines that does not parse.
        clock.ReadingsLeft = 3;

        // Act
        Task<SelectedItems> run = select.HandleAsync(s_start, new FakeWorkflowContext(), runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(File.Exists(headlines));
    }

    /// <summary>
    /// A failure of the filter in the work on the English stories, here a store that cannot be opened, gives an empty selection. When it is
    /// the store of the first news feed, the second one is not used in its place.
    /// </summary>
    /// <param name="heldFeedId">The feed whose store cannot be opened.</param>
    [Theory]
    [InlineData(FeedId)]
    [InlineData(SecondFeedId)]
    public async Task HandleAsync_FilterOfTheEnglishItemsFails_SendsAnEmptySelectionAsync(string heldFeedId)
    {
        // Arrange
        await this.StoreAsync(FeedId);
        await this.StoreAsync(SecondFeedId, Item("n", s_fetched.AddHours(-1)));

        // Act & Assert
        await this.AssertEmptyWhileHeldAsync(new StateRootPaths(this._stateRoot).Items(heldFeedId));
    }

    /// <summary>
    /// A failure of the choice in the work on the English stories, here a fetch state of the feed's host that cannot be opened, gives an
    /// empty selection.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ChoiceOfTheEnglishStoriesFails_SendsAnEmptySelectionAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        StateRootPaths paths = new(this._stateRoot);
        await new FetchStateStore(paths).WriteAsync(FetchState.New("feed.example", s_fetched, TimeSpan.FromHours(3)), TestContext.Current.CancellationToken);

        // Act & Assert
        await this.AssertEmptyWhileHeldAsync(paths.HostState("feed.example"));
    }

    /// <summary>A block without news gets an empty list and holds nothing; its window is in the shared scope for the later steps.</summary>
    [Fact]
    public async Task HandleAsync_BlockWithoutNews_SendsAnEmptyListAndHoldsNothingAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        PrepareProgramme start = s_start with { Block = s_start.Block with { News = false } };
        FakeWorkflowContext context = new();
        using Reservations reservations = TestSettings.CreateReservations(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched), reservations: reservations)
            .HandleAsync(start, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
        Assert.Null(selected.FeedId);
        Assert.Same(start, context.State<PrepareProgramme>("window", "programme"));
        Assert.Empty(await HeldItemsAsync(reservations));
    }

    /// <summary>
    /// The stories of both languages are held for the programme from the choice on, so the next one gets the later English item and no
    /// headline; the same programme gets its own again when the step runs again. What other steps of it chose stays.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ItemsOfBothLanguages_AreHeldForTheProgrammeAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        await this.StoreAsync(JapaneseFeedId, Item("ja-1", s_fetched.AddHours(-1)) with { Title = "図書館が開館", Url = "https://feed.example/articles/20261215/k00/00m/010/000001000c" });
        FakeTimeProvider clock = new(s_fetched);
        using Reservations reservations = TestSettings.CreateReservations(this._stateRoot, clock);
        SelectExecutor select = TestSelect.Create(this._stateRoot, clock, values => DirectorTestHost.AddJapaneseFeed(values, 3), reservations: reservations);
        await reservations.ChooseAsync(
            s_start.Block, (_, own) => Task.FromResult((own with { Pairs = ["9000001"], Downloads = 1 }, true)), TestContext.Current.CancellationToken);

        // Act
        SelectedItems first = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);
        Choices own = await reservations.ChooseAsync(s_start.Block, (_, own) => Task.FromResult((own, own)), TestContext.Current.CancellationToken);
        IReadOnlySet<string> held = await HeldItemsAsync(reservations);
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)), Item("b", s_fetched.AddHours(-2)));
        SelectedItems next = await select.HandleAsync(ProgrammeRig.Window(programmeId: "2026-12-15.1"), new FakeWorkflowContext(), TestContext.Current.CancellationToken);
        SelectedItems again = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["https://feed.example/a"], Ids(first.Items));
        Assert.Equal(["https://feed.example/ja-1"], Ids(first.FromJapanese));
        Assert.Equal(["https://feed.example/a", "https://feed.example/ja-1"], held.Order(StringComparer.Ordinal));
        Assert.Equal(["9000001"], own.Pairs);
        Assert.Equal(1, own.Downloads);
        Assert.Equal(["https://feed.example/b"], Ids(next.Items));
        Assert.Empty(next.FromJapanese);
        Assert.Equal(["https://feed.example/a"], Ids(again.Items));
        Assert.Equal(["https://feed.example/ja-1"], Ids(again.FromJapanese));
    }

    /// <summary>
    /// The choice cannot be written down, because a folder lies at the path of the choice file: the programme gets an empty list and holds
    /// nothing.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ChoiceCannotBeWritten_SendsAnEmptyListAndHoldsNothingAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)));
        Directory.CreateDirectory(Path.Combine(this._stateRoot, "checkpoints", "2026-12-15", "choices.json"));
        using Reservations reservations = TestSettings.CreateReservations(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched), reservations: reservations)
            .HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
        Assert.Null(selected.FeedId);
        Assert.Empty(await HeldItemsAsync(reservations));
    }

    /// <summary>
    /// A story and a headline that a check dropped in an earlier run, a development run or not, are not chosen again: the writer host and the
    /// translator get no call for them. The story that passed and did not air is.
    /// </summary>
    /// <param name="earlier">The programme id of the earlier run.</param>
    [Theory]
    [InlineData("2026-12-15")]
    [InlineData("2026-12-15.1")]
    public async Task HandleAsync_DroppedStoryAndHeadline_AreNotSentToTheWriterAgainAsync(string earlier)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Docks open"));
        await StoreHeadlineAsync(rig);
        rig.Model.Script(WriterStep.Reply("Kawa opened 9 halls."), WriterStep.Reply("The docks open."), WriterStep.Reply("A library lent 8 books."), WriterStep.Reply("The docks open."));
        rig.Translator.Script(WriterStep.Reply("The library lent 9 books."));
        await SelectAndWriteAsync(rig, earlier);

        // Act
        SelectedItems selected = await SelectAndWriteAsync(rig, "2026-12-16");

        // Assert
        Assert.Equal(["https://feed.example/b"], Ids(selected.Items));
        Assert.Empty(selected.FromJapanese);
        Assert.Equal(
            [("write", "Hall opens"), ("write", "Docks open"), ("translate", Headline), ("write", "Docks open")],
            rig.Model.Requests.Select(r => (r.MetadataOp, r.Title)));
        Assert.Single(rig.Translator.Requests);
    }

    /// <summary>
    /// A story that the writer, the speech host or the time limit of the news lost, and a headline that the translator lost, are chosen again.
    /// </summary>
    /// <param name="cause">What lost the item.</param>
    /// <param name="lost">The key of the item.</param>
    [Theory]
    [InlineData("writer", "a")]
    [InlineData("speech host", "a")]
    [InlineData("time limit", "a")]
    [InlineData("translator", "ja")]
    public async Task HandleAsync_ItemLostToAFailure_IsChosenAgainAsync(string cause, string lost)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        await StoreHeadlineAsync(rig);
        rig.Model.Script(cause switch
        {
            "writer" => WriterStep.TypedError(WriteErrorCode.ModelError),
            "time limit" => WriterStep.Hang,
            _ => WriterStep.Reply("The hall opens."),
        });
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, cause == "speech host" ? SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed) : SpeechStep.Success);
        rig.Translator.Script(WriterStep.TypedError(WriteErrorCode.ModelError));

        // Act
        Task<SelectedItems> earlier = SelectAndWriteAsync(rig, "2026-12-15");
        if (cause == "time limit")
        {
            await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
            rig.Time.Advance(rig.Services.GetRequiredService<IOptions<ProgrammeSettings>>().Value.NewsBudget);
        }

        await earlier.ConfigureAwait(true);
        SelectedItems selected = await SelectAsync(rig, new FakeWorkflowContext(), "2026-12-16");

        // Assert
        Assert.Contains("https://feed.example/" + lost, Ids([.. selected.Items, .. selected.FromJapanese]));
    }

    /// <summary>A news feed whose stories were all dropped gives way to the next one, and the log line counts them as not usable.</summary>
    [Fact]
    public async Task HandleAsync_EveryStoryOfAFeedDropped_TakesTheNextFeedAsync()
    {
        // Arrange
        await this.StoreAsync(FeedId, Item("a", s_fetched.AddHours(-1)), Item("b", s_fetched.AddHours(-2)));
        await this.StoreAsync(SecondFeedId, Item("n", s_fetched.AddHours(-3)));
        await TestSelect.CheckedAsync(this._stateRoot, "2026-12-14", "https://feed.example/a", GateVerdict.Drop);
        await TestSelect.CheckedAsync(this._stateRoot, "2026-12-14", "https://feed.example/b", GateVerdict.Drop);
        using ListLoggerProvider logs = new();
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(logs));
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched), logger: loggers.CreateLogger<SelectExecutor>());

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SecondFeedId, selected.FeedId);
        Assert.Equal(["https://feed.example/n"], Ids(selected.Items));
        Assert.Equal(["Select chose nippon-en; mainichi-en: 2 stored, 0 usable; nippon-en: 1 stored, 1 usable."], logs.Messages);
    }

    /// <summary>The items that a programme of another day finds held.</summary>
    private static Task<IReadOnlySet<string>> HeldItemsAsync(Reservations reservations) =>
        reservations.ChooseAsync(ProgrammeRig.Window(programmeId: "2026-12-16").Block, (held, own) => Task.FromResult((own, held.Items)), TestContext.Current.CancellationToken);

    private static Task<SelectedItems> SelectAsync(ProgrammeRig rig, FakeWorkflowContext context, string programmeId) =>
        rig.Create<SelectExecutor>(ProgrammeWorkflow.SelectId).HandleAsync(ProgrammeRig.Window(programmeId: programmeId), context, TestContext.Current.CancellationToken).AsTask();

    /// <summary>Runs the selection and the news step of a programme, which then holds nothing more and has aired nothing.</summary>
    private static async Task<SelectedItems> SelectAndWriteAsync(ProgrammeRig rig, string programmeId)
    {
        FakeWorkflowContext context = new();
        SelectedItems selected = await SelectAsync(rig, context, programmeId).ConfigureAwait(false);
        await rig.Create<NewsExecutor>(ProgrammeWorkflow.NewsId).HandleAsync(selected, context, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Services.GetRequiredService<Reservations>().ReleaseAsync(programmeId).ConfigureAwait(false);
        return selected;
    }

    private static Task StoreHeadlineAsync(ProgrammeRig rig) =>
        rig.Services.GetRequiredService<ItemStore>().MergeAsync(
            JapaneseFeedId,
            [ProgrammeRig.JapaneseItem("ja", Headline) with { Url = "https://feed.example/articles/20261215/k00/00m/010/000001000c" }],
            TestContext.Current.CancellationToken);

    private static string[] Ids(IReadOnlyList<FeedItem> items) => [.. items.Select(i => i.ItemId)];

    private static FileStream Hold(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.None);

    private static FeedItem Item(string key, DateTimeOffset? published) =>
        new("https://feed.example/" + key, FeedId, "The Mainichi", "Title " + key, "A lead.", published, s_fetched, "https://feed.example/" + key);

    private Task StoreAsync(string feedId, params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(feedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);

    /// <summary>Selects while another handle holds a file, and asserts an empty selection with one log line that names the failure.</summary>
    private async Task AssertEmptyWhileHeldAsync(string file)
    {
        using ListLoggerProvider logs = new();
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(logs));
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched), logger: loggers.CreateLogger<SelectExecutor>());
        using FileStream held = Hold(file);

        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken).ConfigureAwait(false);

        Assert.Null(selected.FeedId);
        Assert.Empty(selected.Items);
        Assert.Empty(selected.FromJapanese);
        Assert.Equal(["Select failed (IOException); sending an empty list."], logs.Messages);
    }

    /// <summary>A clock that cancels the run at a set reading.</summary>
    private sealed class CancellingClock(CancellationTokenSource runToken) : TimeProvider
    {
        /// <summary>Gets or sets the number of readings up to the one that cancels; 0 for none.</summary>
        public int ReadingsLeft { get; set; }

        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow()
        {
            if (this.ReadingsLeft > 0 && --this.ReadingsLeft == 0)
            {
                runToken.Cancel();
            }

            return s_fetched;
        }
    }
}
