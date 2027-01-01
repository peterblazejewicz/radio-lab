// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The loader of the last good bulletin: it gets the omitted news result of a block without fresh news and looks for the stored bulletin,
/// under <c>Programme:LastGoodBudget</c>. The bulletin airs only when none of its items has aired and no other block holds one; the block
/// then holds them. It ends with exactly one <see cref="SegmentResult"/> with the reason of the news failure: fallback with the bulletin;
/// or omitted when no bulletin may air, on an error and when the budget ends. Only a cancelled run token propagates.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="lastGood">The last-good-bulletin store and the one fallback function.</param>
/// <param name="asRun">The index of the as-run log (the aired set).</param>
/// <param name="reservations">What the programmes hold.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="time">The clock of the budget and of the bulletin's age.</param>
/// <param name="logger">The logger.</param>
internal sealed class LastGoodBulletinExecutor(
    string id,
    LastGoodBulletinStore lastGood,
    AsRunIndex asRun,
    Reservations reservations,
    NewsroomStatus newsroom,
    IOptions<ProgrammeSettings> programme,
    TimeProvider time,
    ILogger<LastGoodBulletinExecutor> logger) : Executor<SegmentResult, SegmentResult>(id)
{
    private readonly ProgrammeSettings _programme = programme.Value;

    /// <inheritdoc/>
    public override async ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        if (message.Reason == SegmentReason.NotPlanned)
        {
            return message;
        }

        using CancellationTokenSource budget = new(this._programme.LastGoodBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        SegmentResult result;
        try
        {
            PrepareProgramme window = await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, linked.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No programme window in workflow state.");
            NewsroomReports reports = newsroom.For(window.ProgrammeId);
            using PersonaWork choice = reports.Begin(PersonaId.StoryChoice);
            result = await lastGood.ResolveAsync(message.Reason!.Value, time.GetUtcNow(), reports, linked.Token).ConfigureAwait(false);
            if (result.Status == SegmentStatus.Fallback && !await this.HoldAsync(result, window, linked.Token).ConfigureAwait(false))
            {
                logger.LogInformation("The last good bulletin does not air: one of its items has aired or is held by another block.");
                result = message;
            }

            // The store checks the audio files without the token, so a budget that ended there is seen only here.
            linked.Token.ThrowIfCancellationRequested();
            choice.Add(result.Entries.Count(e => e.Kind == EntryKind.NewsItem));
            choice.Done();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            logger.LogWarning("{Key} expired.", ProgrammeSettings.LastGoodBudgetKey);
            result = message;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The result of the news executor is already the omitted one with the reason of its failure.
            logger.LogError("Last good bulletin loader failed ({Failure}).", ex.GetType().Name);
            result = message;
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Fresh news failed ({Reason}); news is {Status}.", result.Reason, result.Status);
        }

        return result;
    }

    /// <summary>
    /// Holds the items of the bulletin for the block, beside what it holds already, unless one of them has aired or another block holds it. A
    /// development run leaves out no aired item, here as in its choice of the stories.
    /// </summary>
    /// <returns>Whether the block holds them, so that the bulletin may air.</returns>
    private async Task<bool> HoldAsync(SegmentResult bulletin, PrepareProgramme window, CancellationToken cancellationToken)
    {
        string[] items = [.. bulletin.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds)];
        return await reservations.ChooseAsync(
            window.Block,
            (held, own) =>
            {
                bool isFree = !held.Items.Overlaps(items) && (ProgrammeIds.IsDevelopment(window.ProgrammeId) || !asRun.AiredItemIds().Overlaps(items));
                return Task.FromResult((isFree ? own with { Items = [.. own.Items.Union(items)] } : own, isFree));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
