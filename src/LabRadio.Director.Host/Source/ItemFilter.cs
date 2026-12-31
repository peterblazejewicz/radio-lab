// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// Leaves out the items that cannot go into a bulletin: a repeated id, an item over the age limit of its feed, an item that another
/// programme holds, in a scheduled programme an item that a scheduled programme played, and wire copy where the feed drops it. The others
/// are passed on unchanged and in order.
/// </summary>
/// <param name="store">The item store.</param>
/// <param name="asRun">The index of the as-run log (the aired set).</param>
/// <param name="wireCredits">The wire list.</param>
internal sealed class ItemFilter(ItemStore store, AsRunIndex asRun, WireCredits wireCredits)
{
    /// <summary>The dash forms that end a dateline: <c>--</c>, em dash, en dash and a spaced hyphen.</summary>
    private static readonly string[] s_datelineEnds = ["--", "—", "–", " - "];

    private static readonly Regex s_bracketed = new(@"\(([^()]*)\)", RegexOptions.CultureInvariant);

    private readonly Regex _wire = WholeWords(wireCredits.Credits);

    /// <summary>Reads the stored items of a news feed and keeps the usable ones.</summary>
    /// <param name="feed">The news feed.</param>
    /// <param name="held">The ids of the items that other programmes hold.</param>
    /// <param name="development">Whether the items are for a development run, which leaves out no aired item.</param>
    /// <param name="now">The time of the age check.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of stored items and the usable ones.</returns>
    public async Task<(int Stored, IReadOnlyList<FeedItem> Kept)> ReadNewsAsync(FeedDefinition feed, IReadOnlySet<string> held, bool development, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(feed.Id, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<FeedItem> kept = this.KeepUsable(feed, items, held, development, now);
        if (feed.WireDrop)
        {
            Regex ownCredit = WholeWords([feed.OwnCredit!]);
            kept = [.. kept.Where(i => !this.IsWireCopy(i, ownCredit))];
        }

        return (items.Count, kept);
    }

    /// <summary>
    /// Keeps the items that are not repeated, not older than the feed's age limit, not held and, for a scheduled programme, not aired.
    /// </summary>
    /// <param name="feed">The feed of the items.</param>
    /// <param name="items">The items.</param>
    /// <param name="held">The ids of the items that other programmes hold.</param>
    /// <param name="development">Whether the items are for a development run, which leaves out no aired item.</param>
    /// <param name="now">The time of the age check.</param>
    /// <returns>The usable items.</returns>
    public IReadOnlyList<FeedItem> KeepUsable(FeedDefinition feed, IReadOnlyList<FeedItem> items, IReadOnlySet<string> held, bool development, DateTimeOffset now)
    {
        IReadOnlySet<string> aired = development ? FrozenSet<string>.Empty : asRun.AiredItemIds();
        DateTimeOffset oldest = now - feed.MaxItemAge!.Value;
        return [.. items.DistinctBy(i => i.ItemId, StringComparer.Ordinal)
            .Where(i => EffectiveTime.Of(i.PublishedAt, i.FetchedAt) >= oldest && !held.Contains(i.ItemId) && !aired.Contains(i.ItemId))];
    }

    /// <summary>A case-insensitive pattern that matches any of the phrases as whole words.</summary>
    private static Regex WholeWords(IEnumerable<string> phrases) =>
        new(@"(?<![\p{L}\p{N}])(?:" + string.Join('|', phrases.Select(Regex.Escape)) + @")(?![\p{L}\p{N}])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The text before the first dash form, or null when the text has none.</summary>
    private static string? Dateline(string text)
    {
        int end = s_datelineEnds.Select(d => text.IndexOf(d, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        return end >= 0 ? text[..end] : null;
    }

    /// <summary>
    /// Wire copy: a lead dateline that names a wire service or holds a bracketed credit that is not the feed's own, or a
    /// title whose dateline or bracketed credit names a wire service.
    /// </summary>
    private bool IsWireCopy(FeedItem item, Regex ownCredit)
    {
        if (Dateline(item.Lead) is { } leadDateline
            && (this._wire.IsMatch(leadDateline) || s_bracketed.Matches(leadDateline).Any(m => !ownCredit.IsMatch(m.Groups[1].Value))))
        {
            return true;
        }

        return (Dateline(item.Title) is { } titleDateline && this._wire.IsMatch(titleDateline))
            || s_bracketed.Matches(item.Title).Any(m => this._wire.IsMatch(m.Groups[1].Value));
    }
}
