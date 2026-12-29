// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>Select</c>: writes the programme window to the shared scope, then walks the news feeds in list order and sends the usable
/// items of the first feed that has one: stored items that are not repeated, not older than that feed's <c>MaxItemAge</c>, not
/// aired and, with its wire drop on, the feed's own, newest first, at most <see cref="MaxItems"/>. A feed whose source is stopped
/// is skipped, and so is a feed whose enabled flag is off in a scheduled programme. The list never holds items of two feeds; no
/// usable feed and every exception send an empty list. When the first news feed is chosen, the items of the feed of Japanese headlines
/// fill the list up to <see cref="MaxItems"/>, in a list of their own. One log line names the chosen feed and the outcome of each feed read.
/// </summary>
internal sealed class SelectExecutor : Executor<PrepareProgramme, SelectedItems>
{
    /// <summary>The most items sent to the news executor (policy value).</summary>
    public const int MaxItems = 8;

    /// <summary>How long an aired English item keeps a Japanese headline with the same number or name out (policy value).</summary>
    private static readonly TimeSpan s_sameStoryWindow = TimeSpan.FromHours(48);

    /// <summary>The dash forms that end a dateline: <c>--</c>, em dash, en dash and a spaced hyphen.</summary>
    private static readonly string[] s_datelineEnds = ["--", "—", "–", " - "];

    private static readonly Regex s_bracketed = new(@"\(([^()]*)\)", RegexOptions.CultureInvariant);

    /// <summary>The section code in the link of an item of the Japanese feed.</summary>
    private static readonly Regex s_section = new("/k00/00m/([0-9]{3})/", RegexOptions.CultureInvariant);

    /// <summary>The kinds of place that an English title often leaves out after the name, in the normal form of the words.</summary>
    private static readonly string[][] s_placeKinds =
    [
        ["prefecture"], ["city"], ["region"], ["metropolitan", "area"], ["peninsula"], ["island"], ["islands"], ["mountains"],
        ["ocean"], ["sea"], ["strait"], ["trough"], ["canal"], ["expressway"], ["airport"], ["nuclear", "power", "plant"],
    ];

    private readonly ItemStore _store;
    private readonly Regex _wire;
    private readonly GateData _gateData;
    private readonly (FeedDefinition Feed, Regex OwnCredit)[] _newsFeeds;
    private readonly FeedDefinition? _japaneseFeed;
    private readonly AsRunReader _asRun;
    private readonly FetchStateStore _fetchState;
    private readonly TimeProvider _time;
    private readonly ILogger<SelectExecutor> _logger;

    /// <summary>Initializes a new instance of the <see cref="SelectExecutor"/> class.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="store">The item store.</param>
    /// <param name="wireCredits">The wire list.</param>
    /// <param name="gateData">The allowed sections, and the names and numbers that find the same story.</param>
    /// <param name="asRun">The as-run reader (the aired set).</param>
    /// <param name="fetchState">The fetch state of the feed hosts (the stop reason).</param>
    /// <param name="feeds">The feed list.</param>
    /// <param name="time">The clock of the age check.</param>
    /// <param name="logger">The logger.</param>
    public SelectExecutor(
        string id,
        ItemStore store,
        WireCredits wireCredits,
        GateData gateData,
        AsRunReader asRun,
        FetchStateStore fetchState,
        IOptions<FeedListSettings> feeds,
        TimeProvider time,
        ILogger<SelectExecutor> logger)
        : base(id)
    {
        this._store = store;
        this._wire = WholeWords(wireCredits.Credits);
        this._gateData = gateData;
        this._newsFeeds = [.. feeds.Value.Feeds
            .Where(f => f.Role == FeedRole.News)
            .Select(f => (f, WholeWords(f.OwnCredit is { } ownCredit ? [ownCredit] : [])))];
        this._japaneseFeed = feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.NewsJapanese);
        this._asRun = asRun;
        this._fetchState = fetchState;
        this._time = time;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public override async ValueTask<SelectedItems> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await context.QueueStateUpdateAsync(ProgrammeWindow.StateKey, message, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false);
            // A scheduled programme drops the aired items (what scheduled programmes played). A development run drops none: it
            // puts the items that no run has played first and re-airs the others after them. The set is a filter in the one
            // case and a sort key in the other; in a scheduled run no kept item is in it, so the sort keeps the order.
            bool development = ProgrammeIds.IsDevelopment(message.ProgrammeId);
            IReadOnlySet<string> playedBefore = development ? this._asRun.PlayedItemIds() : this._asRun.AiredItemIds();
            IReadOnlySet<string> dropped = development ? FrozenSet<string>.Empty : playedBefore;
            DateTimeOffset now = this._time.GetUtcNow();
            List<string> outcomes = [];
            SelectedItems selected = new([], null);
            foreach ((FeedDefinition feed, Regex ownCredit) in this._newsFeeds)
            {
                // The enabled flag bars the fallback feed from scheduled programmes only; a development run may use it.
                if (feed.Enabled == false && !development)
                {
                    outcomes.Add($"{feed.Id}: skipped, disabled");
                    continue;
                }

                FetchState? state = await this._fetchState.ReadAsync(feed.Url.Host, cancellationToken).ConfigureAwait(false);
                if (state?.StopReason is { } stopReason)
                {
                    outcomes.Add($"{feed.Id}: skipped, stopped {stopReason}");
                    continue;
                }

                IReadOnlyList<FeedItem> items = await this._store.LatestItemsAsync(feed.Id, cancellationToken).ConfigureAwait(false);
                List<FeedItem> kept = [.. Usable(items, feed, now, dropped).Where(i => !(feed.WireDrop && this.IsWireCopy(i, ownCredit)))];
                outcomes.Add(Outcome(feed, items, kept));
                if (kept.Count > 0)
                {
                    selected = new([.. InOrder(kept, playedBefore).Take(MaxItems)], feed.Id);
                    break;
                }
            }

            if (this._japaneseFeed is { } japanese && selected.FeedId == this._newsFeeds[0].Feed.Id)
            {
                (IReadOnlyList<FeedItem> items, List<FeedItem> kept) = await this.ReadJapaneseAsync(japanese, selected.Items, now, dropped, cancellationToken).ConfigureAwait(false);
                outcomes.Add(Outcome(japanese, items, kept));
                selected = selected with { FromJapanese = [.. InOrder(kept, playedBefore).Take(MaxItems - selected.Items.Count)] };
            }

            LogLevel level = selected.FeedId is null ? LogLevel.Warning : LogLevel.Information;
            if (this._logger.IsEnabled(level))
            {
                this._logger.Log(level, "Select chose {FeedId}; {Feeds}.", selected.FeedId ?? "no feed", string.Join("; ", outcomes));
            }

            return selected;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select failed ({Failure}); sending an empty list.", ex.GetType().Name);
            return new SelectedItems([], null);
        }
    }

    /// <summary>A case-insensitive pattern that matches any of the phrases as whole words.</summary>
    private static Regex WholeWords(IEnumerable<string> phrases) =>
        new(@"(?<![\p{L}\p{N}])(?:" + string.Join('|', phrases.Select(Regex.Escape)) + @")(?![\p{L}\p{N}])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static bool IsSameName(IReadOnlyList<WordPart> name, IReadOnlyList<WordPart> form) => name.Select(p => p.Form).SequenceEqual(form.Select(p => p.Form), StringComparer.Ordinal);

    /// <summary>The items that are not repeated, not older than the feed's age limit and not in the dropped set.</summary>
    private static IEnumerable<FeedItem> Usable(IEnumerable<FeedItem> items, FeedDefinition feed, DateTimeOffset now, IReadOnlySet<string> dropped)
    {
        DateTimeOffset oldest = now - feed.MaxItemAge!.Value;
        return items.DistinctBy(i => i.ItemId, StringComparer.Ordinal)
            .Where(i => EffectiveTime.Of(i.PublishedAt, i.FetchedAt) >= oldest && !dropped.Contains(i.ItemId));
    }

    /// <summary>The items that no run has played, then the others; the newest first in each part.</summary>
    private static IEnumerable<FeedItem> InOrder(IEnumerable<FeedItem> items, IReadOnlySet<string> playedBefore) =>
        items.OrderBy(i => playedBefore.Contains(i.ItemId)).ThenByDescending(i => EffectiveTime.Of(i.PublishedAt, i.FetchedAt));

    private static string Outcome(FeedDefinition feed, IReadOnlyList<FeedItem> items, List<FeedItem> kept) =>
        string.Create(CultureInfo.InvariantCulture, $"{feed.Id}: {items.Count} stored, {kept.Count} usable");

    /// <summary>The text before the first dash form, or null when the text has none.</summary>
    private static string? Dateline(string text)
    {
        int end = s_datelineEnds.Select(d => text.IndexOf(d, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        return end >= 0 ? text[..end] : null;
    }

    /// <summary>
    /// Reads the stored items of the Japanese feed, and those of them that are usable, of an allowed section and no story of the bulletin
    /// or of the last 48 hours. A failure gives no items, so it never costs the English ones.
    /// </summary>
    private async Task<(IReadOnlyList<FeedItem> Items, List<FeedItem> Kept)> ReadJapaneseAsync(FeedDefinition japanese, IReadOnlyList<FeedItem> english, DateTimeOffset now, IReadOnlySet<string> dropped, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<FeedItem> items = await this._store.LatestItemsAsync(japanese.Id, cancellationToken).ConfigureAwait(false);
            IReadOnlySet<string> aired = this._asRun.AiredItemIdsWithin(now, s_sameStoryWindow);
            List<string> titles = [.. english.Select(i => i.Title)];
            foreach ((FeedDefinition feed, _) in this._newsFeeds)
            {
                titles.AddRange((await this._store.LatestItemsAsync(feed.Id, cancellationToken).ConfigureAwait(false)).Where(i => aired.Contains(i.ItemId)).Select(i => i.Title));
            }

            return (items, [.. Usable(items, japanese, now, dropped).Where(i => this.IsAllowedSection(i) && !this.MayBeSameStory(i.Title, titles))]);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select read no items of {FeedId} ({Failure}).", japanese.Id, ex.GetType().Name);
            return ([], []);
        }
    }

    /// <summary>Whether the link of an item has the code of an allowed section; the feed marks no wire copy, so only checked sections are used.</summary>
    private bool IsAllowedSection(FeedItem item) =>
        s_section.Match(item.Url) is { Success: true } match && this._gateData.Translation.Sections.Contains(match.Groups[1].Value);

    /// <summary>Whether a headline has a number, a clock time or a name of the name table, in any form of the alias table and also without the kind of place at its end, that an English title has too.</summary>
    private bool MayBeSameStory(string headline, IReadOnlyList<string> englishTitles)
    {
        HashSet<(NumberKind, decimal)> numbers = [.. this._gateData.Translation.Numbers.Extract(headline).Select(v => (v.Kind, v.Value))];
        List<IReadOnlyList<WordPart>> names = [.. this._gateData.Translation.Names.Find(headline).Select(r => TextNormaliser.Parts(r.English))];
        names.AddRange([.. from name in names
                           from kind in s_placeKinds
                           where name.Count > kind.Length && name.TakeLast(kind.Length).Select(p => p.Form).SequenceEqual(kind)
                           select name.SkipLast(kind.Length).ToList()]);
        names.AddRange([.. this._gateData.AliasRows.Where(row => row.Any(form => names.Any(n => IsSameName(n, form)))).SelectMany(row => row)]);
        return englishTitles.Any(title =>
            NumberRule.Extract(title).Any(v => !v.Exempt && numbers.Contains((v.Kind, v.Value)))
            || names.Any(name => NameRule.ContainsRun(TextNormaliser.Parts(title), name)));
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
