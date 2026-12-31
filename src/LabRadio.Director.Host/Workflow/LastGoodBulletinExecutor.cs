// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// The loader of the last good bulletin: it gets the omitted news result of a day without fresh news and looks for the stored bulletin,
/// under <c>Programme:LastGoodBudget</c>. It ends with exactly one <see cref="SegmentResult"/> with the reason of the news failure:
/// fallback with the bulletin; or omitted when no bulletin may air, on an error and when the budget ends. Only a cancelled run token
/// propagates.
/// </summary>
/// <param name="id">The executor id.</param>
/// <param name="lastGood">The last-good-bulletin store and the one fallback function.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of the work.</param>
/// <param name="programme">The programme settings.</param>
/// <param name="time">The clock of the budget and of the bulletin's age.</param>
/// <param name="logger">The logger.</param>
internal sealed class LastGoodBulletinExecutor(
    string id,
    LastGoodBulletinStore lastGood,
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

        using PersonaWork choice = newsroom.Begin(PersonaId.StoryChoice);
        using CancellationTokenSource budget = new(this._programme.LastGoodBudget, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        SegmentResult result;
        try
        {
            result = await lastGood.ResolveAsync(message.Reason!.Value, time.GetUtcNow(), linked.Token).ConfigureAwait(false);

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
}
