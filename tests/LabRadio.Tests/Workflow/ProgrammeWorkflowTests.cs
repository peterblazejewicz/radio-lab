// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for the programme workflow: factory-bound executors, reuse and one output per run.</summary>
public sealed class ProgrammeWorkflowTests
{
    /// <summary>
    /// One workflow object runs twice with new executor instances; the later executors read the window of each run from the shared
    /// scope <c>programme</c>; each run yields exactly one <see cref="ProgrammeOutcome"/>.
    /// </summary>
    [Fact]
    public async Task Run_OneWorkflowTwice_YieldsOneOutcomePerRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();

        // Act
        IReadOnlyList<object> first = await RunAsync(workflow, ProgrammeRig.Window(programmeId: "2026-12-15.1"));
        IReadOnlyList<object> second = await RunAsync(workflow, ProgrammeRig.Window(programmeId: "2026-12-15.2"));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), Assert.Single(first));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), Assert.Single(second));
        RunningOrderStore store = rig.Services.GetRequiredService<RunningOrderStore>();
        RunningOrder? order = await store.ReadAsync("2026-12-15.2", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal(ProgrammeRig.Window().HardOutAt, order.HardOutAt);
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal(2, rig.Model.Requests.Count);
    }

    /// <summary>An empty store and no pair pool still yield exactly one outcome: skipped, <c>content_omitted</c>.</summary>
    [Fact]
    public async Task Run_EmptyStore_YieldsOneSkippedOutcomeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();

        // Act
        IReadOnlyList<object> outputs = await RunAsync(workflow, ProgrammeRig.Window());

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), Assert.Single(outputs));
    }

    /// <summary>The graph holds the four edges of the programme, the pairs executor under the id <c>pairs</c>.</summary>
    [Fact]
    public async Task Build_Graph_HoldsTheNewsAndPairsEdgesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();

        // Assert
        (string, string)[] edges =
        [
            .. workflow.ReflectEdges().Values.SelectMany(e => e)
                .SelectMany(e => e.Connection.SourceIds.SelectMany(source => e.Connection.SinkIds.Select(sink => (source, sink)))),
        ];
        Assert.Equal(
            [("news", "pairs"), ("news", "running-order"), ("pairs", "running-order"), ("select", "news")],
            edges.Order());
    }

    /// <summary>
    /// In each of two runs of one workflow object with a pool of 5 pairs, <c>RunningOrderExecutor</c> gets the news result in one
    /// superstep and the pairs result in a later one, read from the run's superstep and executor events, and the run yields one
    /// outcome: the slots start empty in each run.
    /// </summary>
    [Fact]
    public async Task Run_NewsAndPairs_ReachTheRunningOrderInTwoSuperstepsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]);
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();

        foreach (string programmeId in new[] { "2026-12-15.1", "2026-12-15.2" })
        {
            // Act
            List<(int Step, SegmentKind Kind)> deliveries = [];
            List<object> outputs = [];
            int step = 0;
            StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, ProgrammeRig.Window(programmeId: programmeId), sessionId: programmeId, TestContext.Current.CancellationToken);
            await using (run)
            {
                await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken))
                {
                    switch (evt)
                    {
                        case SuperStepStartedEvent started:
                            step = started.StepNumber;
                            break;
                        case ExecutorInvokedEvent { ExecutorId: "running-order", Data: SegmentResult result }:
                            deliveries.Add((step, result.Kind));
                            break;
                        case WorkflowOutputEvent { Data: { } data }:
                            outputs.Add(data);
                            break;
                    }
                }
            }

            // Assert
            Assert.Equal([SegmentKind.News, SegmentKind.Pairs], deliveries.Select(d => d.Kind));
            Assert.True(deliveries[1].Step > deliveries[0].Step, string.Join(", ", deliveries));
            Assert.Equal(ProgrammeOutcome.Written(programmeId), Assert.Single(outputs));
        }
    }

    private static async Task<IReadOnlyList<object>> RunAsync(Microsoft.Agents.AI.Workflows.Workflow workflow, PrepareProgramme start)
    {
        List<object> outputs = [];
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                Assert.False(evt is WorkflowErrorEvent or ExecutorFailedEvent, evt.ToString());
                if (evt is WorkflowOutputEvent output && output.Data is { } data)
                {
                    outputs.Add(data);
                }
            }
        }

        return outputs;
    }
}
