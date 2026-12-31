// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the programme workflow: the graph, factory-bound executors, reuse, the order in which the branch results reach the
/// running order, and one output per run.
/// </summary>
public sealed class ProgrammeWorkflowTests
{
    private const string EnclosurePath = "/episodes/1.mp3";

    private static readonly (long PairId, int JaLength)[] s_pool = [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)];

    /// <summary>
    /// One workflow object runs twice with new executor instances; the later executors read the window of each run from the shared
    /// scope <c>programme</c>; each run yields exactly one <see cref="ProgrammeOutcome"/>. The second one does not get the item that the
    /// first one holds, but the one that came after it.
    /// </summary>
    [Fact]
    public async Task Run_OneWorkflowTwice_YieldsOneOutcomePerRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);

        // Act
        IReadOnlyList<object> first = await RunAsync(workflow, ProgrammeRig.Window(programmeId: "2026-12-15.1"));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens"));
        IReadOnlyList<object> second = await RunAsync(workflow, ProgrammeRig.Window(programmeId: "2026-12-15.2"));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), Assert.Single(first));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), Assert.Single(second));
        RunningOrderStore store = rig.Services.GetRequiredService<RunningOrderStore>();
        RunningOrder? order = await store.ReadAsync("2026-12-15.2", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal(ProgrammeRig.Window().HardOutAt, order.HardOutAt);
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal(["https://feed.example/b"], order.Entries.SelectMany(e => e.RefIds));
        Assert.Equal(2, rig.Model.Requests.Count);
    }

    /// <summary>An empty store and no pair pool still yield exactly one outcome: skipped, <c>content_omitted</c>.</summary>
    [Fact]
    public async Task Run_EmptyStore_YieldsOneSkippedOutcomeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);

        // Act
        IReadOnlyList<object> outputs = await RunAsync(workflow, ProgrammeRig.Window());

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), Assert.Single(outputs));
    }

    /// <summary>
    /// The graph holds five distinct edges: select to news; the switch on the news result, a fan-out edge that selects its targets, to
    /// the pairs executor, the podcast candidate, the running order and the loader of the last good bulletin; a fan-out from the loader
    /// to the first three; and one direct edge from each of the two branches to the running order. No edge joins its sources. A news
    /// result reaches the pairs executor and the podcast candidate, id <c>podcast</c>, only through the switch or from the loader.
    /// </summary>
    [Fact]
    public async Task Build_Graph_FansOutFromNewsAndFansInToTheRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);

        // Assert
        HashSet<(EdgeKind Kind, string Sources, string Sinks)> edges =
        [
            .. workflow.ReflectEdges().Values.SelectMany(e => e)
                .Select(e => (e.Kind, string.Join(",", e.Connection.SourceIds), string.Join(",", e.Connection.SinkIds))),
        ];
        Assert.Equal(
            [
                (EdgeKind.Direct, "select", "news"),
                (EdgeKind.FanOut, "news", "pairs,podcast,running-order,last-good-bulletin"),
                (EdgeKind.FanOut, "last-good-bulletin", "pairs,podcast,running-order"),
                (EdgeKind.Direct, "pairs", "running-order"),
                (EdgeKind.Direct, "podcast", "running-order"),
            ],
            edges);
        Assert.DoesNotContain((EdgeKind.Direct, "news", "pairs"), edges);
        Assert.DoesNotContain(edges, e => e.Kind == EdgeKind.FanIn);
        Assert.Equal(["last-good-bulletin", "news"], edges.Where(e => e.Sinks.Split(',').Contains("podcast")).Select(e => e.Sources).Order(StringComparer.Ordinal));
        Assert.Equal(["news"], workflow.ReflectEdges().Values.SelectMany(e => e).OfType<FanOutEdgeInfo>().Where(e => e.HasAssigner).SelectMany(e => e.Connection.SourceIds));
    }

    /// <summary>
    /// In each of two runs of one workflow object, <c>RunningOrderExecutor</c> gets the news result in one superstep and the pairs and
    /// podcast results together in a later one, read from the run's superstep and executor events, and the run yields one outcome: the
    /// slots start empty in each run. From a pool of 10 pairs the second run gets the 5 that the first one does not hold.
    /// </summary>
    [Fact]
    public async Task Run_NewsAndBranches_ReachTheRunningOrderInTwoSuperstepsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        (long PairId, int JaLength)[] pool = [.. s_pool, (9000006, 1), (9000007, 7), (9000008, 8), (9000009, 9), (9000010, 10)];
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, pool);
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);
        List<string> pairs = [];

        foreach (string programmeId in new[] { "2026-12-15.1", "2026-12-15.2" })
        {
            // Act
            WatchedRun watched = await WatchAsync(workflow, WindowWithoutFill(programmeId), _ => { });

            // Assert
            Assert.Equal(SegmentKind.News, watched.Deliveries[0].Result.Kind);
            Assert.Equal([SegmentKind.Pairs, SegmentKind.Podcast], watched.Deliveries.Skip(1).Select(d => d.Result.Kind).Order());
            Assert.True(watched.Deliveries[1].Step > watched.Deliveries[0].Step, string.Join(", ", watched.Deliveries));
            Assert.Equal(watched.Deliveries[1].Step, watched.Deliveries[2].Step);
            Assert.Equal(ProgrammeOutcome.Written(programmeId), Assert.Single(watched.Outputs));
            pairs.AddRange(watched.Deliveries.SelectMany(d => d.Result.Entries).Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds));
        }

        Assert.Equal(pool.Select(p => p.PairId.ToString(CultureInfo.InvariantCulture)), pairs.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// In a block without news or without pairs the branch gives its one result <c>not_planned</c>, the running order gets the results in
    /// the same two supersteps, and the other part airs. Without news nothing is chosen, written or taken from the stored bulletin.
    /// </summary>
    /// <param name="news">Whether the block has news; it has pairs when it has none.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_BlockWithoutAPart_AirsTheOtherPartAsync(bool news)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_pool);
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        PrepareProgramme start = WindowWithoutFill();
        start = start with { Block = start.Block with { News = news, Pairs = !news } };

        // Act
        WatchedRun watched = await WatchAsync(ProgrammeWorkflow.Build(rig.Services, resumed: false), start, _ => { });

        // Assert
        (SegmentStatus, SegmentReason?) notPlanned = (SegmentStatus.Omitted, SegmentReason.NotPlanned);
        (SegmentStatus, SegmentReason?) ready = (SegmentStatus.Ready, null);
        SegmentResult ofNews = watched.Deliveries[0].Result;
        SegmentResult ofPairs = Assert.Single(watched.Deliveries, d => d.Result.Kind == SegmentKind.Pairs).Result;
        Assert.Equal((SegmentKind.News, 3), (ofNews.Kind, watched.Deliveries.Count));
        Assert.Equal(watched.Deliveries[1].Step, watched.Deliveries[2].Step);
        Assert.Equal((news ? ready : notPlanned, news ? notPlanned : ready), ((ofNews.Status, ofNews.Reason), (ofPairs.Status, ofPairs.Reason)));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), Assert.Single(watched.Outputs));
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
        Assert.Equal(news ? 1 : 0, order!.Entries.Count(e => e.Kind == EntryKind.NewsItem));
        Assert.Equal(news ? 0 : 5, order.Entries.Count(e => e.Kind == EntryKind.PairJapanese));
        Assert.Equal(news ? 1 : 0, rig.Model.Requests.Count);
        if (news)
        {
            Assert.Equal("waiting - 0", rig.Host.Newsroom.Way(PersonaId.Recordings));
        }
        else
        {
            Assert.All(
                [PersonaId.ItemFilter, PersonaId.StoryChoice, PersonaId.NewsWriting, PersonaId.Bulletin],
                persona => Assert.Equal("waiting - 0", rig.Host.Newsroom.Way(persona)));
        }
    }

    /// <summary>
    /// A run that goes on from a checkpoint on disk gives its later steps the whole start message of the first run: every value of the
    /// block, the state of the speech host and the named show. None of them has the value that a lost one would get.
    /// </summary>
    [Fact]
    public async Task Resume_FromTheFirstCheckpoint_GivesTheLaterStepsTheWholeStartMessageAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        PrepareProgramme start = new(
            new Block(
                "2026-12-15T0930",
                new DateOnly(2026, 12, 15),
                new DateTimeOffset(2026, 12, 15, 8, 30, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 15, 9, 15, 0, TimeSpan.Zero),
                News: true,
                Pairs: true,
                ["show-a", "show-b"],
                Repeats: "2026-12-15T0700",
                Last: true),
            SpeechReady: true,
            FeedId: "show-b");
        CheckpointStore store = rig.Services.GetRequiredService<CheckpointStore>();
        CheckpointManager manager = CheckpointManager.CreateJson(store);
        List<PrepareProgramme> read = [];
        await WatchToTheEndAsync(await InProcessExecution.RunStreamingAsync(SelectAndRead(rig, read), start, manager, start.ProgrammeId, TestContext.Current.CancellationToken));
        read.Clear();
        CheckpointInfo afterSelect = (await store.RetrieveIndexAsync(start.ProgrammeId)).First();

        // Act
        await WatchToTheEndAsync(await InProcessExecution.ResumeStreamingAsync(SelectAndRead(rig, read), afterSelect, manager, TestContext.Current.CancellationToken));

        // Assert
        PrepareProgramme window = Assert.Single(read);
        Assert.NotSame(start, window);
        Assert.Equal(["show-a", "show-b"], window.Block.Shows);
        Assert.Equal(start, window with { Block = window.Block with { Shows = start.Block.Shows } });
    }

    /// <summary>
    /// With the enclosure reply held until the pairs executor has completed, <c>RunningOrderExecutor</c> is invoked with the news, the
    /// pairs and the ready podcast result in that order, the last two in one superstep, and writes one running order with the episode.
    /// </summary>
    [Fact]
    public async Task Run_PairsCompleteBeforePodcast_RunningOrderGetsNewsPairsPodcastAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_pool);
        await rig.SeedEpisodesAsync(rig.Episode(1));
        TaskCompletionSource reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(25), Hold: reply.Task));
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);

        // Act
        WatchedRun watched = await WatchAsync(workflow, ProgrammeRig.Window(), evt =>
        {
            if (evt is ExecutorCompletedEvent { ExecutorId: "pairs" })
            {
                reply.TrySetResult();
            }
        });

        // Assert
        await AssertOrderAsync(rig, watched, SegmentKind.Pairs, SegmentKind.Podcast);
    }

    /// <summary>
    /// With the English <c>speak</c> calls of the pairs executor held until the podcast candidate has completed,
    /// <c>RunningOrderExecutor</c> is invoked with the news, the podcast and the pairs result in that order, the last two in one
    /// superstep, and writes one running order with the episode.
    /// </summary>
    [Fact]
    public async Task Run_PodcastCompletesBeforePairs_RunningOrderGetsNewsPodcastPairsAsync()
    {
        // Arrange
        TaskCompletionSource speak = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
            builder.Services.AddHttpClient(SpeechClient.HttpClientName).AddHttpMessageHandler(() => new PairsSpeechHold(speak.Task)));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_pool);
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);

        // Act
        WatchedRun watched = await WatchAsync(workflow, ProgrammeRig.Window(), evt =>
        {
            if (evt is ExecutorCompletedEvent { ExecutorId: "podcast" })
            {
                speak.TrySetResult();
            }
        });

        // Assert
        await AssertOrderAsync(rig, watched, SegmentKind.Podcast, SegmentKind.Pairs);
    }

    /// <summary>
    /// Asserts the deliveries to the running order: news first, then the two ready branch results in the given order in one later
    /// superstep; one outcome, written; one running order file that holds the episode.
    /// </summary>
    private static async Task AssertOrderAsync(ProgrammeRig rig, WatchedRun watched, SegmentKind first, SegmentKind second)
    {
        Assert.Equal([SegmentKind.News, first, second], watched.Deliveries.Select(d => d.Result.Kind));
        Assert.Equal([SegmentStatus.Ready, SegmentStatus.Ready], watched.Deliveries.Skip(1).Select(d => d.Result.Status));
        Assert.True(watched.Deliveries[1].Step > watched.Deliveries[0].Step, string.Join(", ", watched.Deliveries));
        Assert.Equal(watched.Deliveries[1].Step, watched.Deliveries[2].Step);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), Assert.Single(watched.Outputs));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "running-orders")));
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.NotNull(order);
        Assert.Single(order.Entries, e => e.Kind == EntryKind.Episode);
    }

    /// <summary>The start message of a block that is too short for a piece of fill, so that its running order has the planned units alone.</summary>
    private static PrepareProgramme WindowWithoutFill(string programmeId = "2026-12-15") =>
        ProgrammeRig.Window(programmeId: programmeId, hardOutAt: ProgrammeRig.Window().StartAt + TimeSpan.FromSeconds(1));

    /// <summary>
    /// Watches one run: each result that <c>RunningOrderExecutor</c> is invoked with and the superstep it is invoked in, and the
    /// outputs; every event goes to the observer first. An error event fails the test.
    /// </summary>
    private static async Task<WatchedRun> WatchAsync(Microsoft.Agents.AI.Workflows.Workflow workflow, PrepareProgramme start, Action<WorkflowEvent> observe)
    {
        List<(int Step, SegmentResult Result)> deliveries = [];
        List<object> outputs = [];
        int step = 0;
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                observe(evt);
                switch (evt)
                {
                    case WorkflowErrorEvent or ExecutorFailedEvent:
                        Assert.Fail(evt.ToString());
                        break;
                    case SuperStepStartedEvent started:
                        step = started.StepNumber;
                        break;
                    case ExecutorInvokedEvent { ExecutorId: "running-order", Data: SegmentResult result }:
                        deliveries.Add((step, result));
                        break;
                    case WorkflowOutputEvent { Data: { } data }:
                        outputs.Add(data);
                        break;
                }
            }
        }

        return new WatchedRun(deliveries, outputs);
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

    /// <summary>The first step of the programme workflow and a step that reads the window of the run from the shared scope.</summary>
    private static Microsoft.Agents.AI.Workflows.Workflow SelectAndRead(ProgrammeRig rig, List<PrepareProgramme> read)
    {
        Func<string, string, ValueTask<SelectExecutor>> select = (id, _) => ValueTask.FromResult(rig.Create<SelectExecutor>(id));
        Func<string, string, ValueTask<WindowReader>> reader = (id, _) => ValueTask.FromResult(new WindowReader(id, read));
        ExecutorBinding first = select.BindExecutor(ProgrammeWorkflow.SelectId);
        ExecutorBinding last = reader.BindExecutor("reader");
        return new WorkflowBuilder(first).AddEdge(first, last).Build();
    }

    private static async Task WatchToTheEndAsync(StreamingRun run)
    {
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                Assert.False(evt is WorkflowErrorEvent or ExecutorFailedEvent, evt.ToString());
            }
        }
    }

    private sealed class WindowReader(string id, List<PrepareProgramme> read) : Executor<SelectedItems>(id)
    {
        public override async ValueTask HandleAsync(SelectedItems message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            read.Add((await context.ReadStateAsync<PrepareProgramme>(ProgrammeWindow.StateKey, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false))!);
    }

    /// <summary>What one watched run produced.</summary>
    private sealed record WatchedRun(IReadOnlyList<(int Step, SegmentResult Result)> Deliveries, IReadOnlyList<object> Outputs);

    /// <summary>Holds each <c>speak</c> request that carries a placeholder English text of the pair pool until the gate opens.</summary>
    private sealed class PairsSpeechHold(Task gate) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null
                && (await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Contains(PairPoolSeed.EnglishPrefix, StringComparison.Ordinal))
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
