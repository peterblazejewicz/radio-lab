// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the slots of the running-order executor: the news, pairs and podcast results are kept in its private workflow state
/// across three calls, and the running order is built once, when the last of them arrives.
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

    private static readonly SegmentResult s_podcast = new(
        SegmentKind.Podcast,
        SegmentStatus.Ready,
        null,
        [new SegmentEntry(EntryKind.Episode, new string('c', 64), 600, "Example Show: Placeholder episode 1", "Example credit line", ["https://podcast.example/episodes/1"], "https://publisher.example/show")]);

    /// <summary>
    /// In each of 3 runs with a new executor: after the news result and after the pairs result nothing is yielded and no running
    /// order exists, and the slots under the key <c>slots</c> of the private scope hold what arrived; after the podcast result one
    /// running order and one outcome exist.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsPairsThenPodcast_BuildsOnceWhenAllThreeArriveAsync()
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
            await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(context.Outputs);
            Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json")));
            Assert.Equal(new Slots(s_news, s_pairs, null), context.State<Slots>(SlotsKey));

            // Act
            await executor.HandleAsync(s_podcast, context, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(ProgrammeOutcome.Written(programmeId), Assert.Single(context.Outputs));
            Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json")));
            Assert.Equal(new Slots(s_news, s_pairs, s_podcast), context.State<Slots>(SlotsKey));
        }

        Assert.Equal(Runs, Directory.GetFiles(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)).Length);
    }

    /// <summary>A podcast result fills the podcast slot and leaves the news slot empty; with one slot filled nothing is yielded.</summary>
    [Fact]
    public async Task HandleAsync_PodcastResult_FillsThePodcastSlotAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window());
        RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);

        // Act
        await executor.HandleAsync(s_podcast, context, TestContext.Current.CancellationToken);
        Slots? afterPodcast = context.State<Slots>(SlotsKey);
        await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Slots(null, null, s_podcast), afterPodcast);
        Assert.Equal(new Slots(s_news, null, s_podcast), context.State<Slots>(SlotsKey));
        Assert.Empty(context.Outputs);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>Each of the 6 orders of the news, pairs and podcast results gives one outcome and the same running-order entries.</summary>
    [Fact]
    public async Task HandleAsync_EachOrderOfTheThreeResults_GivesTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        RunningOrderStore store = rig.Services.GetRequiredService<RunningOrderStore>();
        SegmentResult[][] orders =
        [
            [s_news, s_pairs, s_podcast],
            [s_news, s_podcast, s_pairs],
            [s_pairs, s_news, s_podcast],
            [s_pairs, s_podcast, s_news],
            [s_podcast, s_news, s_pairs],
            [s_podcast, s_pairs, s_news],
        ];
        List<string> files = [];

        // Act
        for (int run = 0; run < orders.Length; run++)
        {
            string programmeId = "2026-12-15." + (run + 1);
            FakeWorkflowContext context = new(ProgrammeRig.Window(programmeId: programmeId));
            RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);
            foreach (SegmentResult result in orders[run])
            {
                await executor.HandleAsync(result, context, TestContext.Current.CancellationToken);
            }

            Assert.Equal(ProgrammeOutcome.Written(programmeId), Assert.Single(context.Outputs));
            RunningOrder order = (await store.ReadAsync(programmeId, TestContext.Current.CancellationToken))!;
            files.Add(JsonSerializer.Serialize(order.Entries, RecordJson.Options));
        }

        // Assert
        Assert.Equal(6, files.Count);
        Assert.All(files, f => Assert.Equal(files[0], f));
        Assert.Contains("\"kind\":\"episode\"", files[0], StringComparison.Ordinal);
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
        SegmentResult secondPodcast = s_podcast with { Status = SegmentStatus.Omitted, Reason = SegmentReason.NoEpisode, Entries = [] };

        // Act
        await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(secondNews, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(s_podcast, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(s_pairs, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(secondPodcast, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), Assert.Single(context.Outputs));
        Assert.Equal(new Slots(s_news, s_pairs, s_podcast), context.State<Slots>(SlotsKey));
        Assert.Equal(1, rig.Host.Logs.Messages.Count(m => m == "A second News result was ignored."));
        Assert.Equal(1, rig.Host.Logs.Messages.Count(m => m == "A second Pairs result was ignored."));
        Assert.Equal(1, rig.Host.Logs.Messages.Count(m => m == "A second Podcast result was ignored."));
    }

    /// <summary>A result of a kind that has no slot is ignored with one log line and leaves every slot as it was.</summary>
    [Fact]
    public async Task HandleAsync_ResultOfAKindWithNoSlot_IsIgnoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window());
        RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(RunningOrderId);
        SegmentResult unknown = s_news with { Kind = (SegmentKind)99 };

        // Act
        await executor.HandleAsync(s_news, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(unknown, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(context.Outputs);
        Assert.Equal(new Slots(s_news, null, null), context.State<Slots>(SlotsKey));
        Assert.Equal(["A result of kind 99 has no slot; it was ignored."], rig.Host.Logs.Messages.Where(m => m.Contains("ignored", StringComparison.Ordinal)));
    }

    /// <summary>A new context, as at the start of a run, holds no slots, and one result there yields nothing.</summary>
    [Fact]
    public async Task HandleAsync_NewRun_StartsWithEmptySlotsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.RunningOrderAsync(s_news, s_pairs, s_podcast);
        FakeWorkflowContext next = new(ProgrammeRig.Window(programmeId: "2026-12-15.1"));

        // Act
        await rig.Create<RunningOrderExecutor>(RunningOrderId).HandleAsync(s_pairs, next, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(next.Outputs);
        Assert.Equal(new Slots(null, s_pairs, null), next.State<Slots>(SlotsKey));
    }
}
