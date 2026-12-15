// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for the programme workflow: factory-bound executors, reuse and one output per run (research.md R2, R3).</summary>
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

    /// <summary>An empty store still yields exactly one outcome: skipped, <c>news_omitted</c>.</summary>
    [Fact]
    public async Task Run_EmptyStore_YieldsOneSkippedOutcomeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();

        // Act
        IReadOnlyList<object> outputs = await RunAsync(workflow, ProgrammeRig.Window());

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.NewsOmitted), Assert.Single(outputs));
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
