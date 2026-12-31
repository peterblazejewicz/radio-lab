// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Stories;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>RunningOrderExecutor</c>: it keeps the news, pairs and podcast results in workflow state as they arrive, and when all three
/// are there it builds the ident, the news units, one unit for each episode of a dated show, which is in the place of the news, the pairs
/// unit, one unit for each other episode, fill until no piece fits and, in the last
/// block of the day, the sign-off into the running order, under <c>Programme:RunningOrderBudget</c>. An ident without a recording is left
/// out, and there is no running order when neither a segment nor fill has anything to air. Once the order is written, what it names takes
/// the place of what the block had claimed. A segment summary that cannot be written and a fault in the fill are logged and the build goes
/// on; every other failure of the build ends as a skipped <see cref="ProgrammeOutcome"/>. Once the run token is cancelled, a failure
/// propagates and no outcome is yielded.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="store">The running-order store.</param>
/// <param name="reservations">What the blocks hold.</param>
/// <param name="summaries">The segment summary store.</param>
/// <param name="bulletins">The last good bulletin store: the build time of a news fallback.</param>
/// <param name="episodes">The episode stores, from which fill is chosen.</param>
/// <param name="stories">The list of the recorded stories, from which fill is chosen.</param>
/// <param name="pool">The pool of the sentence pairs, from which fill is chosen.</param>
/// <param name="asRun">The as-run log, which tells what has aired.</param>
/// <param name="director">The director settings: the segment limit of a phrase-index entry, the lead-in and the play margin.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="playout">The playout settings.</param>
/// <param name="feeds">The feed list: the shows, whose title, publisher, credit, publisher link and gain the unit of an episode gets.</param>
/// <param name="time">The clock of the budget.</param>
/// <param name="logger">The logger.</param>
internal sealed class RunningOrderExecutor(
    string id,
    SpeechClient speech,
    AudioDownloader downloader,
    NewsroomStatus newsroom,
    PhraseIndex phrases,
    RunningOrderStore store,
    Reservations reservations,
    SegmentSummaryStore summaries,
    LastGoodBulletinStore bulletins,
    EpisodeStore episodes,
    StoryStore stories,
    PairPool pool,
    AsRunIndex asRun,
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

    /// <summary>What the page and the display put before the text of an episode that has aired before; it is never spoken.</summary>
    public const string RepeatMark = "Repeat: ";

    /// <summary>The key of the slots in the executor's private workflow state; fixed, so a rename of the class keeps saved state.</summary>
    public const string SlotsKey = "slots";

    /// <summary>
    /// The number words of the pairs link, for one to five pairs (policy value). The table has one word for each pair count that the
    /// pairs executor can choose, up to <see cref="PairSelection.MaxPairs"/>; a larger maximum needs more words here.
    /// </summary>
    private static readonly string[] s_numberWords = ["one", "two", "three", "four", "five"];

    /// <summary>
    /// The most texts that the fill looks for before it takes a piece, sized for a link for each number of pairs and the English of as
    /// many pairs; the links of stories count too. At the end of a block the English of no pair may fit; without a limit the choice would
    /// go through the whole pool.
    /// </summary>
    private const int MaxTextsPerPiece = 2 * PairSelection.MaxPairs;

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
        long startedAt = time.GetTimestamp();
        using CancellationTokenSource budget = new(this._programme.RunningOrderBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        PrepareProgramme? window = null;
        try
        {
            window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false);
            NewsroomReports reports = window is null ? newsroom.NoBlock : newsroom.For(window.ProgrammeId);
            using PersonaWork continuity = reports.Begin(PersonaId.Continuity);
            if (window is null)
            {
                throw new InvalidOperationException("No programme window in workflow state.");
            }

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

            // An ident is made only when something can follow it.
            FillMaterial? material = await this.ReadMaterialAsync(window.Block, linked.Token).ConfigureAwait(false);
            if (news.Status == SegmentStatus.Omitted && pairs.Status == SegmentStatus.Omitted && podcast.Status == SegmentStatus.Omitted
                && (material is null || (material.Pairs.Count == 0 && material.Stories.Count == 0 && material.Shows.All(s => s.Episodes is not { Count: > 0 }))))
            {
                continuity.Done();
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.ContentOmitted);
            }

            PhraseEntry? ident = await this.ContinuityAsync(Ident, window.SpeechReady, reports, linked.Token).ConfigureAwait(false);
            if (ident is null)
            {
                logger.LogWarning("No ident: it is left out of the running order.");
            }

            // A segment without entries has no unit, so its link is not rendered.
            int pairCount = pairs.Entries.Count(e => e.Kind == EntryKind.PairJapanese);
            IReadOnlyList<SegmentEntry> pairsUnit = pairCount > 0
                ? await this.WithLinkAsync(PairsLink(pairCount), pairs.Entries, window.SpeechReady, reports, linked.Token).ConfigureAwait(false)
                : pairs.Entries;
            // After the news, each a unit of its own: the episodes of dated shows, the pairs, then every other episode, with the gain of its show.
            List<(IReadOnlyList<SegmentEntry> Entries, double ShowGainDb)> bulletins = [];
            List<(IReadOnlyList<SegmentEntry> Entries, double ShowGainDb)> episodeUnits = [];
            foreach (SegmentEntry episode in podcast.Entries)
            {
                FeedDefinition? show = this.ShowOf(episode);
                (show is { Kind: ShowKind.Dated } ? bulletins : episodeUnits).Add(await this.EpisodeUnitAsync(episode, show, window.SpeechReady, reports, linked.Token).ConfigureAwait(false));
            }

            PhraseEntry? signOff = null;
            if (window.Block.Last)
            {
                signOff = await this.ContinuityAsync(SignOff, window.SpeechReady, reports, linked.Token).ConfigureAwait(false);
                if (signOff is null)
                {
                    logger.LogWarning("No sign-off: it is left out of the running order.");
                }
            }

            List<RunningOrderEntry> entries = this.Entries(ident, news.Entries, [.. bulletins, (pairsUnit, 0), .. episodeUnits]);
            if (material is not null)
            {
                try
                {
                    await this.AddFillAsync(entries, window, material, signOff, startedAt, reports, linked.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError("Planned fill ended early ({Failure}); the running order has the pieces before it.", ex.GetType().Name);
                }
            }

            if (entries.All(e => e.Kind == EntryKind.Ident))
            {
                continuity.Done();
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.ContentOmitted);
            }

            if (signOff is not null)
            {
                entries.Add(new RunningOrderEntry(entries.Count, entries[^1].Unit + 1, EntryKind.SignOff, signOff.Id, signOff.Seconds, 0, this._playout.GainOf(EntryKind.SignOff, 0), SignOff, null, []));
            }

            // There is no gap after the last entry.
            entries[^1] = entries[^1] with { GapAfter = 0 };
            RunningOrder order = new(window.ProgrammeId, window.StartAt, window.HardOutAt, entries);

            // The budget can have ended in the fill; the planned units are ready all the same.
            await store.WriteAsync(order, cancellationToken).ConfigureAwait(false);
            await reservations.OrderWrittenAsync(order).ConfigureAwait(false);

            // The date line and the attributions came with the news.
            continuity.Add(order.Entries.Count(e => e.Kind is EntryKind.Ident or EntryKind.Link or EntryKind.SignOff));
            continuity.Done();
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

    /// <summary>
    /// The configured show of an episode; an entry without a feed id is of the first dated show. Null when the show is not in the feed
    /// list: the episode then keeps the credit and the publisher link of its entry and has no link.
    /// </summary>
    private FeedDefinition? ShowOf(SegmentEntry episode)
    {
        string? feedId = episode.FeedId ?? this._feeds.UnnamedEpisodeFeedId;
        FeedDefinition? show = this._feeds.Feeds.FirstOrDefault(f => f.Role == FeedRole.Podcast && f.Id == feedId);
        if (show is null)
        {
            logger.LogWarning("Show {FeedId} is not configured: its episode airs without a link.", episode.FeedId);
        }

        return show;
    }

    /// <summary>
    /// The unit of one episode: its link, then the episode with the credit and the publisher link of its show; with it, the gain of the
    /// show. Without a configured show it is the episode alone.
    /// </summary>
    private async Task<(IReadOnlyList<SegmentEntry> Entries, double ShowGainDb)> EpisodeUnitAsync(SegmentEntry episode, FeedDefinition? show, bool speechReady, NewsroomReports reports, CancellationToken cancellationToken)
    {
        if (show is null)
        {
            return ([episode], 0);
        }

        SegmentEntry credited = episode with { Credit = show.Credit, PublisherLink = show.PublisherLink!.OriginalString };
        return (await this.WithLinkAsync(PodcastLink(show.ShowTitle!, show.Publisher!), [credited], speechReady, reports, cancellationToken).ConfigureAwait(false), show.Gain ?? 0);
    }

    /// <summary>The wording of the podcast link.</summary>
    internal static string PodcastLink(string showTitle, string publisher) => $"And now, {showTitle}, from {publisher}.";

    /// <summary>The wording of the announcement of a story, with its English title.</summary>
    internal static string StoryLink(string titleEn) => $"And now, {titleEn}, a story in Japanese.";

    /// <summary>The unit's entries with the link first; a link neither rendered nor in the phrase index is left out.</summary>
    private async Task<IReadOnlyList<SegmentEntry>> WithLinkAsync(string text, IReadOnlyList<SegmentEntry> entries, bool speechReady, NewsroomReports reports, CancellationToken cancellationToken)
    {
        if (await this.ContinuityAsync(text, speechReady, reports, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            logger.LogWarning("No link \"{Link}\": its unit starts with its content.", text);
            return entries;
        }

        return [new SegmentEntry(EntryKind.Link, link.Id, link.Seconds, text, null, []), .. entries];
    }

    private async Task<PhraseEntry?> ContinuityAsync(string text, bool speechReady, NewsroomReports reports, CancellationToken cancellationToken)
    {
        if (speechReady && await this.TryRenderAsync(text, reports, cancellationToken).ConfigureAwait(false) is { } rendered)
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
    private async Task<PhraseEntry?> TryRenderAsync(string text, NewsroomReports reports, CancellationToken cancellationToken)
    {
        try
        {
            return await SpeechRendering.RenderAsync(speech, downloader, reports, text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Rendering of \"{Text}\" failed ({Failure}); the phrase index is tried.", text, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Reads what fill is chosen from. A fault is logged and leaves the block without fill.</summary>
    private async Task<FillMaterial?> ReadMaterialAsync(Block block, CancellationToken cancellationToken)
    {
        try
        {
            return await FillMaterial.ReadAsync(block.Id, this._feeds, episodes, stories, pool, asRun, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("No planned fill ({Failure}).", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Adds fill after the planned entries, piece after piece, until no piece fits. The plan has a clock of its own, which starts at the
    /// planned start and passes each unit. The block claims a piece before the next one is chosen. The lock of the claims covers the choice
    /// alone: only after it an episode file is checked and the speech host is asked for what has no recording, and the piece is then chosen
    /// once more with what came of that. A fault leaves the pieces that were added before it.
    /// </summary>
    /// <param name="entries">The planned entries, which get those of the fill; each unit ends with a gap, because something follows it.</param>
    /// <param name="window">The programme window.</param>
    /// <param name="material">What fill is chosen from.</param>
    /// <param name="signOff">The recording of the sign-off; null for none.</param>
    /// <param name="startedAt">The timestamp of the start of the step.</param>
    /// <param name="reports">The reports of the work for the block.</param>
    /// <param name="cancellationToken">The token of the step.</param>
    private async Task AddFillAsync(List<RunningOrderEntry> entries, PrepareProgramme window, FillMaterial material, PhraseEntry? signOff, long startedAt, NewsroomReports reports, CancellationToken cancellationToken)
    {
        // What was looked for: null when there is none. The sign-off is known also when the phrase index could not take it.
        Dictionary<string, PhraseEntry?> recordings = new(StringComparer.Ordinal) { [SignOff] = signOff };
        List<string> missing = [];
        int texts = 0;

        // The episode files that were checked; the choice takes any other one as undamaged.
        Dictionary<string, bool> files = new(StringComparer.Ordinal);
        FillChoice choice = new(director, programme, playout, (sha256, _) => Task.FromResult(files.GetValueOrDefault(sha256, true)), FindAsync);
        DateTimeOffset now = window.StartAt;
        bool leadInDue = true;
        foreach (IGrouping<int, RunningOrderEntry> unit in entries.GroupBy(e => e.Unit))
        {
            Pass([.. unit]);
        }

        while (true)
        {
            missing.Clear();
            FillGap gap = new(window.Block, window.HardOutAt - now, leadInDue, IsLate: false, HasIdentPlayed: true);
            IReadOnlyList<RunningOrderEntry>? piece = await reservations.ChooseAsync(window.Block, (held, own) => ClaimAsync(gap, held, own), cancellationToken).ConfigureAwait(false);
            if (piece is null)
            {
                return;
            }

            if (!await ChangesAsync(piece).ConfigureAwait(false))
            {
                int index = entries.Count;
                int unit = index == 0 ? 1 : entries[^1].Unit + 1;
                entries.AddRange(piece.Select(e => e with { Index = index + e.Index, Unit = unit }));
                FillChoice.ReportSupply(piece, reports);
                Pass(piece);
                texts = 0;
            }
        }

        void Pass(IReadOnlyList<RunningOrderEntry> unit) =>
            (now, leadInDue) = UnitFit.After(now, window.HardOutAt, unit, leadInDue, this._director.LeadIn, this._director.Margin, this._playout.IdleGapLimit);

        async Task<(Choices Own, IReadOnlyList<RunningOrderEntry>? Piece)> ClaimAsync(FillGap gap, HeldChoices held, Choices own)
        {
            // What the choice file of this block names is no start to come for the block itself.
            BlockEpisodes[] day = [.. held.Day.Select(b => b.Block.Id == window.Block.Id ? b with { Held = [], Planned = [] } : b)];
            IReadOnlyList<RunningOrderEntry>? piece = await choice.ChooseAsync(gap, material, held with { Day = day }, NamedBy(own, entries), cancellationToken).ConfigureAwait(false);
            return (NamedBy(own, [.. entries, .. piece ?? []]), piece);
        }

        async Task<PhraseEntry?> FindAsync(string text, CancellationToken token)
        {
            if (!recordings.TryGetValue(text, out PhraseEntry? recording) && texts < MaxTextsPerPiece)
            {
                texts++;
                recording = recordings[text] = await this.ContinuityAsync(text, speechReady: false, reports, token).ConfigureAwait(false);
                if (recording is null && window.SpeechReady)
                {
                    missing.Add(text);
                }
            }

            return recording;
        }

        // Checks the episode file of a piece and asks for the recordings that it lacks: true when the choice can now give another piece.
        async Task<bool> ChangesAsync(IReadOnlyList<RunningOrderEntry> piece)
        {
            bool changed = false;
            if (piece.FirstOrDefault(e => e.Kind == EntryKind.Episode)?.AudioKey is { } sha256 && !files.ContainsKey(sha256))
            {
                files[sha256] = await episodes.IsIntactAsync(sha256, reports, cancellationToken).ConfigureAwait(false);
                if (!files[sha256])
                {
                    logger.LogWarning("Episode file {Sha256} is missing or damaged; it is no fill.", sha256);
                    changed = true;
                }
            }

            foreach (string text in missing)
            {
                recordings[text] = await this.RenderFillAsync(text, startedAt, reports, cancellationToken).ConfigureAwait(false);
                changed |= recordings[text] is not null;
            }

            return changed;
        }
    }

    /// <summary>
    /// Renders a text of the fill. The speech host has the first half of the budget of the step for that; a call that is open or waits for
    /// its turn at the half is given up, so that the rest of the budget is left for fill made of recordings.
    /// </summary>
    private async Task<PhraseEntry?> RenderFillAsync(string text, long startedAt, NewsroomReports reports, CancellationToken cancellationToken)
    {
        TimeSpan left = (this._programme.RunningOrderBudget / 2) - time.GetElapsedTime(startedAt);
        if (left <= TimeSpan.Zero)
        {
            return null;
        }

        using CancellationTokenSource limit = new(left, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await this.ContinuityAsync(text, speechReady: true, reports, linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Half of {Key} has passed ({Failure}); the rest of the fill is made of recordings.", ProgrammeSettings.RunningOrderBudgetKey, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>What a block holds with the pairs, the episodes and the stories that some entries name, in the place of those that it held.</summary>
    internal static Choices NamedBy(Choices own, IReadOnlyList<RunningOrderEntry> entries) => own with
    {
        Pairs = [.. entries.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds)],
        Episodes = [.. entries.Where(e => e.Kind == EntryKind.Episode).SelectMany(e => e.RefIds, (e, episodeId) => new ChosenEpisode(e.FeedId!, episodeId))],
        Stories = [.. entries.Where(e => e.Kind == EntryKind.Story).SelectMany(e => e.RefIds)],
    };

    /// <summary>The planned entries without the sign-off. The last one has a gap too, because fill or the sign-off can follow it.</summary>
    private List<RunningOrderEntry> Entries(PhraseEntry? ident, IReadOnlyList<SegmentEntry> news, IReadOnlyList<(IReadOnlyList<SegmentEntry> Entries, double ShowGainDb)> units)
    {
        // Unit 0 is that of the ident, also when it is missing; then the date line, the attribution and the first item; one unit per further
        // item; one unit for the attribution of the items from Japanese and all of them; then the other units as they are given.
        List<(int Unit, EntryKind Kind, string AudioKey, double Seconds, string Text, string? Credit, IReadOnlyList<string> RefIds, string? PublisherLink, string? FeedId, bool Replay, double ShowGainDb)> rows =
            ident is null ? [] : [(0, EntryKind.Ident, ident.Id, ident.Seconds, Ident, null, [], null, null, false, 0)];
        int unit = 0;
        bool sawItem = false;
        bool fromJapanese = false;
        foreach (SegmentEntry entry in news)
        {
            // Only the items from Japanese have an attribution after an item.
            bool secondAttribution = entry.Kind == EntryKind.Attribution && sawItem;
            if (unit == 0 || secondAttribution || (entry.Kind == EntryKind.NewsItem && sawItem && !fromJapanese))
            {
                unit++;
            }

            fromJapanese |= secondAttribution;
            sawItem |= entry.Kind == EntryKind.NewsItem;
            rows.Add((unit, entry.Kind, entry.AudioKey, entry.Seconds, entry.DisplayText, entry.Credit, entry.RefIds, entry.PublisherLink, entry.FeedId, entry.Replay, 0));
        }

        foreach ((IReadOnlyList<SegmentEntry> segment, double showGainDb) in units.Where(u => u.Entries.Count > 0))
        {
            unit++;
            rows.AddRange(segment.Select(e => (unit, e.Kind, e.AudioKey, e.Seconds, e.DisplayText, e.Credit, e.RefIds, e.PublisherLink, e.FeedId, e.Replay, showGainDb)));
        }

        return
        [
            .. rows.Select((r, index) => new RunningOrderEntry(
                index,
                r.Unit,
                r.Kind,
                r.AudioKey,
                r.Seconds,
                (index == rows.Count - 1 ? this._programme.EntryGap : this._programme.GapBetween(r.Kind, rows[index + 1].Kind)).TotalSeconds,
                this._playout.GainOf(r.Kind, r.ShowGainDb),
                r.Text,
                r.Credit,
                r.RefIds,
                r.PublisherLink,
                r.FeedId,
                r.Replay)),
        ];
    }
}
