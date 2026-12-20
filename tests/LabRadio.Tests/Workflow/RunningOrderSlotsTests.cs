// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the slots of the running-order executor: the news result and the pairs result are kept in its private workflow state
/// across two calls, and the running order is built once, when the second of them arrives.
/// </summary>
public sealed class RunningOrderSlotsTests
{
    private const string RunningOrderId = "running-order";
    private const string RunningOrdersFolder = "running-orders";
    private const string SlotsKey = "slots";
    private const int Runs = 3;

    private static readonly SegmentResult s_news = new(
        SegmentKind.News,
        SegmentStatus.Ready,
        null,
        [new SegmentEntry(EntryKind.NewsItem, new string('a', 64), 4, "The hall opens.", "Example Wire", ["a"])]);

    private static readonly SegmentResult s_pairs = new(
        SegmentKind.Pairs,
        SegmentStatus.Fallback,
        SegmentReason.SpeechUnavailable,
        [new SegmentEntry(EntryKind.PairJapanese, new string('b', 64), 2, "ア", "credit 9000001", ["9000001"])]);

    /// <summary>
    /// In each of 3 runs with a new executor: after the news result alone nothing is yielded, no running order exists and the news
    /// slot is filled under the key <c>slots</c> of the private scope; after the pairs result one running order and one outcome exist.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsThenPairs_BuildsOnceWhenBothArriveAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        for (int run = 1; run <= Runs; run++)
        {
            string programmeId = "2026-12-15." + run;
            FakeWorkflowContext context = new(ProgrammeRig.Window(programmeId: programmeId));
            RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);

            // Act
            await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(context.Outputs);
            Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json")));
            Assert.Equal(new Slots(s_news, null), context.State<Slots>(SlotsKey));

            // Act
            await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ProgrammeOutcome.Written(programmeId), Assert.Single(context.Outputs));
            Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json")));
            Assert.Equal(new Slots(s_news, s_pairs), context.State<Slots>(SlotsKey));
        }

        Assert.Equal(Runs, Directory.GetFiles(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)).Length);
    }

    /// <summary>The pairs result first, then the news result, gives the same running order as the other order.</summary>
    [Fact]
    public async Task HandleAsync_PairsThenNews_GivesTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        RunningOrderStore store = rig.Services.GetRequiredService<RunningOrderStore>();
        await rig.RunningOrderAsync(s_news, s_pairs, new FakeWorkflowContext(ProgrammeRig.Window(programmeId: "2026-12-15.1")));
        RunningOrder expected = (await store.ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken))!;
        FakeWorkflowContext context = new(ProgrammeRig.Window(programmeId: "2026-12-15.2"));
        RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);

        // Act
        await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);
        int afterPairs = context.Outputs.Count;
        await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, afterPairs);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), Assert.Single(context.Outputs));
        RunningOrder order = (await store.ReadAsync("2026-12-15.2", TestContext.Current.CancellationToken))!;
        Assert.Equal(expected.Entries.Select(e => (e.Index, e.Unit, e.Kind, e.AudioKey)), order.Entries.Select(e => (e.Index, e.Unit, e.Kind, e.AudioKey)));
    }

    /// <summary>A second result of a filled kind is ignored with one log line: the slot keeps the first, and the build runs once.</summary>
    [Fact]
    public async Task HandleAsync_SecondResultOfAFilledKind_IsIgnoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window());
        RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);
        SegmentResult secondNews = s_news with { Status = SegmentStatus.Omitted, Reason = SegmentReason.NoItems, Entries = [] };

        // Act
        await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(secondNews, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), Assert.Single(context.Outputs));
        Assert.Equal(new Slots(s_news, s_pairs), context.State<Slots>(SlotsKey));
        Assert.Equal(1, rig.Host.Logs.Messages.Count(m => m == "A second News result was ignored."));
        Assert.Equal(1, rig.Host.Logs.Messages.Count(m => m == "A second Pairs result was ignored."));
    }

    /// <summary>A new context, as at the start of a run, holds no slots, and one result there yields nothing.</summary>
    [Fact]
    public async Task HandleAsync_NewRun_StartsWithEmptySlotsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.RunningOrderAsync(s_news, s_pairs);
        FakeWorkflowContext next = new(ProgrammeRig.Window(programmeId: "2026-12-15.1"));

        // Act
        await rig.Create<RunningOrderExecutor>(RunningOrderId).HandleAsync(s_pairs, next, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(next.Outputs);
        Assert.Equal(new Slots(null, s_pairs), next.State<Slots>(SlotsKey));
    }
}
