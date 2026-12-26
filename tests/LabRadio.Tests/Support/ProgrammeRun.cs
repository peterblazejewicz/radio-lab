// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Support;

/// <summary>Watches a run of the programme workflow and checks the way of its news result.</summary>
internal static class ProgrammeRun
{
    /// <summary>The executors that wait for the news, in ordinal order.</summary>
    private static readonly string[] s_consumers = ["pairs", "podcast", "running-order"];

    /// <summary>Watches one run of the workflow to its end. An error event fails the test.</summary>
    /// <param name="rig">The rig.</param>
    /// <returns>The events of the run.</returns>
    public static async Task<IReadOnlyList<WorkflowEvent>> WatchAsync(ProgrammeRig rig)
    {
        PrepareProgramme start = ProgrammeRig.Window();
        List<WorkflowEvent> events = [];
        StreamingRun run = await InProcessExecution.RunStreamingAsync(ProgrammeWorkflow.Build(rig.Services, resumed: false), start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                Assert.False(evt is WorkflowErrorEvent or ExecutorFailedEvent, evt.ToString());
                events.Add(evt);
            }
        }

        return events;
    }

    /// <summary>Asserts that each of the three consumers was invoked with one news result, of this status and reason.</summary>
    /// <param name="events">The events of the run.</param>
    /// <param name="status">The status.</param>
    /// <param name="reason">The reason, or null.</param>
    public static void AssertOneNewsResultPerConsumer(IReadOnlyList<WorkflowEvent> events, SegmentStatus status, SegmentReason? reason) =>
        Assert.Equal(
            s_consumers.Select(id => (id, status, reason)),
            events.OfType<ExecutorInvokedEvent>()
                .Where(e => s_consumers.Contains(e.ExecutorId))
                .Select(e => (e.ExecutorId, News: e.Data as SegmentResult))
                .Where(e => e.News is { Kind: SegmentKind.News })
                .OrderBy(e => e.ExecutorId, StringComparer.Ordinal)
                .Select(e => (e.ExecutorId, e.News!.Status, e.News.Reason)));
}
