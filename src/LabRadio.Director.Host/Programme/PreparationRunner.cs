// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Workflow;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Runs one preparation through the programme workflow and maps its outcome (research.md R4, R27): written puts the programme id
/// on the playout channel (research.md R21) and returns the outcome; skipped, an error event or no output is recorded as one
/// programme-level as-run record.
/// </summary>
/// <param name="workflow">The programme workflow, built once.</param>
/// <param name="asRun">The as-run log service.</param>
/// <param name="playout">The playout service; this runner is the only producer of its channel.</param>
/// <param name="logger">The logger.</param>
internal sealed class PreparationRunner(Microsoft.Agents.AI.Workflows.Workflow workflow, AsRunLog asRun, PlayoutService playout, ILogger<PreparationRunner> logger)
{
    /// <summary>The name of the activity around one preparation run.</summary>
    public const string ActivityName = "prepare_programme";

    /// <summary>The tag and log scope key of the programme id.</summary>
    public const string ProgrammeIdKey = "programme_id";

    /// <summary>Runs the workflow for one programme.</summary>
    /// <param name="start">The start message.</param>
    /// <param name="cancellationToken">The run token.</param>
    /// <returns>The outcome; a skip has been recorded through the as-run log.</returns>
    public async Task<ProgrammeOutcome> RunAsync(PrepareProgramme start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        using Activity? activity = DirectorApp.Source.StartActivity(ActivityName);
        activity?.SetTag(ProgrammeIdKey, start.ProgrammeId);
        using IDisposable? scope = logger.BeginScope(new Dictionary<string, object> { [ProgrammeIdKey] = start.ProgrammeId });

        ProgrammeOutcome? outcome = null;
        bool failed = false;

        // The disposal waits for the end of the run and releases the workflow for the next run.
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, cancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(cancellationToken).ConfigureAwait(false))
            {
                switch (evt)
                {
                    case WorkflowOutputEvent output when output.Is(out ProgrammeOutcome? result):
                        outcome = result;
                        break;
                    case WorkflowErrorEvent or ExecutorFailedEvent:
                        failed = true;
                        logger.LogError("Preparation run event {Event}.", evt.GetType().Name);
                        break;
                }
            }
        }

        if (failed || outcome is null)
        {
            outcome = ProgrammeOutcome.Skipped(start.ProgrammeId, AsRunReason.WorkflowFailed);
        }

        if (outcome is { Status: ProgrammeStatus.Skipped, Reason: { } reason })
        {
            await asRun.RecordProgrammeSkipAsync(start.ProgrammeId, start.StartAt, reason, cancellationToken).ConfigureAwait(false);
        }
        else if (outcome.Status == ProgrammeStatus.Written)
        {
            playout.Enqueue(start.ProgrammeId);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Preparation ended: {Status}, reason {Reason}.", outcome.Status, outcome.Reason);
        }

        return outcome;
    }
}
