// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Source;

/// <summary>Tests for the item store <c>source/mainichi-en/items.json</c> (FR-001, research.md R13).</summary>
public sealed class ItemStoreTests : IDisposable
{
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-items-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A store that parses but is incomplete (no <c>items</c>; a null item) counts as empty, and the next merge replaces it with a
    /// complete store.
    /// </summary>
    /// <param name="json">The file content.</param>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"items":[null]}""")]
    public async Task LatestItemsAsync_IncompleteStore_IsEmptyAndTheNextMergeReplacesItAsync(string json)
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Items("mainichi-en"))!);
        await File.WriteAllTextAsync(paths.Items("mainichi-en"), json, TestContext.Current.CancellationToken);
        ItemStore store = new(paths, NullLogger<ItemStore>.Instance);

        // Act
        IReadOnlyList<FeedItem> before = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);
        await store.MergeAsync("mainichi-en", [Item("a", "First title")], TestContext.Current.CancellationToken);
        IReadOnlyList<FeedItem> after = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(before);
        Assert.Equal(["https://feed.example/a"], after.Select(i => i.ItemId));
    }

    /// <summary>A merge keeps the first copy of an item id and appends new items in feed order.</summary>
    [Fact]
    public async Task MergeAsync_RepeatedItemId_KeepsTheFirstCopyAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), NullLogger<ItemStore>.Instance);
        await store.MergeAsync("mainichi-en", [Item("a", "First title"), Item("b", "Second title")], TestContext.Current.CancellationToken);

        // Act
        await store.MergeAsync("mainichi-en", [Item("c", "Third title"), Item("a", "Changed title")], TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);
        Assert.Equal(["https://feed.example/a", "https://feed.example/b", "https://feed.example/c"], items.Select(i => i.ItemId));
        Assert.Equal("First title", items[0].Title);
    }

    /// <summary>An item is found by its id; an unknown id gives null.</summary>
    [Fact]
    public async Task GetItemAsync_KnownAndUnknownIds_FindsOnlyTheKnownAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), NullLogger<ItemStore>.Instance);
        await store.MergeAsync("mainichi-en", [Item("a", "First title")], TestContext.Current.CancellationToken);

        // Act
        FeedItem? known = await store.GetItemAsync("https://feed.example/a", TestContext.Current.CancellationToken);
        FeedItem? unknown = await store.GetItemAsync("https://feed.example/z", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("First title", known?.Title);
        Assert.Null(unknown);
    }

    /// <summary>The store is written atomically to <c>source/mainichi-en/items.json</c> as <c>{"items":[...]}</c>; no temporary file stays.</summary>
    [Fact]
    public async Task MergeAsync_Items_WritesTheContractFileAtomicallyAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), NullLogger<ItemStore>.Instance);

        // Act
        await store.MergeAsync("mainichi-en", [Item("a", "First title")], TestContext.Current.CancellationToken);

        // Assert
        string folder = Path.Combine(this._stateRoot, "source", "mainichi-en");
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "items.json"), TestContext.Current.CancellationToken));
        JsonElement item = Assert.Single(file.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("https://feed.example/a", item.GetProperty("item_id").GetString());
        Assert.Equal("mainichi-en", item.GetProperty("feed_id").GetString());
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    /// <summary>A feed with no store file has no items.</summary>
    [Fact]
    public async Task LatestItemsAsync_NoStoreFile_GivesAnEmptyListAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), NullLogger<ItemStore>.Instance);

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(items);
    }

    private static FeedItem Item(string key, string title) =>
        new("https://feed.example/" + key, "mainichi-en", "The Mainichi", title, "A lead.", null, s_fetched, "https://feed.example/" + key);
}
