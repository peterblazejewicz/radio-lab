// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Speech;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The pairs executor: it reads the pool, chooses the pairs of the programme and renders each English sentence, under
/// <c>Programme:PairsBudget</c>. The news result only starts it, whatever its status. It ends with exactly one
/// <see cref="SegmentResult"/>, at once with <c>not_planned</c> for a block without pairs; only a cancelled run token propagates. The
/// Japanese text is never sent to the speech agent.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="pool">The pair pool.</param>
/// <param name="asRun">The index of the as-run log: the airing count of each pair.</param>
/// <param name="reservations">What the programmes hold: the chosen pairs are held from the choice on.</param>
/// <param name="speech">The speech client.</param>
/// <param name="downloader">The audio downloader.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="time">The clock of the pairs budget.</param>
/// <param name="logger">The logger.</param>
internal sealed class PairsExecutor(
    string id,
    PairPool pool,
    AsRunIndex asRun,
    Reservations reservations,
    SpeechClient speech,
    AudioDownloader downloader,
    NewsroomStatus newsroom,
    IOptions<ProgrammeSettings> programme,
    TimeProvider time,
    ILogger<PairsExecutor> logger) : Executor<SegmentResult, SegmentResult>(id)
{
    /// <summary>The start of the log line that names the chosen pairs.</summary>
    internal const string ChosenLogPrefix = "Pairs chosen";

    private readonly ProgrammeSettings _programme = programme.Value;

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource budget = new(this._programme.PairsBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        IReadOnlyList<PairRecord>? chosen = null;
        SegmentResult result;
        try
        {
            // Read before any awaited call: executors of one superstep share a state store without a lock.
            PrepareProgramme window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            if (!window.Block.Pairs)
            {
                return Omitted(SegmentReason.NotPlanned);
            }

            NewsroomReports reports = newsroom.For(window.ProgrammeId);
            using PersonaWork choice = reports.Begin(PersonaId.Recordings);
            PoolRead read = pool.Read();
            if (read.Status != PoolStatus.Readable)
            {
                if (read.Status == PoolStatus.Missing)
                {
                    // There is nothing to choose from; every other status is that of a pool that cannot be read.
                    choice.Done();
                }

                result = Omitted(SegmentReason.PoolUnavailable);
            }
            else if (read.Candidates.Count == 0)
            {
                if (read.WithoutClip == 0)
                {
                    // The pool has no pair for the level; pairs whose clips are all lost are a failure.
                    choice.Done();
                }

                result = Omitted(SegmentReason.NoCandidates);
            }
            else
            {
                chosen = await this.ChooseAsync(window.Block, read.Candidates, linked.Token).ConfigureAwait(false);
                choice.Add(chosen.Count);
                choice.Done();
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation(ChosenLogPrefix + " from {Count} candidate(s): {PairIds}.", read.Candidates.Count, string.Join(", ", chosen.Select(p => PairRecord.RefId(p.PairId))));
                }

                result = chosen.Count == 0 ? Omitted(SegmentReason.NoCandidates)
                    : window.SpeechReady ? await this.RenderAsync(chosen, reports, linked.Token).ConfigureAwait(false)
                    : JapaneseOnly(chosen, SegmentReason.SpeechUnavailable);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            logger.LogWarning("{Key} expired.", ProgrammeSettings.PairsBudgetKey);
            result = chosen is null ? Omitted(SegmentReason.BudgetExhausted) : JapaneseOnly(chosen, SegmentReason.BudgetExhausted);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Pairs executor failed ({Failure}).", ex.GetType().Name);
            result = chosen is null ? Omitted(SegmentReason.ExecutorFailed) : JapaneseOnly(chosen, SegmentReason.ExecutorFailed);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Pairs segment {Status} ({Reason}).", result.Status, result.Reason?.ToString() ?? "none");
        }

        return result;
    }

    private static SegmentResult Omitted(SegmentReason reason) => new(SegmentKind.Pairs, SegmentStatus.Omitted, reason, []);

    private static SegmentResult JapaneseOnly(IReadOnlyList<PairRecord> chosen, SegmentReason reason) =>
        new(SegmentKind.Pairs, SegmentStatus.Fallback, reason, [.. chosen.Select(Japanese)]);

    /// <summary>The entry of the Japanese clip of a pair.</summary>
    internal static SegmentEntry Japanese(PairRecord pair) => new(EntryKind.PairJapanese, pair.AudioKey, pair.Seconds, pair.Ja, pair.Credit, [PairRecord.RefId(pair.PairId)]);

    /// <summary>The entry of the spoken English sentence of a pair.</summary>
    internal static SegmentEntry English(PairRecord pair, PhraseEntry recording) =>
        new(EntryKind.PairEnglish, recording.Id, recording.Seconds, pair.En, pair.Credit, [PairRecord.RefId(pair.PairId)]);

    /// <summary>Chooses among the candidates that no other programme holds; none is left when the others hold all of them.</summary>
    private Task<IReadOnlyList<PairRecord>> ChooseAsync(Block block, IReadOnlyList<PairRecord> candidates, CancellationToken cancellationToken) =>
        reservations.ChooseAsync(
            block,
            (held, own) =>
            {
                // A development run counts the airings of every run, so runs in a row air different pairs; a scheduled programme counts
                // only scheduled airings, so a development run never changes its choice.
                IReadOnlyDictionary<string, int> airings = asRun.PairAirings(scheduledOnly: !ProgrammeIds.IsDevelopment(block.Id));
                IReadOnlyList<PairRecord> chosen = PairSelection.Choose(block.Id, [.. candidates.Where(p => !held.Pairs.Contains(PairRecord.RefId(p.PairId)))], airings);
                return Task.FromResult((own with { Pairs = [.. chosen.Select(p => PairRecord.RefId(p.PairId))] }, chosen));
            },
            cancellationToken);

    /// <summary>Renders the English sentence of each pair in air order; one failure makes the whole segment Japanese only.</summary>
    private async Task<SegmentResult> RenderAsync(IReadOnlyList<PairRecord> chosen, NewsroomReports reports, CancellationToken cancellationToken)
    {
        List<SegmentEntry> entries = [];
        foreach (PairRecord pair in chosen)
        {
            PhraseEntry? english = await SpeechRendering.RenderAsync(speech, downloader, reports, pair.En, cancellationToken).ConfigureAwait(false);
            if (english is null)
            {
                logger.LogWarning("Pair {PairId}: English speak or download failed.", pair.PairId);
                return JapaneseOnly(chosen, SegmentReason.EnglishFailed);
            }

            entries.Add(Japanese(pair));
            entries.Add(English(pair, english));
        }

        return new SegmentResult(SegmentKind.Pairs, SegmentStatus.Ready, null, entries);
    }
}
