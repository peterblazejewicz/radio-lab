// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Workflow;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// Chooses the source of a bulletin, its stories and their order: whether a news feed may be used, its newest usable items, at most
/// <see cref="MaxItems"/>, and the Japanese headlines that fill the places left and are no story of the bulletin. An item whose text a check
/// dropped in any run is not chosen again, because the same check would drop the same text; one that a failure or a time limit lost may be.
/// </summary>
/// <param name="store">The item store (the titles of the stories that aired).</param>
/// <param name="asRun">The index of the as-run log (the played and the aired set).</param>
/// <param name="gateResults">The index of the check results (the dropped set).</param>
/// <param name="fetchState">The fetch state of the feed hosts (the stop reason).</param>
/// <param name="gateData">The names and numbers that find the same story.</param>
/// <param name="feeds">The feed list.</param>
internal sealed class StoryChoice(ItemStore store, AsRunIndex asRun, GateResultIndex gateResults, FetchStateStore fetchState, GateData gateData, IOptions<FeedListSettings> feeds)
{
    /// <summary>The most items sent to the news executor (policy value).</summary>
    public const int MaxItems = 8;

    /// <summary>How long an aired English item keeps a Japanese headline with the same number or name out (policy value).</summary>
    private static readonly TimeSpan s_sameStoryWindow = TimeSpan.FromHours(48);

    /// <summary>The kinds of place that an English title often leaves out after the name, in the normal form of the words.</summary>
    private static readonly string[][] s_placeKinds =
    [
        ["prefecture"], ["city"], ["region"], ["metropolitan", "area"], ["peninsula"], ["island"], ["islands"], ["mountains"],
        ["ocean"], ["sea"], ["strait"], ["trough"], ["canal"], ["expressway"], ["airport"], ["nuclear", "power", "plant"],
    ];

    /// <summary>Why a news feed may not be used: its enabled flag is off, in a scheduled programme only, or its source is stopped.</summary>
    /// <param name="feed">The news feed.</param>
    /// <param name="development">Whether the choice is for a development run, which may use a feed whose flag is off.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The reason; null when the feed may be used.</returns>
    public async Task<string?> SkipReasonAsync(FeedDefinition feed, bool development, CancellationToken cancellationToken)
    {
        if (feed.Enabled == false && !development)
        {
            return "disabled";
        }

        FetchState? state = await fetchState.ReadAsync(feed.Url.Host, cancellationToken).ConfigureAwait(false);
        return state?.StopReason is { } stopReason ? $"stopped {stopReason}" : null;
    }

    /// <summary>Chooses the stories from the usable items of one news feed.</summary>
    /// <param name="feed">The news feed.</param>
    /// <param name="items">Its items that can go into a bulletin.</param>
    /// <param name="development">Whether the choice is for a development run, in which the items that no run has played go first.</param>
    /// <returns>The stories in order, with no feed when it has no usable item; and the number of items that no check dropped, with a place or without.</returns>
    public (SelectedItems Selected, int Usable) Choose(FeedDefinition feed, IReadOnlyList<FeedItem> items, bool development)
    {
        IReadOnlyList<FeedItem> usable = this.NotDropped(items);
        return (new SelectedItems([.. this.InOrder(usable, development).Take(MaxItems)], usable.Count > 0 ? feed.Id : null), usable.Count);
    }

    /// <summary>
    /// Fills the places left with the headlines that no check dropped and that are no chosen story and no story that aired in the last 48 hours.
    /// </summary>
    /// <param name="selected">The chosen stories.</param>
    /// <param name="headlines">The usable Japanese headlines.</param>
    /// <param name="development">Whether the choice is for a development run, in which the headlines that no run has played go first.</param>
    /// <param name="now">The end of the 48 hours.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The stories with the headlines, and the number of headlines that can get a place, with one or without.</returns>
    public async Task<(SelectedItems Selected, int Usable)> FillUpAsync(SelectedItems selected, IReadOnlyList<FeedItem> headlines, bool development, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IReadOnlySet<string> aired = asRun.AiredItemIdsWithin(now, s_sameStoryWindow);
        List<string> titles = [.. selected.Items.Select(i => i.Title)];
        foreach (FeedDefinition feed in feeds.Value.Feeds.Where(f => f.Role == FeedRole.News))
        {
            titles.AddRange((await store.LatestItemsAsync(feed.Id, cancellationToken).ConfigureAwait(false)).Where(i => aired.Contains(i.ItemId)).Select(i => i.Title));
        }

        List<FeedItem> usable = [.. this.NotDropped(headlines).Where(i => !this.MayBeSameStory(i.Title, titles))];
        return (selected with { FromJapanese = [.. this.InOrder(usable, development).Take(MaxItems - selected.Items.Count)] }, usable.Count);
    }

    private static bool IsSameName(IReadOnlyList<WordPart> name, IReadOnlyList<WordPart> form) => name.Select(p => p.Form).SequenceEqual(form.Select(p => p.Form), StringComparer.Ordinal);

    private IReadOnlyList<FeedItem> NotDropped(IReadOnlyList<FeedItem> items)
    {
        IReadOnlySet<string> dropped = gateResults.DroppedItemIds();
        return [.. items.Where(i => !dropped.Contains(i.ItemId))];
    }

    /// <summary>The newest first; in a development run the items that no run has played, then the others, the newest first in each part.</summary>
    private IEnumerable<FeedItem> InOrder(IEnumerable<FeedItem> items, bool development)
    {
        IReadOnlySet<string> playedBefore = development ? asRun.PlayedItemIds() : FrozenSet<string>.Empty;
        return items.OrderBy(i => playedBefore.Contains(i.ItemId)).ThenByDescending(i => EffectiveTime.Of(i.PublishedAt, i.FetchedAt));
    }

    /// <summary>Whether a headline has a number, a clock time or a name of the name table, in any form of the alias table and also without the kind of place at its end, that an English title has too.</summary>
    private bool MayBeSameStory(string headline, IReadOnlyList<string> englishTitles)
    {
        HashSet<(NumberKind, decimal)> numbers = [.. gateData.Translation.Numbers.Extract(headline).Select(v => (v.Kind, v.Value))];
        List<IReadOnlyList<WordPart>> names = [.. gateData.Translation.Names.Find(headline).Select(r => TextNormaliser.Parts(r.English))];
        names.AddRange([.. from name in names
                           from kind in s_placeKinds
                           where name.Count > kind.Length && name.TakeLast(kind.Length).Select(p => p.Form).SequenceEqual(kind)
                           select name.SkipLast(kind.Length).ToList()]);
        names.AddRange([.. gateData.AliasRows.Where(row => row.Any(form => names.Any(n => IsSameName(n, form)))).SelectMany(row => row)]);
        return englishTitles.Any(title =>
            NumberRule.Extract(title).Any(v => !v.Exempt && numbers.Contains((v.Kind, v.Value)))
            || names.Any(name => NameRule.ContainsRun(TextNormaliser.Parts(title), name)));
    }
}
