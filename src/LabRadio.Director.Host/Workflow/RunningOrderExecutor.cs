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
/// <c>RunningOrderExecutor</c>: ident, news units and sign-off into the running order, under
/// <c>Programme:RunningOrderBudget</c>. Every failure ends as a skipped <see cref="ProgrammeOutcome"/>.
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
    ILogger<RunningOrderExecutor> logger) : Executor<SegmentResult, ProgrammeOutcome>(id)
{
    /// <summary>The station ident.</summary>
    public const string Ident = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";

    /// <summary>The sign-off.</summary>
    public const string SignOff = "This is Lab Radio. That is the end of today's programme.";

    private readonly DirectorSettings _director = director.Value;
    private readonly ProgrammeSettings _programme = programme.Value;
    private readonly PlayoutSettings _playout = playout.Value;

    /// <inheritdoc/>
    public override async ValueTask<ProgrammeOutcome> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource budget = new(this._programme.RunningOrderBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        PrepareProgramme? window = null;
        try
        {
            window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");

            // Omitted news is decided before any ident work, so a missing ident cannot change the reason.
            if (message.Status == SegmentStatus.Omitted)
            {
                return ProgrammeOutcome.Skipped(window.ProgrammeId, AsRunReason.NewsOmitted);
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

            RunningOrder order = new(window.ProgrammeId, window.StartAt, window.HardOutAt, this.Entries(ident, message.Entries, signOff));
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
        if (stored is not null && !(stored.Seconds > 0 && stored.Seconds <= this._director.SegmentLimit.TotalSeconds))
        {
            logger.LogWarning("Phrase index entry of {Seconds} s is 0 s or less or above {Key}; it counts as absent.", stored.Seconds, DirectorSettings.SegmentLimitKey);
            return null;
        }

        return stored;
    }

    private List<RunningOrderEntry> Entries(PhraseEntry ident, IReadOnlyList<SegmentEntry> news, PhraseEntry? signOff)
    {
        // Unit 0 the ident; unit 1 the date line, the attribution and the first item; one unit per further item; the sign-off last.
        List<(int Unit, EntryKind Kind, string AudioKey, double Seconds, string Text, string? Credit, IReadOnlyList<string> RefIds)> rows =
            [(0, EntryKind.Ident, ident.Id, ident.Seconds, Ident, null, [])];
        int unit = 1;
        bool firstItem = true;
        foreach (SegmentEntry entry in news)
        {
            if (entry.Kind == EntryKind.NewsItem && !firstItem)
            {
                unit++;
            }

            firstItem &= entry.Kind != EntryKind.NewsItem;
            rows.Add((unit, entry.Kind, entry.AudioKey, entry.Seconds, entry.DisplayText, entry.Credit, entry.RefIds));
        }

        if (signOff is not null)
        {
            rows.Add((unit + 1, EntryKind.SignOff, signOff.Id, signOff.Seconds, SignOff, null, []));
        }

        double gap = this._programme.EntryGap.TotalSeconds;
        return
        [
            .. rows.Select((r, index) => new RunningOrderEntry(
                index,
                r.Unit,
                r.Kind,
                r.AudioKey,
                r.Seconds,
                index == rows.Count - 1 ? 0 : gap,
                this._playout.SpeechGainDb,
                r.Text,
                r.Credit,
                r.RefIds)),
        ];
    }
}
