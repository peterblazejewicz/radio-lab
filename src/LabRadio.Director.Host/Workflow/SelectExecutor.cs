// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>Select</c>: writes the programme window to the shared scope, then walks the news feeds in list order and sends the stories
/// that <see cref="StoryChoice"/> chooses from the usable items of the first feed that has one. <see cref="ItemFilter"/> decides which
/// items are usable. The list never holds items of two feeds; no usable feed and every exception send an empty list. When the first news
/// feed is chosen, the headlines of <see cref="JapaneseHeadlines"/> fill the list up, in a list of their own; a failure in this part
/// costs the headlines only. One log line names the chosen feed and the outcome of each feed read.
/// </summary>
internal sealed class SelectExecutor : Executor<PrepareProgramme, SelectedItems>
{
    private readonly ItemFilter _filter;
    private readonly JapaneseHeadlines _headlines;
    private readonly StoryChoice _choice;
    private readonly FeedDefinition[] _newsFeeds;
    private readonly FeedDefinition? _japaneseFeed;
    private readonly TimeProvider _time;
    private readonly ILogger<SelectExecutor> _logger;

    /// <summary>Initializes a new instance of the <see cref="SelectExecutor"/> class.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="filter">Leaves out the items that cannot go into a bulletin.</param>
    /// <param name="headlines">Reads the Japanese headlines.</param>
    /// <param name="choice">Chooses the feed, the stories and their order.</param>
    /// <param name="feeds">The feed list.</param>
    /// <param name="time">The clock of the selection.</param>
    /// <param name="logger">The logger.</param>
    public SelectExecutor(
        string id,
        ItemFilter filter,
        JapaneseHeadlines headlines,
        StoryChoice choice,
        IOptions<FeedListSettings> feeds,
        TimeProvider time,
        ILogger<SelectExecutor> logger)
        : base(id)
    {
        this._filter = filter;
        this._headlines = headlines;
        this._choice = choice;
        this._newsFeeds = [.. feeds.Value.Feeds.Where(f => f.Role == FeedRole.News)];
        this._japaneseFeed = feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.NewsJapanese);
        this._time = time;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public override async ValueTask<SelectedItems> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await context.QueueStateUpdateAsync(ProgrammeWindow.StateKey, message, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false);
            bool development = ProgrammeIds.IsDevelopment(message.ProgrammeId);
            DateTimeOffset now = this._time.GetUtcNow();
            List<string> outcomes = [];
            SelectedItems selected = new([], null);
            foreach (FeedDefinition feed in this._newsFeeds)
            {
                if (await this._choice.SkipReasonAsync(feed, development, cancellationToken).ConfigureAwait(false) is { } reason)
                {
                    outcomes.Add($"{feed.Id}: skipped, {reason}");
                    continue;
                }

                (int stored, IReadOnlyList<FeedItem> kept) = await this._filter.ReadNewsAsync(feed, development, now, cancellationToken).ConfigureAwait(false);
                outcomes.Add(Outcome(feed, stored, kept.Count));
                selected = this._choice.Choose(feed, kept, development);
                if (selected.FeedId is not null)
                {
                    break;
                }
            }

            if (this._japaneseFeed is { } japanese && selected.FeedId == this._newsFeeds[0].Id)
            {
                (selected, int stored, int usable) = await this.AddHeadlinesAsync(japanese, selected, development, now, cancellationToken).ConfigureAwait(false);
                outcomes.Add(Outcome(japanese, stored, usable));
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

    private static string Outcome(FeedDefinition feed, int stored, int usable) =>
        string.Create(CultureInfo.InvariantCulture, $"{feed.Id}: {stored} stored, {usable} usable");

    /// <summary>Adds the headlines of the Japanese feed. A failure adds none, so it never costs the English stories.</summary>
    private async Task<(SelectedItems Selected, int Stored, int Usable)> AddHeadlinesAsync(FeedDefinition japanese, SelectedItems selected, bool development, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            (int stored, IReadOnlyList<FeedItem> headlines) = await this._headlines.ReadAsync(japanese.Id, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<FeedItem> kept = this._filter.KeepUsable(japanese, headlines, development, now);
            (SelectedItems filled, int usable) = await this._choice.FillUpAsync(selected, kept, development, now, cancellationToken).ConfigureAwait(false);
            return (filled, stored, usable);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select read no items of {FeedId} ({Failure}).", japanese.Id, ex.GetType().Name);
            return (selected, 0, 0);
        }
    }
}
