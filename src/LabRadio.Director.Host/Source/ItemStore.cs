// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// The item store <c>source/&lt;feed_id&gt;/items.json</c>: merged by <c>item_id</c>, first copy kept, written atomically. The source
/// service is its one writer. A merge drops each stored item that the fetched feed no longer lists and that was fetched before now
/// minus the join window, the feed's item age limit, the last good bulletin's maximum age and the preparation lead: a preparation
/// chooses an item at most the age limit after its fetch and builds the bulletin within the lead, a later preparation can air that
/// bulletin again up to its maximum age after the build, and the item then stays a full window, so the as-run log joins to it. A
/// stored item that the feed still lists keeps its first fetch time, so it does not look new again while it is listed. A store
/// that does not parse is renamed aside on any read, with the suffix <c>.bad-&lt;UTC time&gt;</c>, and counts as empty. One lock covers
/// each read with its rename and each merge, so a reader never renames a store that a merge has just written.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="feed">The feed settings: the join window.</param>
/// <param name="feeds">The feed list: the item age limit of each feed.</param>
/// <param name="programme">The programme settings: the preparation lead.</param>
/// <param name="time">The clock of the merge and of the suffix of a store renamed aside.</param>
/// <param name="logger">The logger of an unreadable store.</param>
internal sealed class ItemStore(StateRootPaths paths, IOptions<FeedSettings> feed, IOptions<FeedListSettings> feeds, IOptions<ProgrammeSettings> programme, TimeProvider time, ILogger<ItemStore> logger) : IDisposable
{
    private const string RenamedSuffix = ".bad-";
    private const string RenamedTimeFormat = "yyyyMMdd'T'HHmmssfff'Z'";

    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Merges fetched items into the store of a feed of the feed list; stored items past the join window that the fetch does not
    /// list are dropped first, one fetched exactly at the limit is kept.
    /// </summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="items">The fetched items in feed order.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public async Task MergeAsync(string feedId, IReadOnlyList<FeedItem> items, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<FeedItem> stored = [.. await this.ReadAsync(feedId, cancellationToken).ConfigureAwait(false)];
            TimeSpan maxItemAge = feeds.Value.Feeds.Single(f => f.Id == feedId).MaxItemAge!.Value;
            DateTimeOffset oldest = time.GetUtcNow() - feed.Value.JoinWindow - maxItemAge - LastGoodBulletinStore.MaxAge - programme.Value.PreparationLead;
            HashSet<string> listed = [.. items.Select(i => i.ItemId)];
            stored.RemoveAll(i => i.FetchedAt < oldest && !listed.Contains(i.ItemId));
            HashSet<string> known = [.. stored.Select(i => i.ItemId)];
            stored.AddRange(items.Where(i => known.Add(i.ItemId)));
            await AtomicFile.WriteJsonAsync(paths.Items(feedId), new StoreFile(stored), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>The stored items of a feed, in store order.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The items; empty when the feed has no store, or when the store is unreadable or incomplete (it is renamed aside).</returns>
    public async Task<IReadOnlyList<FeedItem>> LatestItemsAsync(string feedId, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ReadAsync(feedId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>Reads the store, and renames it aside when it does not parse; the caller holds the lock.</summary>
    private async Task<IReadOnlyList<FeedItem>> ReadAsync(string feedId, CancellationToken cancellationToken)
    {
        string path = paths.Items(feedId);
        try
        {
            StoreFile? file = await AtomicFile.ReadJsonAsync<StoreFile>(path, cancellationToken).ConfigureAwait(false);
            return file?.Items ?? [];
        }
        catch (JsonException)
        {
            this.RenameAside(path);
            return [];
        }
    }

    /// <summary>Finds an item of a feed by its id.</summary>
    /// <param name="feedId">The feed id.</param>
    /// <param name="itemId">The item id.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The item, or null.</returns>
    public async Task<FeedItem?> GetItemAsync(string feedId, string itemId, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = await this.LatestItemsAsync(feedId, cancellationToken).ConfigureAwait(false);
        return items.FirstOrDefault(i => i.ItemId == itemId);
    }

    /// <summary>
    /// Moves an unreadable store to <c>&lt;name&gt;.bad-&lt;UTC time&gt;</c> without overwrite and logs its state-root-relative path, never
    /// its content.
    /// </summary>
    private void RenameAside(string path)
    {
        string aside = path + RenamedSuffix + time.GetUtcNow().ToString(RenamedTimeFormat, CultureInfo.InvariantCulture);
        File.Move(path, aside, overwrite: false);
        logger.LogError("Item store {Path} is unreadable; it is renamed to {Aside} and counts as empty.", paths.Relative(path), paths.Relative(aside));
    }

    /// <summary>The file shape: <c>{"items":[FeedItem, ...]}</c>.</summary>
    /// <param name="Items">The items.</param>
    internal sealed record StoreFile(IReadOnlyList<FeedItem> Items);
}
