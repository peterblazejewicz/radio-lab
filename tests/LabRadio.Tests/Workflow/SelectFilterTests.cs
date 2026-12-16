// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Workflow;

/// <summary>The filters of <c>Select</c>: wire copy, repeats, age, aired items and a stopped source.</summary>
public sealed class SelectFilterTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string FeedId = "mainichi-en";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly PrepareProgramme s_start = new("2026-12-15", new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), SpeechReady: true);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-select-filter-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A lead dateline that credits a wire service (whole word, any dash form) or a bracketed credit that is not the feed's own drops the item.</summary>
    [Theory]
    [InlineData("HARBORTON (Kyodo) -- Ferry service resumed on", false)]
    [InlineData("HARBORTON (kyodo news) -- Ferry service resumed on", false)]
    [InlineData("HARBORTON (Jiji Press) — Ferry service resumed on", false)]
    [InlineData("HARBORTON (AP) – Ferry service resumed on", false)]
    [InlineData("HARBORTON (Xinhua) - Ferry service resumed on", false)]
    [InlineData("REUTERS -- Ferry service resumed on", false)]
    [InlineData("HARBORTON (Harbor Daily) -- Ferry service resumed on", false)]
    [InlineData("HARBORTON (Mainichi) -- Ferry service resumed on", true)]
    [InlineData("HARBORTON -- Ferry service resumed on", true)]
    [InlineData("APEC ministers said -- in a joint statement -- that", true)]
    [InlineData("HARBORTON -- The ferry operator (AP partner) said", true)]
    [InlineData("Ferry service resumed on Tuesday, Kyodo said", true)]
    [InlineData("", true)]
    public async Task HandleAsync_LeadDateline_DropsWireCopyAsync(string lead, bool kept)
    {
        // Arrange
        await this.StoreAsync(Item("a", "Ferry service to the islands resumes", lead));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(kept ? 1 : 0, selected.Items.Count);
    }

    /// <summary>A bracketed or dateline credit in the title that names a wire service drops the item.</summary>
    [Theory]
    [InlineData("Port talks resume in the north (AP)", false)]
    [InlineData("Port talks resume in the north (Bloomberg)", false)]
    [InlineData("Yonhap -- Port talks resume in the north", false)]
    [InlineData("Port talks resume in the north (update)", true)]
    [InlineData("APEC ministers meet in the north", true)]
    [InlineData("Port talks resume in the north (Mainichi)", true)]
    public async Task HandleAsync_TitleCredit_DropsWireCopyAsync(string title, bool kept)
    {
        // Arrange
        await this.StoreAsync(Item("a", title, "Talks on the port resumed on"));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(kept ? 1 : 0, selected.Items.Count);
    }

    /// <summary>Of the fixture's items, wire copy and other credits are dropped and the repeat link is kept once.</summary>
    [Fact]
    public async Task HandleAsync_FixtureItems_KeepsOwnItemsOnlyAsync()
    {
        // Arrange
        using MemoryStream body = new(FakeFeedServer.Fixture());
        await new ItemStore(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), NullLogger<ItemStore>.Instance).MergeAsync(FeedId, FeedReader.Read(body, FeedId, "The Mainichi", s_now.AddHours(-1)).Items, TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(
            ["001", "004", "006", "007", "008", "011"],
            selected.Items.Select(i => i.ItemId[^3..]).Order(StringComparer.Ordinal));
    }

    /// <summary>A repeated <c>item_id</c> in the store is sent once.</summary>
    [Fact]
    public async Task HandleAsync_RepeatedItemId_SendsItOnceAsync()
    {
        // Arrange
        await AtomicFile.WriteJsonAsync(
            new StateRootPaths(this._stateRoot).Items(FeedId),
            new ItemStore.StoreFile([Item("a", "First title"), Item("a", "Second title"), Item("b", "Third title")]),
            TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(["First title", "Third title"], selected.Items.Select(i => i.Title));
    }

    /// <summary>Items over <c>Feed:MaxItemAge</c> (36 h) from <c>published_at</c>, else <c>fetched_at</c>, are dropped; at the age they are kept.</summary>
    [Fact]
    public async Task HandleAsync_ItemAge_DropsItemsOverTheLimitAsync()
    {
        // Arrange
        TimeSpan limit = TimeSpan.FromHours(36);
        await this.StoreAsync(
            Dated("at-limit", "At the limit", s_now - limit, s_now.AddHours(-1)),
            Dated("over", "Over the limit", s_now - limit - TimeSpan.FromTicks(1), s_now.AddHours(-1)),
            Dated("old-published", "Old by publication", s_now.AddHours(-37), s_now.AddHours(-1)),
            Dated("fetched-fresh", "Fresh by fetch", null, s_now.AddHours(-35)),
            Dated("fetched-old", "Old by fetch", null, s_now.AddHours(-37)));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(["Fresh by fetch", "At the limit"], selected.Items.Select(i => i.Title));
    }

    /// <summary>An item with an <c>ended</c> <c>played</c> as-run record is dropped; a skipped one is kept.</summary>
    [Fact]
    public async Task HandleAsync_AiredItem_IsDroppedAsync()
    {
        // Arrange
        await this.StoreAsync(Item("played", "Played before"), Item("skipped", "Skipped before"), Item("new", "Never aired"));
        string asRun = new StateRootPaths(this._stateRoot).AsRun;
        await JsonLines.AppendAsync(asRun, Record("https://news.example/played", AsRunOutcome.Played, null), TestContext.Current.CancellationToken);
        await JsonLines.AppendAsync(asRun, Record("https://news.example/skipped", AsRunOutcome.Skipped, AsRunReason.HardOut), TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(["Skipped before", "Never aired"], selected.Items.Select(i => i.Title));
    }

    /// <summary>At most 8 items are sent, in order, after the filters.</summary>
    [Fact]
    public async Task HandleAsync_TenOwnItemsAndWireCopy_SendsTheEightNewestOwnItemsAsync()
    {
        // Arrange
        List<FeedItem> items = [Item("wire", "Newest but wire (Reuters)", published: s_now)];
        items.AddRange(Enumerable.Range(1, 10).Select(i => Item("own" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), "Own " + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), published: s_now.AddMinutes(-i))));
        await this.StoreAsync([.. items]);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(["Own 01", "Own 02", "Own 03", "Own 04", "Own 05", "Own 06", "Own 07", "Own 08"], selected.Items.Select(i => i.Title));
    }

    /// <summary>A stopped source gives an empty list, also when the store holds items.</summary>
    [Fact]
    public async Task HandleAsync_StoppedSource_SendsAnEmptyListAsync()
    {
        // Arrange
        await this.StoreAsync(Item("a", "An own item"));
        FetchState stopped = new(
            "feed.example",
            StopReason: "http_403",
            NextFetchAt: s_now,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(stopped, TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Empty(selected.Items);
    }

    /// <summary>A store that does not parse gives an empty list and stays renamed aside.</summary>
    [Fact]
    public async Task HandleAsync_UnparsableStore_SendsAnEmptyListAndLeavesTheRenamedFileAsync()
    {
        // Arrange
        string folder = Path.Combine(this._stateRoot, "source", FeedId);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, ItemsFile), """{"items":[""", TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Empty(selected.Items);
        Assert.False(File.Exists(Path.Combine(folder, ItemsFile)));
        Assert.Equal("items.json.bad-20261215T064500000Z", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
    }

    /// <summary>A fetch state without a stop reason does not stop <c>Select</c>.</summary>
    [Fact]
    public async Task HandleAsync_RunningSource_SendsTheItemsAsync()
    {
        // Arrange
        await this.StoreAsync(Item("a", "An own item"));
        FetchState running = new(
            "feed.example",
            StopReason: null,
            NextFetchAt: s_now,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(running, TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Single(selected.Items);
    }

    private static FeedItem Item(string key, string title, string lead = "An invented lead.", DateTimeOffset? published = null) =>
        new("https://news.example/" + key, FeedId, "The Mainichi", title, lead, published ?? s_now.AddHours(-1), s_now.AddMinutes(-30), "https://news.example/" + key);

    private static FeedItem Dated(string key, string title, DateTimeOffset? published, DateTimeOffset fetched) =>
        new("https://news.example/" + key, FeedId, "The Mainichi", title, "An invented lead.", published, fetched, "https://news.example/" + key);

    private static AsRunEntry Record(string itemId, AsRunOutcome outcome, AsRunReason? reason) =>
        new("2026-12-14", 3, AsRunEvent.Ended, EntryKind.NewsItem, [itemId], s_now.AddDays(-1), s_now.AddDays(-1), outcome, reason);

    private Task StoreAsync(params FeedItem[] items) =>
        new ItemStore(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), NullLogger<ItemStore>.Instance).MergeAsync(FeedId, items, TestContext.Current.CancellationToken);

    private async Task<SelectedItems> SelectAsync() =>
        await TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_now)).HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken).ConfigureAwait(false);
}
