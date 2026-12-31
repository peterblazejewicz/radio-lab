// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The news executor: writer, gate, then <c>speak</c> and download per item, under
/// <c>Programme:NewsBudget</c>. After the English items come those from Japanese, each from two translations and their gate, while the
/// bulletin has room; none of them airs without an English item. It ends with exactly one <see cref="SegmentResult"/>, ready or omitted
/// with the reason of the failure, or at once with <c>not_planned</c> for a block without news; only a cancelled run token propagates.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="resumed">Whether the run continues or replaces an interrupted one: the writer host may then answer an item from its record.</param>
/// <param name="writer">The client of the writer agent.</param>
/// <param name="readiness">The readiness wait of the writer.</param>
/// <param name="gateData">The data of the two gates, each of which is built for the feed of its items.</param>
/// <param name="gateLog">The gate result log.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="lastGood">The last-good-bulletin store, which keeps the ready bulletin of a scheduled run.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="feeds">The feed list: the feed of the selected items gives the gate, the attribution and the stored source name.</param>
/// <param name="time">The clock of the news budget and the time stamps.</param>
/// <param name="logger">The logger.</param>
internal sealed class NewsExecutor(
    string id,
    bool resumed,
    WriterClient writer,
    WriterReadiness readiness,
    GateData gateData,
    GateResultLog gateLog,
    SpeechClient speech,
    AudioDownloader downloader,
    NewsroomStatus newsroom,
    PhraseIndex phrases,
    LastGoodBulletinStore lastGood,
    IOptions<ProgrammeSettings> programme,
    IOptions<FeedListSettings> feeds,
    TimeProvider time,
    ILogger<NewsExecutor> logger) : Executor<SelectedItems, SegmentResult>(id)
{
    /// <summary>The most news items in a bulletin (policy value).</summary>
    public const int MaxItems = 5;

    /// <summary>The bulletin length that the summed seconds and gaps stay under (policy value).</summary>
    public static readonly TimeSpan BulletinLimit = TimeSpan.FromSeconds(60);

    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly IReadOnlyList<FeedDefinition> _feeds = feeds.Value.Feeds;

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SelectedItems message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using Bulletin bulletin = new();
        try
        {
            bulletin.Window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            if (!bulletin.Window.Block.News)
            {
                return Omitted(SegmentReason.NotPlanned);
            }

            using CancellationTokenSource budget = new(this._programme.NewsBudget, time);
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            SegmentReason? reason;
            try
            {
                reason = await this.BuildAsync(message, bulletin, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested)
            {
                // The news-budget token is checked first: an OperationCanceledException after it expired is budget expiry.
                logger.LogWarning("{Key} ended with {Items} item(s) done.", ProgrammeSettings.NewsBudgetKey, bulletin.Items);
                reason = bulletin.Items > 0 ? null : SegmentReason.BudgetExhausted;
            }

            if (reason != SegmentReason.BudgetExhausted)
            {
                bulletin.Work?.Add(bulletin.Items);
                bulletin.Work?.Done();
            }

            return reason is { } failed
                ? Omitted(failed)
                : await this.ReadyAsync(bulletin, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("News executor failed ({Failure}).", ex.GetType().Name);
            return Omitted(SegmentReason.ExecutorFailed);
        }
    }

    private static SegmentResult Omitted(SegmentReason reason) => new(SegmentKind.News, SegmentStatus.Omitted, reason, []);

    private async Task<SegmentReason?> BuildAsync(SelectedItems selected, Bulletin bulletin, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = selected.Items;
        PrepareProgramme window = bulletin.Window!;
        if (!window.SpeechReady)
        {
            return SegmentReason.SpeechUnavailable;
        }

        bool writerReady = false;
        try
        {
            writerReady = await readiness.WaitReadyAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!writerReady && items.Count > 0)
            {
                // No call is made then, also when the budget or a cancel cuts the wait, so no call reports the failure.
                newsroom.For(window.ProgrammeId).Fail(PersonaId.NewsWriting);
            }
        }

        if (!writerReady)
        {
            return SegmentReason.WriterUnavailable;
        }

        if (items.Count == 0)
        {
            return SegmentReason.NoItems;
        }

        bulletin.Work = newsroom.For(window.ProgrammeId).Begin(PersonaId.Bulletin);

        // The selected items come from one feed; its gate forbids that feed's own source name and host.
        FeedDefinition feed = this._feeds.Single(f => f.Role == FeedRole.News && f.Id == selected.FeedId);
        RestatementGate gate = new(gateData, feed.SourceName, feed.Url.Host);
        bulletin.Feed = feed;
        foreach (FeedItem item in items)
        {
            if (await this.WriteAsync(item, gate, window.ProgrammeId, cancellationToken).ConfigureAwait(false) is not { } text)
            {
                continue;
            }

            if (bulletin.Entries.Count == 0 && !await this.RenderContinuityAsync(bulletin, cancellationToken).ConfigureAwait(false))
            {
                return SegmentReason.ContinuityFailed;
            }

            if (await this.RenderItemAsync(item, text, window.ProgrammeId, cancellationToken).ConfigureAwait(false) is { } entry && !this.TryAdd(bulletin, item, text, entry))
            {
                break;
            }
        }

        if (bulletin.Items == 0)
        {
            return SegmentReason.AllItemsDropped;
        }

        if (!bulletin.Full)
        {
            await this.AddFromJapaneseAsync(selected.FromJapanese, bulletin, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Adds the items from Japanese after the English ones; their attribution goes in together with the first of them. Only the end of the
    /// news budget or of the run leaves this part with an exception: any other fault ends the part, and the bulletin airs as it is.
    /// </summary>
    private async Task AddFromJapaneseAsync(IReadOnlyList<FeedItem> items, Bulletin bulletin, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        try
        {
            FeedDefinition feed = this._feeds.Single(f => f.Role == FeedRole.NewsJapanese);
            TranslationGate gate = new(gateData);
            string programmeId = bulletin.Window!.ProgrammeId;
            SegmentEntry? attribution = null;
            foreach (FeedItem item in items)
            {
                if (await this.TranslateAsync(item, gate, programmeId, cancellationToken).ConfigureAwait(false) is not { } text)
                {
                    continue;
                }

                attribution ??= await this.RenderLineAsync(EntryKind.Attribution, DateLine.JapaneseAttribution(feed.SourceName), programmeId, cancellationToken).ConfigureAwait(false);
                if (attribution is null)
                {
                    return;
                }

                if (await this.RenderItemAsync(item, text, programmeId, cancellationToken).ConfigureAwait(false) is not { } entry)
                {
                    continue;
                }

                SegmentEntry[] entries = bulletin.Entries.Contains(attribution) ? [entry] : [attribution, entry];
                if (!this.TryAdd(bulletin, item, text, entries))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Items from Japanese ended ({Failure}).", ex.GetType().Name);
        }
    }

    /// <summary>Renders the text of an item.</summary>
    /// <returns>The entry; null when the item is dropped.</returns>
    private async Task<SegmentEntry?> RenderItemAsync(FeedItem item, string text, string programmeId, CancellationToken cancellationToken)
    {
        PhraseEntry? audio = await SpeechRendering.RenderAsync(speech, downloader, newsroom.For(programmeId), text, cancellationToken).ConfigureAwait(false);
        if (audio is null)
        {
            logger.LogWarning("Item {ItemId} dropped: speak or download failed.", item.ItemId);
            return null;
        }

        return new SegmentEntry(EntryKind.NewsItem, audio.Id, audio.Seconds, text, item.SourceName, [item.ItemId]);
    }

    /// <summary>Adds the entries of an item unless the bulletin would then reach its length limit.</summary>
    /// <returns>True while the bulletin takes a further item.</returns>
    private bool TryAdd(Bulletin bulletin, FeedItem item, string text, params SegmentEntry[] entries)
    {
        TimeSpan gap = this._programme.EntryGap;
        if (entries.Aggregate(bulletin.Length(gap), (sum, e) => sum + Length(e, gap)) >= BulletinLimit)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Item {ItemId} discarded: the bulletin would reach {Limit} s.", item.ItemId, BulletinLimit.TotalSeconds);
            }

            bulletin.Full = true;
            return false;
        }

        bulletin.Entries.AddRange(entries);
        bulletin.Texts.Add(text);
        bulletin.Full = bulletin.Items == MaxItems;
        return !bulletin.Full;
    }

    private async Task<string?> WriteAsync(FeedItem item, RestatementGate gate, string programmeId, CancellationToken cancellationToken)
    {
        WriterCallResult written = await writer.WriteAsync(item.ItemId, item.Title, resumed, newsroom.For(programmeId), cancellationToken).ConfigureAwait(false);
        if (written.Text is not { } text)
        {
            logger.LogWarning("Item {ItemId} dropped: writer error {Error}.", item.ItemId, written.Failure);
            return null;
        }

        // The host stamps the item id; the gate's only source text is the title.
        Brief brief = new(item.ItemId, text);
        GateCheck check = gate.Check(brief, [item.Title]);
        await this.RecordAsync(check, item, programmeId, cancellationToken).ConfigureAwait(false);
        return check.Verdict == GateVerdict.Drop ? null : brief.Text;
    }

    /// <summary>Asks for the two translations of a headline and lets the gate choose.</summary>
    /// <returns>The chosen text; null when the item is dropped.</returns>
    private async Task<string?> TranslateAsync(FeedItem item, TranslationGate gate, string programmeId, CancellationToken cancellationToken)
    {
        TranslationCallResult translated = await writer.TranslateAsync(item.ItemId, item.Title, resumed, newsroom.For(programmeId), cancellationToken).ConfigureAwait(false);
        if (translated is not { First: { } first, Second: { } second })
        {
            logger.LogWarning("Item {ItemId} dropped: writer error {Error}.", item.ItemId, translated.Failure);
            return null;
        }

        using PersonaWork work = newsroom.For(programmeId).Begin(PersonaId.TranslationCheck);
        (string? text, GateCheck check) = gate.Choose(item.ItemId, item.Title, first, second);
        await this.RecordAsync(check, item, programmeId, cancellationToken).ConfigureAwait(false);
        work.Add(text is null ? 0 : 1);
        work.Done();
        return text;
    }

    /// <summary>Appends the row of a gate check and logs a drop.</summary>
    private async Task RecordAsync(GateCheck check, FeedItem item, string programmeId, CancellationToken cancellationToken)
    {
        await gateLog.AppendAsync(check.ToResult(programmeId, item.FeedId, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        if (check.Verdict == GateVerdict.Drop && logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Item {ItemId} dropped by the gate: rule {Rule}.", item.ItemId, check.Rule);
        }
    }

    private async Task<bool> RenderContinuityAsync(Bulletin bulletin, CancellationToken cancellationToken)
    {
        (EntryKind Kind, string Text)[] lines =
        [
            (EntryKind.DateLine, DateLine.For(bulletin.Window!.StartAt, this._programme.TimeZone)),
            (EntryKind.Attribution, DateLine.Attribution(bulletin.Feed!.SourceName)),
        ];
        foreach ((EntryKind kind, string text) in lines)
        {
            if (await this.RenderLineAsync(kind, text, bulletin.Window.ProgrammeId, cancellationToken).ConfigureAwait(false) is not { } entry)
            {
                return false;
            }

            bulletin.Entries.Add(entry);
        }

        return true;
    }

    /// <summary>Renders a continuity line and puts it into the phrase index. The line airs also when the index cannot be written.</summary>
    /// <returns>The entry; null when the line could not be rendered.</returns>
    private async Task<SegmentEntry?> RenderLineAsync(EntryKind kind, string text, string programmeId, CancellationToken cancellationToken)
    {
        PhraseEntry? audio = await SpeechRendering.RenderAsync(speech, downloader, newsroom.For(programmeId), text, cancellationToken).ConfigureAwait(false);
        if (audio is null)
        {
            logger.LogWarning("Continuity line {Kind} could not be rendered.", kind);
            return null;
        }

        try
        {
            await phrases.UpdateAsync(text, audio.Id, audio.Seconds, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The recording is valid; the index is only the store for a time when speech is down.
            logger.LogWarning("Phrase index not updated ({Failure}); the rendered entry is kept.", ex.GetType().Name);
        }

        return new SegmentEntry(kind, audio.Id, audio.Seconds, text, null, []);
    }

    private async Task<SegmentResult> ReadyAsync(Bulletin bulletin, CancellationToken cancellationToken)
    {
        PrepareProgramme window = bulletin.Window!;
        SegmentResult ready = new(SegmentKind.News, SegmentStatus.Ready, null, [.. bulletin.Entries]);

        // Only a scheduled run stores the last good bulletin; a development run never does.
        if (ProgrammeIds.IsDevelopment(window.ProgrammeId))
        {
            return ready;
        }

        try
        {
            await lastGood.WriteAsync(
                new LastGoodBulletin(
                    time.GetUtcNow(),
                    window.ProgrammeId,
                    bulletin.Entries[0].DisplayText,
                    bulletin.Feed!.SourceName,
                    [.. bulletin.Texts],
                    [.. bulletin.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds)],
                    [.. bulletin.Entries]),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The ready bulletin still airs; only the fallback copy for a later day is lost.
            logger.LogError("Last good bulletin not stored ({Failure}).", ex.GetType().Name);
        }

        return ready;
    }

    private static TimeSpan Length(SegmentEntry entry, TimeSpan gap) => TimeSpan.FromSeconds(entry.Seconds) + gap;

    /// <summary>The bulletin being built: entries in order and the item texts.</summary>
    private sealed class Bulletin : IDisposable
    {
        /// <summary>
        /// The piece of work, open from the first story on. It is ended with the count of the items that go on, also when there is none; an
        /// exception, or the time limit without an item, leaves it to the disposal, which makes it a failure.
        /// </summary>
        public PersonaWork? Work { get; set; }

        public PrepareProgramme? Window { get; set; }

        public FeedDefinition? Feed { get; set; }

        public List<SegmentEntry> Entries { get; } = [];

        public List<string> Texts { get; } = [];

        public int Items => this.Texts.Count;

        /// <summary>Whether the bulletin takes no further item, by number or by length.</summary>
        public bool Full { get; set; }

        public TimeSpan Length(TimeSpan gap) => this.Entries.Aggregate(TimeSpan.Zero, (sum, e) => sum + NewsExecutor.Length(e, gap));

        public void Dispose() => this.Work?.Dispose();
    }
}
