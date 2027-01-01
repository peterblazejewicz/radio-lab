// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// The failure cases: each case runs 3 times; every run ends with exactly one news
/// <see cref="SegmentResult"/> and no workflow error event (watched on the workflow's own event stream), and, through the preparation
/// runner, with one programme-level skip record and no running order (no last good bulletin exists, so the news is omitted).
/// </summary>
public sealed class FailureCaseTests
{
    private const string RunningOrdersFolder = "running-orders";
    private const string AllItemsDroppedReason = "\"all_items_dropped\"";
    private const string NoItemsReason = "\"no_items\"";
    private const int Runs = 3;

    /// <summary>Failure case: a model server that never reports healthy.</summary>
    [Fact]
    public async Task Run_ModelServerUnhealthy_EndsWithOneNewsResultAndOneSkipAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.ScriptHealth([.. Enumerable.Repeat(503, 2 * Runs * 31)]);

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => { }, drive: async () =>
        {
            for (int poll = 1; poll <= 30; poll++)
            {
                await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
        });

        // Assert
        Assert.All(news, r => Assert.Equal("\"writer_unavailable\"", Literal(r.Reason)));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>Failure case: a writer timeout; the <see cref="TimeProvider"/> item budget expires against a hanging model server.</summary>
    [Fact]
    public async Task Run_WriterTimeout_EndsWithOneNewsResultAndOneSkipAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));

        int requests = 0;

        // Act: the budget expires only once the call hangs on the model server.
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(
            rig,
            arrange: () => rig.Model.Script(ModelStep.Hang),
            drive: async () =>
            {
                await rig.Model.WaitForRequestsAsync(++requests, TestContext.Current.CancellationToken).ConfigureAwait(false);
                await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            });

        // Assert
        Assert.All(news, r => Assert.Equal(AllItemsDroppedReason, Literal(r.Reason)));
        Assert.Equal(2 * Runs, rig.Model.Requests.Count);
    }

    /// <summary>Failure case: a reasoning reply on every item.</summary>
    [Fact]
    public async Task Run_ReasoningReplyOnEveryItem_EndsWithOneNewsResultAndOneSkipAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens"));

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(
            rig,
            arrange: () => rig.Model.Script(ModelStep.Reply("The hall opens.", reasoning: "I restate it."), ModelStep.Reply("The dock opens.", reasoning: "I restate it.")),
            drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal(AllItemsDroppedReason, Literal(r.Reason)));
    }

    /// <summary>Failure case: the speech host is down at preparation.</summary>
    [Fact]
    public async Task Run_SpeechHostDown_EndsWithOneNewsResultAndOneSkipAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Speech.CardFails = true;

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => { }, drive: () => Task.CompletedTask, speechReady: false);

        // Assert
        Assert.All(news, r => Assert.Equal("\"speech_unavailable\"", Literal(r.Reason)));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>Failure case: the date-line <c>speak</c> fails; the news reason is <c>continuity_failed</c>.</summary>
    [Fact]
    public async Task Run_DateLineSpeakFails_EndsContinuityFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(
            rig,
            arrange: () =>
            {
                rig.Model.Script(ModelStep.Reply("The hall opens."));
                rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));
            },
            drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal("\"continuity_failed\"", Literal(r.Reason)));
    }

    /// <summary>
    /// Failure case: every item is dropped at the gate; the news reason is <c>all_items_dropped</c>. Each run starts without the check results
    /// of the one before, which would keep the item out of the choice.
    /// </summary>
    [Fact]
    public async Task Run_AllItemsDroppedAtTheGate_EndsAllItemsDroppedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Halls open"));

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(
            rig,
            arrange: () =>
            {
                string gateResults = new StateRootPaths(rig.Host.StateRoot).GateResults;
                if (File.Exists(gateResults))
                {
                    File.Delete(gateResults);
                }

                rig.Model.Script(ModelStep.Reply("Kawa opened 9 halls."));
            },
            drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal(AllItemsDroppedReason, Literal(r.Reason)));
    }

    /// <summary>Failure case: an empty item list; the news reason is <c>no_items</c>.</summary>
    [Fact]
    public async Task Run_EmptyItemList_EndsNoItemsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => { }, drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal(NoItemsReason, Literal(r.Reason)));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// Failure case: a feed stopped by a 403 leaves no items; with the news omitted and no pair pool the programme is skipped
    /// <c>content_omitted</c> and nothing airs.
    /// </summary>
    [Fact]
    public async Task Run_FeedStopped_SkipsContentOmittedAndAirsNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FetchState stopped = new(
            "feed.example",
            StopReason: "http_403",
            NextFetchAt: ProgrammeRig.Now,
            CurrentInterval: 10800,
            FeedFloor: 0,
            RequestDay: new DateOnly(2026, 12, 15),
            RequestCount: 1,
            Robots: null,
            Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal));
        await new FetchStateStore(rig.Services.GetRequiredService<StateRootPaths>()).WriteAsync(stopped, TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => { }, drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal(NoItemsReason, Literal(r.Reason)));
        Assert.Empty(((FakeAudioPlayer)rig.Services.GetRequiredService<IProcessRunner>()).Starts);
    }

    /// <summary>
    /// Runs a case <see cref="Runs"/> times. Each time it watches one run on the workflow's event stream (one news result, no error
    /// event, outcome skipped <c>content_omitted</c>: no pair pool either), then runs it once more through the preparation runner
    /// (one programme-level skip <c>content_omitted</c>, no running order). After each run its items are freed, as the preparation around a
    /// run does, so the next one meets the same case.
    /// </summary>
    /// <returns>The news result of each watched run.</returns>
    private static async Task<IReadOnlyList<SegmentResult>> RunCaseAsync(ProgrammeRig rig, Action arrange, Func<Task> drive, bool speechReady = true)
    {
        Microsoft.Agents.AI.Workflows.Workflow workflow = ProgrammeWorkflow.Build(rig.Services, resumed: false);
        AsRunIndex reader = rig.Services.GetRequiredService<AsRunIndex>();
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        List<SegmentResult> results = [];
        for (int run = 1; run <= Runs; run++)
        {
            string watchedId = ProgrammeIds.Development("2026-12-15", (2 * run) - 1);
            arrange();
            Task<WatchedRun> watching = WatchAsync(workflow, ProgrammeRig.Window(speechReady, watchedId));
            await drive().ConfigureAwait(false);
            WatchedRun watched = await watching.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            Assert.Equal(0, watched.ErrorEvents);
            SegmentResult news = Assert.Single(watched.News);
            Assert.Equal(SegmentStatus.Omitted, news.Status);
            Assert.Equal([ProgrammeOutcome.Skipped(watchedId, AsRunReason.ContentOmitted)], watched.Outcomes);
            results.Add(news);
            await reservations.ReleaseAsync(watchedId).ConfigureAwait(false);

            string recordedId = ProgrammeIds.Development("2026-12-15", 2 * run);
            arrange();
            Task<ProgrammeOutcome> running = rig.RunAsync(recordedId);
            await drive().ConfigureAwait(false);
            ProgrammeOutcome outcome = await running.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            Assert.Equal(ProgrammeOutcome.Skipped(recordedId, AsRunReason.ContentOmitted), outcome);
            AsRunEntry record = Assert.Single(reader.RecordsOf(recordedId));
            Assert.Equal((EntryKind.Programme, AsRunReason.ContentOmitted), (record.Kind, record.Reason));
            Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, recordedId + ".json")));
            await reservations.ReleaseAsync(recordedId).ConfigureAwait(false);
        }

        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        return results;
    }

    /// <summary>Watches one run of the workflow: the news results, the error events and the outputs.</summary>
    private static async Task<WatchedRun> WatchAsync(Microsoft.Agents.AI.Workflows.Workflow workflow, PrepareProgramme start)
    {
        List<SegmentResult> news = [];
        List<object> outcomes = [];
        int errors = 0;
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                switch (evt)
                {
                    case ExecutorCompletedEvent { ExecutorId: "news", Data: SegmentResult result }:
                        news.Add(result);
                        break;
                    case WorkflowErrorEvent or ExecutorFailedEvent:
                        errors++;
                        break;
                    case WorkflowOutputEvent { Data: { } data }:
                        outcomes.Add(data);
                        break;
                }
            }
        }

        return new WatchedRun(news, errors, outcomes);
    }

    /// <summary>The wire form of a reason (contract literal).</summary>
    private static string Literal(SegmentReason? reason) => JsonSerializer.Serialize(reason, RecordJson.Options);

    /// <summary>What one watched run produced.</summary>
    private sealed record WatchedRun(IReadOnlyList<SegmentResult> News, int ErrorEvents, IReadOnlyList<object> Outcomes);
}
