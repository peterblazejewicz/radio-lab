// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The item store <c>source/&lt;feed_id&gt;/items.json</c> (FR-001, research.md R13): merged by <c>item_id</c>, first copy kept,
/// written atomically. The source service is its one writer. No pruning in M1.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="logger">The logger of an unreadable store.</param>
internal sealed class ItemStore(StateRootPaths paths, ILogger<ItemStore> logger)
{
    /// <summary>Merges fetched items into the store of a feed.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="items">The fetched items in feed order.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public async Task MergeAsync(string feedId, IReadOnlyList<FeedItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        List<FeedItem> stored = [.. await this.LatestItemsAsync(feedId, cancellationToken).ConfigureAwait(false)];
        HashSet<string> known = [.. stored.Select(i => i.ItemId)];
        stored.AddRange(items.Where(i => known.Add(i.ItemId)));
        await AtomicFile.WriteJsonAsync(paths.Items(feedId), new StoreFile(stored), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The stored items of a feed, in store order.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The items; empty when the feed has no store, or when the store is unreadable or incomplete (the next merge replaces it).</returns>
    public async Task<IReadOnlyList<FeedItem>> LatestItemsAsync(string feedId, CancellationToken cancellationToken)
    {
        try
        {
            StoreFile? file = await AtomicFile.ReadJsonAsync<StoreFile>(paths.Items(feedId), cancellationToken).ConfigureAwait(false);
            return file?.Items ?? [];
        }
        catch (JsonException)
        {
            logger.LogWarning("Item store of {FeedId} not readable; it counts as empty and the next merge replaces it.", feedId);
            return [];
        }
    }

    /// <summary>Finds an item of the M1 feed by its id.</summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The item, or null.</returns>
    public async Task<FeedItem?> GetItemAsync(string itemId, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = await this.LatestItemsAsync(MainichiFeed.FeedId, cancellationToken).ConfigureAwait(false);
        return items.FirstOrDefault(i => i.ItemId == itemId);
    }

    /// <summary>The file shape: <c>{"items":[FeedItem, ...]}</c>.</summary>
    /// <param name="Items">The items.</param>
    internal sealed record StoreFile(IReadOnlyList<FeedItem> Items);
}
