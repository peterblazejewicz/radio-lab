// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The news executor: writer, reasoning check, gate, then <c>speak</c> and download per item, under
/// <c>Programme:NewsBudget</c>. It ends with exactly one <see cref="SegmentResult"/>; only a cancelled run token propagates.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="resumed">Whether the run continues or replaces an interrupted one: the writer then answers a recorded request from the corpus.</param>
/// <param name="writer">The writer agent.</param>
/// <param name="prompt">The frozen prompt.</param>
/// <param name="health">The model server health wait.</param>
/// <param name="gateData">The stop list and the alias table of the restatement gate, which is built for the chosen feed.</param>
/// <param name="gateLog">The gate result log.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="lastGood">The last-good-bulletin store and the one fallback function.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="feeds">The feed list: the feed of the selected items gives the gate, the attribution and the stored source name.</param>
/// <param name="writerSettings">The writer settings: the health wait runs in <c>live</c> mode only.</param>
/// <param name="time">The clock of the news budget and the time stamps.</param>
/// <param name="logger">The logger.</param>
internal sealed class NewsExecutor(
    string id,
    bool resumed,
    WriterAgent writer,
    WriterPrompt prompt,
    ModelServerHealth health,
    GateData gateData,
    GateResultLog gateLog,
    SpeechClient speech,
    AudioDownloader downloader,
    PhraseIndex phrases,
    LastGoodBulletinStore lastGood,
    IOptions<ProgrammeSettings> programme,
    IOptions<FeedListSettings> feeds,
    IOptions<WriterSettings> writerSettings,
    TimeProvider time,
    ILogger<NewsExecutor> logger) : Executor<SelectedItems, SegmentResult>(id)
{
    /// <summary>The most news items in a bulletin (policy value).</summary>
    public const int MaxItems = 5;

    /// <summary>The bulletin length that the summed seconds and gaps stay under (policy value).</summary>
    public static readonly TimeSpan BulletinLimit = TimeSpan.FromSeconds(60);

    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly WriterSettings _writer = writerSettings.Value;
    private readonly IReadOnlyList<FeedDefinition> _feeds = feeds.Value.Feeds;

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SelectedItems message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource budget = new(this._programme.NewsBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        Bulletin bulletin = new();
        try
        {
            SegmentReason? reason;
            try
            {
                bulletin.Window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("No programme window in workflow state.");
                reason = await this.BuildAsync(message, bulletin, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested)
            {
                // The news-budget token is checked first: an OperationCanceledException after it expired is budget expiry.
                logger.LogWarning("{Key} ended with {Items} item(s) done.", ProgrammeSettings.NewsBudgetKey, bulletin.Items);
                reason = bulletin.Items > 0 ? null : SegmentReason.BudgetExhausted;
            }

            return reason is { } failed
                ? await this.FallbackAsync(failed, cancellationToken).ConfigureAwait(false)
                : await this.ReadyAsync(bulletin, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("News executor failed ({Failure}).", ex.GetType().Name);
            return await this.FallbackAsync(SegmentReason.ExecutorFailed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The fallback path: every fresh-news failure goes through the one last-good-bulletin function.</summary>
    private async Task<SegmentResult> FallbackAsync(SegmentReason reason, CancellationToken cancellationToken)
    {
        SegmentResult result = await lastGood.ResolveAsync(reason, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Fresh news failed ({Reason}); news is {Status}.", reason, result.Status);
        }

        return result;
    }

    private async Task<SegmentReason?> BuildAsync(SelectedItems selected, Bulletin bulletin, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = selected.Items;
        PrepareProgramme window = bulletin.Window!;
        if (!window.SpeechReady)
        {
            return SegmentReason.SpeechUnavailable;
        }

        // Replay mode has no model server to wait for.
        if (this._writer.Mode != WriterSettings.ReplayMode && !await health.WaitHealthyAsync(cancellationToken).ConfigureAwait(false))
        {
            return SegmentReason.WriterUnavailable;
        }

        if (items.Count == 0)
        {
            return SegmentReason.NoItems;
        }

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

            PhraseEntry? audio = await SpeechRendering.RenderAsync(speech, downloader, text, cancellationToken).ConfigureAwait(false);
            if (audio is null)
            {
                logger.LogWarning("Item {ItemId} dropped: speak or download failed.", item.ItemId);
                continue;
            }

            SegmentEntry entry = new(EntryKind.NewsItem, audio.Id, audio.Seconds, text, item.SourceName, [item.ItemId]);
            if (bulletin.Length(this._programme.EntryGap) + Length(entry, this._programme.EntryGap) >= BulletinLimit)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Item {ItemId} discarded: the bulletin would reach {Limit} s.", item.ItemId, BulletinLimit.TotalSeconds);
                }

                break;
            }

            bulletin.Add(entry, text);
            if (bulletin.Items == MaxItems)
            {
                break;
            }
        }

        return bulletin.Items > 0 ? null : SegmentReason.AllItemsDropped;
    }

    private async Task<string?> WriteAsync(FeedItem item, RestatementGate gate, string programmeId, CancellationToken cancellationToken)
    {
        WriterReply reply;
        try
        {
            reply = await writer.WriteAsync(WriterInput.Build(item, prompt), resumed, cancellationToken).ConfigureAwait(false);
        }
        catch (ReplayMissException)
        {
            // A replay miss is a writer error; it never falls back to a live call.
            reply = WriterReply.Failed(WriterError.ReplayMiss);
        }

        if (reply.Status != WriterReplyStatus.Ok)
        {
            logger.LogWarning("Item {ItemId} dropped: writer error {Error}.", item.ItemId, reply.Error);
            return null;
        }

        // The host stamps the item id; the gate's only source text is the title.
        Brief brief = new(item.ItemId, reply.Text ?? string.Empty);
        GateCheck check = gate.Check(brief, [item.Title]);
        await gateLog.AppendAsync(check.ToResult(programmeId, item.FeedId, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        if (check.Verdict == GateVerdict.Drop)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Item {ItemId} dropped by the gate: rule {Rule}.", item.ItemId, check.Rule);
            }

            return null;
        }

        return brief.Text;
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
            PhraseEntry? audio = await SpeechRendering.RenderAsync(speech, downloader, text, cancellationToken).ConfigureAwait(false);
            if (audio is null)
            {
                logger.LogWarning("Continuity line {Kind} could not be rendered.", kind);
                return false;
            }

            await phrases.UpdateAsync(text, audio.Id, audio.Seconds, cancellationToken).ConfigureAwait(false);
            bulletin.Entries.Add(new SegmentEntry(kind, audio.Id, audio.Seconds, text, null, []));
        }

        return true;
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
    private sealed class Bulletin
    {
        public PrepareProgramme? Window { get; set; }

        public FeedDefinition? Feed { get; set; }

        public List<SegmentEntry> Entries { get; } = [];

        public List<string> Texts { get; } = [];

        public int Items => this.Texts.Count;

        public void Add(SegmentEntry entry, string text)
        {
            this.Entries.Add(entry);
            this.Texts.Add(text);
        }

        public TimeSpan Length(TimeSpan gap) => this.Entries.Aggregate(TimeSpan.Zero, (sum, e) => sum + NewsExecutor.Length(e, gap));
    }
}
