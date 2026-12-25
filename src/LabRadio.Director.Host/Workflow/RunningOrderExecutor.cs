// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>RunningOrderExecutor</c>: it keeps the news, pairs and podcast results in workflow state as they arrive, and when all three
/// are there it builds the ident, the news units, the pairs unit, the podcast unit and the sign-off into the running order, under
/// <c>Programme:RunningOrderBudget</c>. A segment summary that cannot be written is logged and the build goes on; every other
/// failure of the build ends as a skipped <see cref="ProgrammeOutcome"/>. Once the run token is cancelled, a failure propagates
/// and no outcome is yielded.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="store">The running-order store.</param>
/// <param name="summaries">The segment summary store.</param>
/// <param name="bulletins">The last good bulletin store: the build time of a news fallback.</param>
/// <param name="director">The director settings: the segment limit of a phrase-index entry.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="playout">The playout settings.</param>
/// <param name="feeds">The feed list: the show title and publisher of the podcast link.</param>
/// <param name="time">The clock of the budget.</param>
/// <param name="logger">The logger.</param>
internal sealed class RunningOrderExecutor(
    string id,
    SpeechClient speech,
    AudioDownloader downloader,
    PhraseIndex phrases,
    RunningOrderStore store,
    SegmentSummaryStore summaries,
    LastGoodBulletinStore bulletins,
    IOptions<DirectorSettings> director,
    IOptions<ProgrammeSettings> programme,
    IOptions<PlayoutSettings> playout,
    IOptions<FeedListSettings> feeds,
    TimeProvider time,
    ILogger<RunningOrderExecutor> logger)
    : StatefulExecutor<Slots, SegmentResult>(id, () => Slots.Empty, new StatefulExecutorOptions { StateKey = SlotsKey }, outputTypes: [typeof(ProgrammeOutcome)])
{
    /// <summary>The station ident.</summary>
    public const string Ident = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";

    /// <summary>The sign-off.</summary>
    public const string SignOff = "This is Lab Radio. That is the end of today's programme.";

    /// <summary>The key of the slots in the executor's private workflow state; fixed, so a rename of the class keeps saved state.</summary>
    public const string SlotsKey = "slots";

    /// <summary>
    /// The number words of the pairs link, for one to five pairs (policy value). The table has one word for each pair count that the
    /// pairs executor can choose, up to <see cref="Pairs.PairSelection.MaxPairs"/>; a larger maximum needs more words here.
    /// </summary>
    private static readonly string[] s_numberWords = ["one", "two", "three", "four", "five"];

    private readonly DirectorSettings _director = director.Value;
    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly PlayoutSettings _playout = playout.Value;
    private readonly FeedListSettings _feeds = feeds.Value;

    /// <inheritdoc/>
    public override async ValueTask HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        Slots slots = await this.ReadStateAsync(context, skipCache: false, cancellationToken).ConfigureAwait(false);
        if (slots.Fill(message) is not { } filled)
        {
            if (Enum.IsDefined(message.Kind))
            {
                logger.LogWarning("A second {Kind} result was ignored.", message.Kind);
            }
            else
            {
                logger.LogWarning("A result of kind {Kind} has no slot; it was ignored.", message.Kind);
            }

            return;
        }

        await this.QueueStateUpdateAsync(filled, context, cancellationToken).ConfigureAwait(false);
        if (filled.IsFull)
        {
            ProgrammeOutcome outcome = await this.BuildAsync(filled.News!, filled.Pairs!, filled.Podcast!, context, cancellationToken).ConfigureAwait(false);
            await context.YieldOutputAsync(outcome, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ProgrammeOutcome> BuildAsync(SegmentResult news, SegmentResult pairs, SegmentResult podcast, IWorkflowContext context, CancellationToken cancellationToken)
    {
        using CancellationTokenSource budget = new(this._programme.RunningOrderBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        PrepareProgramme? window = null;
        try
        {
            window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            // The summary only reports the build, so its fault does not cost the programme; an older one must not stand in for it.
            try
            {
                await this.WriteSummaryAsync(window.ProgrammeId, news, pairs, podcast, linked.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError("Segment summary not written ({Failure}).", ex.GetType().Name);
                this.RemoveSummary(window.ProgrammeId);
            }

            // No content is decided before any ident work, so a missing ident cannot change the reason.
            if (news.Status == SegmentStatus.Omitted && pairs.Status == SegmentStatus.Omitted && podcast.Status == SegmentStatus.Omitted)
            {
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.ContentOmitted);
            }

            PhraseEntry? ident = await this.ContinuityAsync(Ident, window.SpeechReady, linked.Token).ConfigureAwait(false);
            if (ident is null)
            {
                logger.LogWarning("No ident: neither rendered nor in the phrase index.");
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.IdentUnavailable);
            }

            // A segment without entries has no unit, so its link is not rendered.
            int pairCount = pairs.Entries.Count(e => e.Kind == EntryKind.PairJapanese);
            IReadOnlyList<SegmentEntry> pairsUnit = pairCount > 0
                ? await this.WithLinkAsync(PairsLink(pairCount), pairs.Entries, window.SpeechReady, linked.Token).ConfigureAwait(false)
                : pairs.Entries;
            IReadOnlyList<SegmentEntry> podcastUnit = podcast.Entries.Count > 0
                ? await this.WithLinkAsync(this.PodcastLink(), podcast.Entries, window.SpeechReady, linked.Token).ConfigureAwait(false)
                : podcast.Entries;
            PhraseEntry? signOff = await this.ContinuityAsync(SignOff, window.SpeechReady, linked.Token).ConfigureAwait(false);
            if (signOff is null)
            {
                logger.LogWarning("No sign-off: it is left out of the running order.");
            }

            RunningOrder order = new(window.ProgrammeId, window.StartAt, window.HardOutAt, this.Entries(ident, news.Entries, pairsUnit, podcastUnit, signOff));
            await store.WriteAsync(order, linked.Token).ConfigureAwait(false);
            return ProgrammeOutcome.Written(window.ProgrammeId);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Running order failed ({Failure}).", ex.GetType().Name);
            return ProgrammeOutcome.Skipped(window?.ProgrammeId ?? string.Empty, AsRunReason.RunningOrderFailed);
        }
    }

    /// <summary>Writes the segment results of the build; a news fallback carries the build time of the last good bulletin it airs.</summary>
    private async Task WriteSummaryAsync(string programmeId, SegmentResult news, SegmentResult pairs, SegmentResult podcast, CancellationToken cancellationToken)
    {
        DateTimeOffset? builtAt = news.Status == SegmentStatus.Fallback
            ? (await bulletins.ReadAsync(cancellationToken).ConfigureAwait(false))?.BuildTime
            : null;
        SegmentSummaryEntry[] segments =
        [
            new(news.Kind, news.Status, news.Reason, builtAt),
            new(pairs.Kind, pairs.Status, pairs.Reason, null),
            new(podcast.Kind, podcast.Status, podcast.Reason, null),
        ];
        await summaries.WriteAsync(new SegmentSummary(programmeId, segments), cancellationToken).ConfigureAwait(false);
    }

    private void RemoveSummary(string programmeId)
    {
        try
        {
            summaries.Remove(programmeId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Old segment summary not removed ({Failure}).", ex.GetType().Name);
        }
    }

    /// <summary>The pairs link: the count as an English word, the singular form for one pair.</summary>
    internal static string PairsLink(int count) =>
        $"Now, {s_numberWords[count - 1]} {(count == 1 ? "sentence" : "sentences")} in Japanese.";

    /// <summary>The podcast link from the podcast feed's show title and publisher.</summary>
    private string PodcastLink()
    {
        FeedDefinition feed = this._feeds.Feeds.First(f => f.Role == FeedRole.Podcast);
        return PodcastLink(feed.ShowTitle!, feed.Publisher!);
    }

    /// <summary>The wording of the podcast link.</summary>
    internal static string PodcastLink(string showTitle, string publisher) => $"And now, {showTitle}, from {publisher}.";

    /// <summary>The unit's entries with the link first; a link neither rendered nor in the phrase index is left out.</summary>
    private async Task<IReadOnlyList<SegmentEntry>> WithLinkAsync(string text, IReadOnlyList<SegmentEntry> entries, bool speechReady, CancellationToken cancellationToken)
    {
        if (await this.ContinuityAsync(text, speechReady, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            logger.LogWarning("No link \"{Link}\": its unit starts with its content.", text);
            return entries;
        }

        return [new SegmentEntry(EntryKind.Link, link.Id, link.Seconds, text, null, []), .. entries];
    }

    private async Task<PhraseEntry?> ContinuityAsync(string text, bool speechReady, CancellationToken cancellationToken)
    {
        if (speechReady && await this.TryRenderAsync(text, cancellationToken).ConfigureAwait(false) is { } rendered)
        {
            // The WAV is valid; the index is only the fallback store, so a failed update keeps the rendered entry.
            try
            {
                await phrases.UpdateAsync(text, rendered.Id, rendered.Seconds, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Phrase index not updated ({Failure}); the rendered entry is kept.", ex.GetType().Name);
            }

            return rendered;
        }

        // An entry stored before the segment limit was lowered can be longer than the limit, and a damaged entry can be 0 s or
        // less: either counts as absent.
        PhraseEntry? stored = await phrases.LookupAsync(text, cancellationToken).ConfigureAwait(false);
        if (stored is not null && !this._director.AllowsSegment(stored.Seconds))
        {
            logger.LogWarning("Phrase index entry of {Seconds} s is outside (0 s, {Key}]; it counts as absent.", stored.Seconds, DirectorSettings.SegmentLimitKey);
            return null;
        }

        return stored;
    }

    /// <summary>Renders a text; a fault of the call or of the download, director-local I/O included, counts as not rendered.</summary>
    private async Task<PhraseEntry?> TryRenderAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            return await SpeechRendering.RenderAsync(speech, downloader, text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Rendering of \"{Text}\" failed ({Failure}); the phrase index is tried.", text, ex.GetType().Name);
            return null;
        }
    }

    private List<RunningOrderEntry> Entries(PhraseEntry ident, IReadOnlyList<SegmentEntry> news, IReadOnlyList<SegmentEntry> pairs, IReadOnlyList<SegmentEntry> podcast, PhraseEntry? signOff)
    {
        // Unit 0 the ident; then the date line, the attribution and the first item; one unit per further item; one unit for all
        // pairs; one unit for the podcast; the sign-off last.
        List<(int Unit, EntryKind Kind, string AudioKey, double Seconds, string Text, string? Credit, IReadOnlyList<string> RefIds, string? PublisherLink)> rows =
            [(0, EntryKind.Ident, ident.Id, ident.Seconds, Ident, null, [], null)];
        int unit = 0;
        bool sawItem = false;
        foreach (SegmentEntry entry in news)
        {
            if (unit == 0 || (entry.Kind == EntryKind.NewsItem && sawItem))
            {
                unit++;
            }

            sawItem |= entry.Kind == EntryKind.NewsItem;
            rows.Add((unit, entry.Kind, entry.AudioKey, entry.Seconds, entry.DisplayText, entry.Credit, entry.RefIds, entry.PublisherLink));
        }

        foreach (IReadOnlyList<SegmentEntry> segment in new[] { pairs, podcast }.Where(s => s.Count > 0))
        {
            unit++;
            rows.AddRange(segment.Select(e => (unit, e.Kind, e.AudioKey, e.Seconds, e.DisplayText, e.Credit, e.RefIds, e.PublisherLink)));
        }

        if (signOff is not null)
        {
            rows.Add((unit + 1, EntryKind.SignOff, signOff.Id, signOff.Seconds, SignOff, null, [], null));
        }

        // The pair pause between a Japanese sentence and its English one, the entry gap after any other entry, none after the last.
        double gap = this._programme.EntryGap.TotalSeconds;
        double pairPause = this._programme.PairPause.TotalSeconds;
        return
        [
            .. rows.Select((r, index) => new RunningOrderEntry(
                index,
                r.Unit,
                r.Kind,
                r.AudioKey,
                r.Seconds,
                index == rows.Count - 1 ? 0
                    : r.Kind == EntryKind.PairJapanese && rows[index + 1].Kind == EntryKind.PairEnglish ? pairPause : gap,
                r.Kind switch
                {
                    EntryKind.PairJapanese => this._playout.TatoebaGainDb,
                    EntryKind.Episode => this._playout.PodcastGainDb,
                    _ => this._playout.SpeechGainDb,
                },
                r.Text,
                r.Credit,
                r.RefIds,
                r.PublisherLink)),
        ];
    }
}
