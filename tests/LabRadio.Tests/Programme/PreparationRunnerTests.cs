// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the run part of <see cref="PreparationRunner"/>: outcome mapping and <c>workflow_failed</c> (FR-048, research.md R4).</summary>
public sealed class PreparationRunnerTests
{
    /// <summary>A written outcome is returned with its programme id and writes no as-run record; a second run through the same runner completes.</summary>
    [Fact]
    public async Task RunAsync_TwoWrittenRuns_ReturnOutcomesAndWriteNoRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();

        // Act
        ProgrammeOutcome first = await runner.RunAsync(ProgrammeRig.Window(programmeId: "2026-12-15.1"), TestContext.Current.CancellationToken);
        ProgrammeOutcome second = await runner.RunAsync(ProgrammeRig.Window(programmeId: "2026-12-15.2"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), first);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), second);
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();
        Assert.Empty(reader.RecordsOf("2026-12-15.1"));
        Assert.Empty(reader.RecordsOf("2026-12-15.2"));
    }

    /// <summary>A written outcome puts its programme id on the playout channel, and playout airs that programme: one <c>played</c> record per entry.</summary>
    [Fact]
    public async Task RunAsync_WrittenOutcome_IsAiredByPlayoutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();

        // Act
        ProgrammeOutcome outcome = await runner.RunAsync(ProgrammeRig.Window(), TestContext.Current.CancellationToken);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        foreach (RunningOrderEntry entry in order.Entries.SkipLast(1))
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter));
        }

        await Eventually.HoldsAsync(() => reader.RecordsOf("2026-12-15").Count == order.Entries.Count);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15");
        Assert.Equal(order.Entries.Select(e => (int?)e.Index), records.Select(r => r.EntryIndex));
        Assert.All(records, r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A skipped outcome records its reason as one programme-level record.</summary>
    [Fact]
    public async Task RunAsync_Skipped_RecordsOneProgrammeLevelRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();

        // Act
        ProgrammeOutcome outcome = await runner.RunAsync(ProgrammeRig.Window(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.NewsOmitted), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.NewsOmitted), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(ProgrammeRig.Window().StartAt, record.ScheduledAt);
    }

    /// <summary>A run that ends with an error event, or with no output, records <c>workflow_failed</c> (SC-019: workflow error gives <c>workflow_failed</c>).</summary>
    /// <param name="throws">Whether the only executor throws; otherwise it yields no output.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_ErrorEventOrNoOutput_RecordsWorkflowFailedAsync(bool throws)
    {
        // Arrange
        ExecutorBinding only = throws ? new ThrowingExecutor().BindExecutor() : new SilentExecutor().BindExecutor();
        Microsoft.Agents.AI.Workflows.Workflow broken = new WorkflowBuilder(only).WithOutputFrom(only).Build();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton(broken));
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();

        // Act
        ProgrammeOutcome outcome = await runner.RunAsync(ProgrammeRig.Window(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.WorkflowFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal(AsRunReason.WorkflowFailed, record.Reason);
    }

    /// <summary>
    /// A <c>RunningOrderExecutor</c> run with no programme window in workflow state fails the executor, and the runner records
    /// <c>workflow_failed</c> (FR-048): with no window there is no programme id for a skipped outcome.
    /// </summary>
    [Fact]
    public async Task RunAsync_RunningOrderWithoutWindow_RecordsWorkflowFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton(sp =>
        {
            ExecutorBinding start = new ReadySegmentExecutor().BindExecutor();
            Func<string, string, ValueTask<RunningOrderExecutor>> factory = (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<RunningOrderExecutor>(sp, id));
            ExecutorBinding runningOrder = factory.BindExecutor("running-order");
            return new WorkflowBuilder(start).AddEdge(start, runningOrder).WithOutputFrom(runningOrder).Build();
        }));
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();

        // Act
        ProgrammeOutcome outcome = await runner.RunAsync(ProgrammeRig.Window(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.WorkflowFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal(AsRunReason.WorkflowFailed, record.Reason);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, "running-orders", "2026-12-15.json")));
    }

    /// <summary>Sends a ready news segment without writing the programme window to workflow state.</summary>
    private sealed class ReadySegmentExecutor() : Executor<PrepareProgramme, SegmentResult>("ready-segment")
    {
        public override ValueTask<SegmentResult> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SegmentResult(
                SegmentKind.News,
                SegmentStatus.Ready,
                null,
                [new SegmentEntry(EntryKind.NewsItem, new string('c', 64), 2, "The hall opens.", "The Mainichi", ["https://feed.example/a"])]));
    }

    private sealed class ThrowingExecutor() : Executor<PrepareProgramme, ProgrammeOutcome>("throwing")
    {
        public override ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("executor failure");
    }

    private sealed class SilentExecutor() : Executor<PrepareProgramme>("silent")
    {
        public override ValueTask HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
