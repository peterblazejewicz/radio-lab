// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>Select</c>: writes the programme window to the shared scope, then walks the news feeds in list order and sends the stories
/// that <see cref="StoryChoice"/> chooses from the first feed that has a usable item: one that <see cref="ItemFilter"/> leaves in and no
/// check dropped. The list never holds items of two feeds; no usable feed and every exception send an empty list. When the first news
/// feed is chosen, the headlines of <see cref="JapaneseHeadlines"/> fill the list up, in a list of their own; a failure in this part
/// costs the headlines only. One log line names the chosen feed and the outcome of each feed read. The work of each of the three is reported
/// where it is called, one after the other, so a failure is that of the one whose work it stops. A block without news gets an empty list at
/// once.
/// </summary>
internal sealed class SelectExecutor : Executor<PrepareProgramme, SelectedItems>
{
    private readonly ItemFilter _filter;
    private readonly JapaneseHeadlines _headlines;
    private readonly StoryChoice _choice;
    private readonly FeedDefinition[] _newsFeeds;
    private readonly FeedDefinition? _japaneseFeed;
    private readonly Reservations _reservations;
    private readonly NewsroomStatus _newsroom;
    private readonly TimeProvider _time;
    private readonly ILogger<SelectExecutor> _logger;

    /// <summary>Initializes a new instance of the <see cref="SelectExecutor"/> class.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="filter">Leaves out the items that cannot go into a bulletin.</param>
    /// <param name="headlines">Reads the Japanese headlines.</param>
    /// <param name="choice">Chooses the feed, the stories and their order.</param>
    /// <param name="feeds">The feed list.</param>
    /// <param name="reservations">What the programmes hold: the chosen stories are held from the choice on.</param>
    /// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
    /// <param name="time">The clock of the selection.</param>
    /// <param name="logger">The logger.</param>
    public SelectExecutor(
        string id,
        ItemFilter filter,
        JapaneseHeadlines headlines,
        StoryChoice choice,
        IOptions<FeedListSettings> feeds,
        Reservations reservations,
        NewsroomStatus newsroom,
        TimeProvider time,
        ILogger<SelectExecutor> logger)
        : base(id)
    {
        this._filter = filter;
        this._headlines = headlines;
        this._choice = choice;
        this._newsFeeds = [.. feeds.Value.Feeds.Where(f => f.Role == FeedRole.News)];
        this._japaneseFeed = feeds.Value.Feeds.FirstOrDefault(f => f.Role == FeedRole.NewsJapanese);
        this._reservations = reservations;
        this._newsroom = newsroom;
        this._time = time;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public override async ValueTask<SelectedItems> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await context.QueueStateUpdateAsync(ProgrammeWindow.StateKey, message, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false);
            if (!message.Block.News)
            {
                return new SelectedItems([], null);
            }

            return await this._reservations.ChooseAsync(
                message.Block,
                async (held, own) =>
                {
                    SelectedItems selected = await this.ChooseAsync(message, held.Items, cancellationToken).ConfigureAwait(false);
                    return (own with { Items = [.. selected.Items.Concat(selected.FromJapanese).Select(i => i.ItemId)] }, selected);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select failed ({Failure}); sending an empty list.", ex.GetType().Name);
            return new SelectedItems([], null);
        }
    }

    private static string Outcome(FeedDefinition feed, int stored, int usable) =>
        string.Create(CultureInfo.InvariantCulture, $"{feed.Id}: {stored} stored, {usable} usable");

    /// <summary>Walks the news feeds, adds the headlines and logs the choice.</summary>
    private async Task<SelectedItems> ChooseAsync(PrepareProgramme message, IReadOnlySet<string> held, CancellationToken cancellationToken)
    {
        bool development = ProgrammeIds.IsDevelopment(message.ProgrammeId);
        DateTimeOffset now = this._time.GetUtcNow();
        List<string> outcomes = [];
        SelectedItems selected = new([], null);
        NewsroomReports newsroom = this._newsroom.For(message.ProgrammeId);
        foreach (FeedDefinition feed in this._newsFeeds)
        {
            using PersonaWork checking = newsroom.Begin(PersonaId.StoryChoice);
            string? skipReason = await this._choice.SkipReasonAsync(feed, development, cancellationToken).ConfigureAwait(false);
            checking.Done();
            if (skipReason is not null)
            {
                outcomes.Add($"{feed.Id}: skipped, {skipReason}");
                continue;
            }

            using PersonaWork filtering = newsroom.Begin(PersonaId.ItemFilter);
            (int stored, IReadOnlyList<FeedItem> kept) = await this._filter.ReadNewsAsync(feed, held, development, now, cancellationToken).ConfigureAwait(false);
            filtering.Add(kept.Count);
            filtering.Done();

            using PersonaWork choosing = newsroom.Begin(PersonaId.StoryChoice);
            (selected, int usable) = this._choice.Choose(feed, kept, development);
            choosing.Add(selected.Items.Count);
            choosing.Done();
            outcomes.Add(Outcome(feed, stored, usable));
            if (selected.FeedId is not null)
            {
                break;
            }
        }

        if (this._japaneseFeed is { } japanese && selected.FeedId == this._newsFeeds[0].Id)
        {
            (selected, int stored, int usable) = await this.AddHeadlinesAsync(japanese, selected, held, development, now, newsroom, cancellationToken).ConfigureAwait(false);
            outcomes.Add(Outcome(japanese, stored, usable));
        }

        LogLevel level = selected.FeedId is null ? LogLevel.Warning : LogLevel.Information;
        if (this._logger.IsEnabled(level))
        {
            this._logger.Log(level, "Select chose {FeedId}; {Feeds}.", selected.FeedId ?? "no feed", string.Join("; ", outcomes));
        }

        return selected;
    }

    /// <summary>Adds the headlines of the Japanese feed. A failure adds none, so it never costs the English stories.</summary>
    private async Task<(SelectedItems Selected, int Stored, int Usable)> AddHeadlinesAsync(FeedDefinition japanese, SelectedItems selected, IReadOnlySet<string> held, bool development, DateTimeOffset now, NewsroomReports newsroom, CancellationToken cancellationToken)
    {
        try
        {
            using PersonaWork reading = newsroom.Begin(PersonaId.JapaneseHeadlines);
            (int stored, IReadOnlyList<FeedItem> headlines) = await this._headlines.ReadAsync(japanese.Id, cancellationToken).ConfigureAwait(false);
            reading.Add(headlines.Count);
            reading.Done();

            using PersonaWork filtering = newsroom.Begin(PersonaId.ItemFilter);
            IReadOnlyList<FeedItem> kept = this._filter.KeepUsable(japanese, headlines, held, development, now);
            filtering.Add(kept.Count);
            filtering.Done();

            using PersonaWork choosing = newsroom.Begin(PersonaId.StoryChoice);
            (SelectedItems filled, int usable) = await this._choice.FillUpAsync(selected, kept, development, now, cancellationToken).ConfigureAwait(false);
            choosing.Add(filled.FromJapanese.Count);
            choosing.Done();
            return (filled, stored, usable);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select read no items of {FeedId} ({Failure}).", japanese.Id, ex.GetType().Name);
            return (selected, 0, 0);
        }
    }
}
