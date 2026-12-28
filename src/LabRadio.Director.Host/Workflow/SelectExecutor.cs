// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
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
/// usable feed and every exception send an empty list. One log line names the chosen feed and the outcome of each feed read.
/// </summary>
internal sealed class SelectExecutor : Executor<PrepareProgramme, SelectedItems>
{
    /// <summary>The most items sent to the news executor (policy value).</summary>
    public const int MaxItems = 8;

    /// <summary>The dash forms that end a dateline: <c>--</c>, em dash, en dash and a spaced hyphen.</summary>
    private static readonly string[] s_datelineEnds = ["--", "—", "–", " - "];

    private static readonly Regex s_bracketed = new(@"\(([^()]*)\)", RegexOptions.CultureInvariant);

    private readonly ItemStore _store;
    private readonly Regex _wire;
    private readonly (FeedDefinition Feed, Regex OwnCredit)[] _newsFeeds;
    private readonly AsRunReader _asRun;
    private readonly FetchStateStore _fetchState;
    private readonly TimeProvider _time;
    private readonly ILogger<SelectExecutor> _logger;

    /// <summary>Initializes a new instance of the <see cref="SelectExecutor"/> class.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="store">The item store.</param>
    /// <param name="wireCredits">The wire list.</param>
    /// <param name="asRun">The as-run reader (the aired set).</param>
    /// <param name="fetchState">The fetch state of the feed hosts (the stop reason).</param>
    /// <param name="feeds">The feed list.</param>
    /// <param name="time">The clock of the age check.</param>
    /// <param name="logger">The logger.</param>
    public SelectExecutor(
        string id,
        ItemStore store,
        WireCredits wireCredits,
        AsRunReader asRun,
        FetchStateStore fetchState,
        IOptions<FeedListSettings> feeds,
        TimeProvider time,
        ILogger<SelectExecutor> logger)
        : base(id)
    {
        this._store = store;
        this._wire = WholeWords(wireCredits.Credits);
        this._newsFeeds = [.. feeds.Value.Feeds
            .Where(f => f.Role == FeedRole.News)
            .Select(f => (f, WholeWords(f.OwnCredit is { } ownCredit ? [ownCredit] : [])))];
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
                DateTimeOffset oldest = now - feed.MaxItemAge!.Value;
                HashSet<string> seen = new(StringComparer.Ordinal);
                List<FeedItem> kept = [.. items.Where(i =>
                    seen.Add(i.ItemId)
                    && EffectiveTime.Of(i.PublishedAt, i.FetchedAt) >= oldest
                    && (development || !playedBefore.Contains(i.ItemId))
                    && !(feed.WireDrop && this.IsWireCopy(i, ownCredit)))];
                outcomes.Add(string.Create(CultureInfo.InvariantCulture, $"{feed.Id}: {items.Count} stored, {kept.Count} usable"));
                if (kept.Count > 0)
                {
                    selected = new([.. kept.OrderBy(i => playedBefore.Contains(i.ItemId)).ThenByDescending(i => EffectiveTime.Of(i.PublishedAt, i.FetchedAt)).Take(MaxItems)], feed.Id);
                    break;
                }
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
