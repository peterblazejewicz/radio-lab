// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Speech;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>RunningOrderExecutor</c>: it keeps the news result and the pairs result in workflow state as they arrive, and when both are
/// there it builds the ident, the news units, the pairs unit and the sign-off into the running order, under
/// <c>Programme:RunningOrderBudget</c>. Every failure of the build ends as a skipped <see cref="ProgrammeOutcome"/>.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="phrases">The phrase index.</param>
/// <param name="store">The running-order store.</param>
/// <param name="director">The director settings: the segment limit of a phrase-index entry.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="playout">The playout settings.</param>
/// <param name="time">The clock of the budget.</param>
/// <param name="logger">The logger.</param>
internal sealed class RunningOrderExecutor(
    string id,
    SpeechClient speech,
    AudioDownloader downloader,
    PhraseIndex phrases,
    RunningOrderStore store,
    IOptions<DirectorSettings> director,
    IOptions<ProgrammeSettings> programme,
    IOptions<PlayoutSettings> playout,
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

    private readonly DirectorSettings _director = director.Value;
    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly PlayoutSettings _playout = playout.Value;

    /// <inheritdoc/>
    public override async ValueTask HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        Slots slots = await this.ReadStateAsync(context, skipCache: false, cancellationToken).ConfigureAwait(false);
        if (slots.Fill(message) is not { } filled)
        {
            logger.LogWarning("A second {Kind} result was ignored.", message.Kind);
            return;
        }

        await this.QueueStateUpdateAsync(filled, context, cancellationToken).ConfigureAwait(false);
        if (filled.IsFull)
        {
            ProgrammeOutcome outcome = await this.BuildAsync(filled.News!, filled.Pairs!, context, cancellationToken).ConfigureAwait(false);
            await context.YieldOutputAsync(outcome, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ProgrammeOutcome> BuildAsync(SegmentResult news, SegmentResult pairs, IWorkflowContext context, CancellationToken cancellationToken)
    {
        using CancellationTokenSource budget = new(this._programme.RunningOrderBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        PrepareProgramme? window = null;
        try
        {
            window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");

            // No content is decided before any ident work, so a missing ident cannot change the reason.
            if (news.Status == SegmentStatus.Omitted && pairs.Status == SegmentStatus.Omitted)
            {
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.ContentOmitted);
            }

            PhraseEntry? ident = await this.ContinuityAsync(Ident, window.SpeechReady, linked.Token).ConfigureAwait(false);
            if (ident is null)
            {
                logger.LogWarning("No ident: neither rendered nor in the phrase index.");
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.IdentUnavailable);
            }

            PhraseEntry? signOff = await this.ContinuityAsync(SignOff, window.SpeechReady, linked.Token).ConfigureAwait(false);
            if (signOff is null)
            {
                logger.LogWarning("No sign-off: it is left out of the running order.");
            }

            RunningOrder order = new(window.ProgrammeId, window.StartAt, window.HardOutAt, this.Entries(ident, news.Entries, pairs.Entries, signOff));
            await store.WriteAsync(order, linked.Token).ConfigureAwait(false);
            return ProgrammeOutcome.Written(window.ProgrammeId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !budget.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError("Running order failed ({Failure}).", ex.GetType().Name);
            return ProgrammeOutcome.Skipped(window?.ProgrammeId ?? string.Empty, AsRunReason.RunningOrderFailed);
        }
    }

    private async Task<PhraseEntry?> ContinuityAsync(string text, bool speechReady, CancellationToken cancellationToken)
    {
        if (speechReady && await SpeechRendering.RenderAsync(speech, downloader, text, cancellationToken).ConfigureAwait(false) is { } rendered)
        {
            await phrases.UpdateAsync(text, rendered.Id, rendered.Seconds, cancellationToken).ConfigureAwait(false);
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

    private List<RunningOrderEntry> Entries(PhraseEntry ident, IReadOnlyList<SegmentEntry> news, IReadOnlyList<SegmentEntry> pairs, PhraseEntry? signOff)
    {
        // Unit 0 the ident; then the date line, the attribution and the first item; one unit per further item; one unit for all
        // pairs; the sign-off last.
        List<(int Unit, EntryKind Kind, string AudioKey, double Seconds, string Text, string? Credit, IReadOnlyList<string> RefIds)> rows =
            [(0, EntryKind.Ident, ident.Id, ident.Seconds, Ident, null, [])];
        int unit = 0;
        bool sawItem = false;
        foreach (SegmentEntry entry in news)
        {
            if (unit == 0 || (entry.Kind == EntryKind.NewsItem && sawItem))
            {
                unit++;
            }

            sawItem |= entry.Kind == EntryKind.NewsItem;
            rows.Add((unit, entry.Kind, entry.AudioKey, entry.Seconds, entry.DisplayText, entry.Credit, entry.RefIds));
        }

        if (pairs.Count > 0)
        {
            unit++;
            rows.AddRange(pairs.Select(e => (unit, e.Kind, e.AudioKey, e.Seconds, e.DisplayText, e.Credit, e.RefIds)));
        }

        if (signOff is not null)
        {
            rows.Add((unit + 1, EntryKind.SignOff, signOff.Id, signOff.Seconds, SignOff, null, []));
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
                r.Kind == EntryKind.PairJapanese ? this._playout.TatoebaGainDb : this._playout.SpeechGainDb,
                r.Text,
                r.Credit,
                r.RefIds)),
        ];
    }
}
