// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the item store <c>source/mainichi-en/items.json</c>.</summary>
public sealed class ItemStoreTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string SourceFolder = "source";
    private const string FeedId = "mainichi-en";
    private const string StorePath = "source/mainichi-en/items.json";
    private const string RenamedName = "items.json.bad-20261215T030405678Z";
    private const string TruncatedJson = """{"items":[""";
    private const string NoItemsJson = "{}";
    private const string ItemWithoutTitleJson = """{"items":[{"item_id":"https://feed.example/a","feed_id":"mainichi-en","source_name":"The Mainichi","lead":"A lead.","published_at":null,"fetched_at":"2026-12-15T03:00:00+00:00","url":"https://feed.example/a"}]}""";
    private const string NullItemJson = """{"items":[null]}""";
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

    private ItemStore CreateStore() => new(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), this._loggers.CreateLogger<ItemStore>());

    private async Task WriteStoreAsync(string json)
    {
        Directory.CreateDirectory(this.Folder);
        await File.WriteAllTextAsync(Path.Combine(this.Folder, ItemsFile), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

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

    private static FeedItem Item(string key, string title) =>
        new("https://feed.example/" + key, FeedId, "The Mainichi", title, "A lead.", null, s_fetched, "https://feed.example/" + key);
}
