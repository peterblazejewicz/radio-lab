// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the item store <c>source/&lt;feed_id&gt;/items.json</c>.</summary>
public sealed class ItemStoreTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string SourceFolder = "source";
    private const string FeedId = "mainichi-en";
    private const string NipponFeedId = "nippon-en";
    private const string StorePath = "source/mainichi-en/items.json";
    private const string RenamedName = "items.json.bad-20261215T030405678Z";
    private const string TruncatedJson = """{"items":[""";
    private const string NoItemsJson = "{}";
    private const string ItemWithoutTitleJson = """{"items":[{"item_id":"https://feed.example/a","feed_id":"mainichi-en","source_name":"The Mainichi","lead":"A lead.","published_at":null,"fetched_at":"2026-12-15T03:00:00+00:00","url":"https://feed.example/a"}]}""";
    private const string NullItemJson = """{"items":[null]}""";
    private const string PastLimit = "2026-11-27T14:49:05.677+00:00";
    private const string WithinLimit = "2026-12-10T03:00:00+00:00";
    private const string Published = "2026-11-27T12:00:00+00:00";
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 3, 4, 5, 678, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-items-").FullName;
    private readonly ListLoggerProvider _errors = new();
    private readonly ILoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="ItemStoreTests"/> class.</summary>
    public ItemStoreTests() => this._loggers = LoggerFactory.Create(b => b.AddProvider(this._errors).SetMinimumLevel(LogLevel.Error));

    private string Folder => Path.Combine(this._stateRoot, SourceFolder, FeedId);

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A store that does not parse is renamed aside on a read of the latest items, with one error, and counts as empty.</summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData(TruncatedJson)]
    [InlineData(NoItemsJson)]
    [InlineData(ItemWithoutTitleJson)]
    [InlineData(NullItemJson)]
    public async Task LatestItemsAsync_UnreadableStore_RenamesItAsideAndIsEmptyAsync(string json)
    {
        // Arrange
        await this.WriteStoreAsync(json);
        ItemStore store = this.CreateStore();

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(items);
        Assert.False(File.Exists(Path.Combine(this.Folder, ItemsFile)));
        await this.AssertRenamedAsideAsync(json);
    }

    /// <summary>A store that does not parse is renamed aside on a read of one item, with one error, and the item is not found.</summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData(TruncatedJson)]
    [InlineData(NoItemsJson)]
    [InlineData(ItemWithoutTitleJson)]
    [InlineData(NullItemJson)]
    public async Task GetItemAsync_UnreadableStore_RenamesItAsideAndIsNullAsync(string json)
    {
        // Arrange
        await this.WriteStoreAsync(json);
        ItemStore store = this.CreateStore();

        // Act
        FeedItem? item = await store.GetItemAsync(FeedId, "https://feed.example/a", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(item);
        Assert.False(File.Exists(Path.Combine(this.Folder, ItemsFile)));
        await this.AssertRenamedAsideAsync(json);
    }

    /// <summary>A merge that finds a store that does not parse renames it aside, with one error, and writes a complete store with only the merged items.</summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData(TruncatedJson)]
    [InlineData(NoItemsJson)]
    [InlineData(ItemWithoutTitleJson)]
    [InlineData(NullItemJson)]
    public async Task MergeAsync_UnreadableStore_RenamesItAsideAndWritesOnlyTheMergedItemsAsync(string json)
    {
        // Arrange
        await this.WriteStoreAsync(json);
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(FeedId, [Item("b", "Second title")], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/b"], items.Select(i => i.ItemId));
        await this.AssertRenamedAsideAsync(json);
    }

    /// <summary>A read after an earlier read renamed the store aside finds no store: it is empty and logs no second error.</summary>
    [Fact]
    public async Task LatestItemsAsync_AfterTheStoreWasRenamedAside_IsEmptyWithNoSecondErrorAsync()
    {
        // Arrange
        await this.WriteStoreAsync(TruncatedJson);
        ItemStore store = this.CreateStore();
        await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(items);
        Assert.Single(this._errors.Messages);
    }

    /// <summary>
    /// Eight reads and one merge that start at once on a store that does not parse: the store is renamed aside once, with one error,
    /// and the merged store stays in place. Limit: the order of the reads and the merge is not controlled, so without the store's lock
    /// this test fails only on a run where a read finds the unreadable store before the merge replaces it and renames it after.
    /// </summary>
    [Fact]
    public async Task MergeAsync_ConcurrentReadsOfAnUnreadableStore_KeepTheMergedStoreAsync()
    {
        // Arrange
        await this.WriteStoreAsync(TruncatedJson);
        ItemStore store = this.CreateStore();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Act
        await Task.WhenAll(
            [
                .. Enumerable.Range(0, 8).Select(_ => Task.Run(() => store.LatestItemsAsync(FeedId, ct), ct)),
                Task.Run(() => store.MergeAsync(FeedId, [Item("b", "Second title")], ct), ct),
            ]);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, ct);
        Assert.Equal(["https://feed.example/b"], items.Select(i => i.ItemId));
        await this.AssertRenamedAsideAsync(TruncatedJson);
    }

    /// <summary>A merge keeps the first copy of an item id and appends new items in feed order.</summary>
    [Fact]
    public async Task MergeAsync_RepeatedItemId_KeepsTheFirstCopyAsync()
    {
        // Arrange
        ItemStore store = this.CreateStore();
        await store.MergeAsync(FeedId, [Item("a", "First title"), Item("b", "Second title")], TestContext.Current.CancellationToken);

        // Act
        await store.MergeAsync(FeedId, [Item("c", "Third title"), Item("a", "Changed title")], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/a", "https://feed.example/b", "https://feed.example/c"], items.Select(i => i.ItemId));
        Assert.Equal("First title", items[0].Title);
    }

    /// <summary>An item is found by its id; an unknown id gives null.</summary>
    [Fact]
    public async Task GetItemAsync_KnownAndUnknownIds_FindsOnlyTheKnownAsync()
    {
        // Arrange
        ItemStore store = this.CreateStore();
        await store.MergeAsync(FeedId, [Item("a", "First title")], TestContext.Current.CancellationToken);

        // Act
        FeedItem? known = await store.GetItemAsync(FeedId, "https://feed.example/a", TestContext.Current.CancellationToken);
        FeedItem? unknown = await store.GetItemAsync(FeedId, "https://feed.example/z", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("First title", known?.Title);
        Assert.Null(unknown);
    }

    /// <summary>The store is written atomically to <c>source/mainichi-en/items.json</c> as <c>{"items":[...]}</c>; no temporary file stays.</summary>
    [Fact]
    public async Task MergeAsync_Items_WritesTheContractFileAtomicallyAsync()
    {
        // Arrange
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(FeedId, [Item("a", "First title")], TestContext.Current.CancellationToken);

        // Assert
        string folder = Path.Combine(this._stateRoot, SourceFolder, FeedId);
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, ItemsFile), TestContext.Current.CancellationToken));
        JsonElement item = Assert.Single(file.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("https://feed.example/a", item.GetProperty("item_id").GetString());
        Assert.Equal(FeedId, item.GetProperty("feed_id").GetString());
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    /// <summary>
    /// A merge drops a stored item fetched before now minus the join window (14 days) plus the feed's item age limit (36 h for the
    /// first news feed, 7 days for the fallback feed) plus the oldest age of a last good bulletin that may air (48 h) plus the
    /// preparation lead (15 min), keeps one fetched exactly at that limit, and adds the merged item. The fetch time decides: the
    /// dropped item was published after the limit and the kept one before it.
    /// </summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="atLimit">The fetch time exactly at the limit.</param>
    /// <param name="older">The fetch time 1 ms before the limit.</param>
    [Theory]
    [InlineData(FeedId, "2026-11-27T14:49:05.678+00:00", "2026-11-27T14:49:05.677+00:00")]
    [InlineData(NipponFeedId, "2026-11-22T02:49:05.678+00:00", "2026-11-22T02:49:05.677+00:00")]
    public async Task MergeAsync_ItemsPastTheJoinWindow_DropsTheOlderAndKeepsTheOneAtTheLimitAsync(string feedId, string atLimit, string older)
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        await AtomicFile.WriteJsonAsync(
            paths.Items(feedId),
            new ItemStore.StoreFile([FeedItemOf(feedId, "old", Instant(older), Instant(atLimit).AddDays(1)), FeedItemOf(feedId, "limit", Instant(atLimit), Instant(older).AddDays(-1))]),
            TestContext.Current.CancellationToken);
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(feedId, [FeedItemOf(feedId, "new", s_fetched)], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(feedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/limit", "https://feed.example/new"], items.Select(i => i.ItemId));
        Assert.Equal(Instant(atLimit), items[0].FetchedAt);
    }

    /// <summary>
    /// An undated stored item fetched 1 ms before the limit (14 days plus 36 h plus 48 h plus 15 min before now) that the fetched
    /// feed still lists is kept once, with its stored fetch time; the new item is added after it.
    /// </summary>
    [Fact]
    public async Task MergeAsync_UndatedItemStillListedPastTheLimit_KeepsItsStoredFetchTimeAsync()
    {
        // Arrange
        await this.WriteStoredItemsAsync(FeedItemOf(FeedId, "listed", Instant(PastLimit)));
        ItemStore store = this.CreateStore();

        // Act
        FeedItem listed = FeedItemOf(FeedId, "listed", s_fetched) with { Url = "https://feed.example/listed-page" };
        await store.MergeAsync(FeedId, [listed, FeedItemOf(FeedId, "new", s_fetched)], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/listed", "https://feed.example/new"], items.Select(i => i.ItemId));
        Assert.Equal(Instant(PastLimit), items[0].FetchedAt);
        Assert.Null(items[0].PublishedAt);
    }

    /// <summary>
    /// A dated stored item fetched 1 ms before the limit that the fetched feed still lists is kept once, with its stored fetch time.
    /// </summary>
    [Fact]
    public async Task MergeAsync_DatedItemStillListedPastTheLimit_KeepsItsStoredFetchTimeAsync()
    {
        // Arrange
        await this.WriteStoredItemsAsync(FeedItemOf(FeedId, "listed", Instant(PastLimit), Instant(Published)));
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(FeedId, [FeedItemOf(FeedId, "listed", s_fetched, Instant(Published))], TestContext.Current.CancellationToken);

        // Assert
        FeedItem item = Assert.Single(await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken));
        Assert.Equal("https://feed.example/listed", item.ItemId);
        Assert.Equal(Instant(PastLimit), item.FetchedAt);
    }

    /// <summary>A stored item fetched 1 ms before the limit that the fetched feed no longer lists is dropped.</summary>
    [Fact]
    public async Task MergeAsync_UnlistedItemPastTheLimit_DropsItAsync()
    {
        // Arrange
        await this.WriteStoredItemsAsync(FeedItemOf(FeedId, "gone", Instant(PastLimit)));
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(FeedId, [FeedItemOf(FeedId, "new", s_fetched)], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/new"], items.Select(i => i.ItemId));
    }

    /// <summary>A stored item fetched after the limit that the fetched feed no longer lists is kept, with its stored fetch time.</summary>
    [Fact]
    public async Task MergeAsync_UnlistedItemWithinTheLimit_KeepsItAsync()
    {
        // Arrange
        await this.WriteStoredItemsAsync(FeedItemOf(FeedId, "gone", Instant(WithinLimit)));
        ItemStore store = this.CreateStore();

        // Act
        await store.MergeAsync(FeedId, [FeedItemOf(FeedId, "new", s_fetched)], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/gone", "https://feed.example/new"], items.Select(i => i.ItemId));
        Assert.Equal(Instant(WithinLimit), items[0].FetchedAt);
    }

    /// <summary>
    /// The lookup takes the feed id: an item of the fallback feed is found in <c>source/nippon-en/items.json</c>, and the same id is
    /// not found in the store of the first news feed.
    /// </summary>
    [Fact]
    public async Task GetItemAsync_FallbackFeedItem_IsFoundInItsOwnStoreOnlyAsync()
    {
        // Arrange
        ItemStore store = this.CreateStore();
        await store.MergeAsync(FeedId, [Item("a", "First title")], TestContext.Current.CancellationToken);
        await store.MergeAsync(NipponFeedId, [FeedItemOf(NipponFeedId, "n", s_fetched)], TestContext.Current.CancellationToken);

        // Act
        FeedItem? found = await store.GetItemAsync(NipponFeedId, "https://feed.example/n", TestContext.Current.CancellationToken);
        FeedItem? inOtherStore = await store.GetItemAsync(FeedId, "https://feed.example/n", TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(Path.Combine(this._stateRoot, SourceFolder, NipponFeedId, ItemsFile)));
        Assert.Equal((NipponFeedId, "Title n"), (found?.FeedId, found?.Title));
        Assert.Null(inOtherStore);
    }

    /// <summary>A feed with no store file has no items.</summary>
    [Fact]
    public async Task LatestItemsAsync_NoStoreFile_GivesAnEmptyListAsync()
    {
        // Arrange
        ItemStore store = this.CreateStore();

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(FeedId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(items);
    }

    private ItemStore CreateStore() => TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_now), this._loggers.CreateLogger<ItemStore>());

    private async Task WriteStoreAsync(string json)
    {
        Directory.CreateDirectory(this.Folder);
        await File.WriteAllTextAsync(Path.Combine(this.Folder, ItemsFile), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private Task WriteStoredItemsAsync(params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(FeedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);

    /// <summary>One renamed file holds the original bytes; one error names the relative path, with no absolute path and no content.</summary>
    private async Task AssertRenamedAsideAsync(string json)
    {
        string renamed = Assert.Single(Directory.GetFiles(this.Folder, "items.json.bad-*"));
        Assert.Equal(RenamedName, Path.GetFileName(renamed));
        Assert.Equal(json, await File.ReadAllTextAsync(renamed, TestContext.Current.CancellationToken).ConfigureAwait(false));
        string error = Assert.Single(this._errors.Messages);
        Assert.Contains(StorePath, error, StringComparison.Ordinal);
        Assert.DoesNotContain(this._stateRoot, error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(json, error, StringComparison.Ordinal);
    }

    private static DateTimeOffset Instant(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static FeedItem FeedItemOf(string feedId, string key, DateTimeOffset fetchedAt, DateTimeOffset? publishedAt = null) =>
        new("https://feed.example/" + key, feedId, "A source", "Title " + key, "A lead.", publishedAt, fetchedAt, "https://feed.example/" + key);

    private static FeedItem Item(string key, string title) =>
        new("https://feed.example/" + key, FeedId, "The Mainichi", title, "A lead.", null, s_fetched, "https://feed.example/" + key);
}
