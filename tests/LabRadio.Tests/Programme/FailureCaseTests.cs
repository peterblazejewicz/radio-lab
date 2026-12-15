// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// The failure cases of SC-005 (US4 scenarios 2 and 3): each case runs 3 times; every run ends with exactly one news
/// <see cref="SegmentResult"/> and no workflow error event (watched on the workflow's own event stream), and, through the preparation
/// runner, with one programme-level skip record and no running order (no last good bulletin exists, so the news is omitted).
/// </summary>
public sealed class FailureCaseTests
{
    private const int Runs = 3;
    private static readonly TimeSpan s_waitLimit = TimeSpan.FromSeconds(30);

    /// <summary>SC-005 case 1: a model server that never reports healthy.</summary>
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
                await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(2)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
        });

        // Assert
        Assert.All(news, r => Assert.Equal("\"writer_unavailable\"", Literal(r.Reason)));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>SC-005 case 2: a writer timeout; the <see cref="TimeProvider"/> item budget expires against a hanging model server.</summary>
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
                await rig.Model.WaitForRequestsAsync(++requests, TestContext.Current.CancellationToken).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken).ConfigureAwait(false);
                await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken).ConfigureAwait(false);
            });

        // Assert
        Assert.All(news, r => Assert.Equal("\"all_items_dropped\"", Literal(r.Reason)));
        Assert.Equal(2 * Runs, rig.Model.Requests.Count);
    }

    /// <summary>SC-005 case 3: a reasoning reply on every item.</summary>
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
        Assert.All(news, r => Assert.Equal("\"all_items_dropped\"", Literal(r.Reason)));
    }

    /// <summary>SC-005 case 4: the speech host is down at preparation.</summary>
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

    /// <summary>SC-005 case 5: the date-line <c>speak</c> fails; the news reason is <c>continuity_failed</c>.</summary>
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

    /// <summary>SC-005 case 6: every item is dropped at the gate; the news reason is <c>all_items_dropped</c>.</summary>
    [Fact]
    public async Task Run_AllItemsDroppedAtTheGate_EndsAllItemsDroppedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Halls open"));

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => rig.Model.Script(ModelStep.Reply("Kawa opened 9 halls.")), drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal("\"all_items_dropped\"", Literal(r.Reason)));
    }

    /// <summary>SC-005 case 7: an empty item list; the news reason is <c>no_items</c>.</summary>
    [Fact]
    public async Task Run_EmptyItemList_EndsNoItemsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        IReadOnlyList<SegmentResult> news = await RunCaseAsync(rig, arrange: () => { }, drive: () => Task.CompletedTask);

        // Assert
        Assert.All(news, r => Assert.Equal("\"no_items\"", Literal(r.Reason)));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// SC-005 case 8, US4 scenario 3: a feed stopped by a 403 leaves no items; with the news omitted the programme is skipped
    /// <c>news_omitted</c> and nothing airs.
    /// </summary>
    [Fact]
    public async Task Run_FeedStopped_SkipsNewsOmittedAndAirsNothingAsync()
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
        Assert.All(news, r => Assert.Equal("\"no_items\"", Literal(r.Reason)));
        Assert.Empty(((FakeAudioPlayer)rig.Services.GetRequiredService<IProcessRunner>()).Starts);
    }

    /// <summary>
    /// Runs a case <see cref="Runs"/> times. Each time it watches one run on the workflow's event stream (one news result, no error
    /// event, outcome skipped <c>news_omitted</c>), then runs it once more through the preparation runner (one programme-level skip
    /// <c>news_omitted</c>, no running order).
    /// </summary>
    /// <returns>The news result of each watched run.</returns>
    private static async Task<IReadOnlyList<SegmentResult>> RunCaseAsync(ProgrammeRig rig, Action arrange, Func<Task> drive, bool speechReady = true)
    {
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();
        List<SegmentResult> results = [];
        for (int run = 1; run <= Runs; run++)
        {
            string watchedId = ProgrammeIds.Development("2026-12-15", (2 * run) - 1);
            arrange();
            Task<WatchedRun> watching = WatchAsync(workflow, ProgrammeRig.Window(speechReady, watchedId));
            await drive().ConfigureAwait(false);
            WatchedRun watched = await watching.WaitAsync(s_waitLimit, TestContext.Current.CancellationToken).ConfigureAwait(false);
            Assert.Equal(0, watched.ErrorEvents);
            SegmentResult news = Assert.Single(watched.News);
            Assert.Equal(SegmentStatus.Omitted, news.Status);
            Assert.Equal([ProgrammeOutcome.Skipped(watchedId, AsRunReason.NewsOmitted)], watched.Outcomes);
            results.Add(news);

            string recordedId = ProgrammeIds.Development("2026-12-15", 2 * run);
            arrange();
            Task<ProgrammeOutcome> running = rig.RunAsync(recordedId);
            await drive().ConfigureAwait(false);
            ProgrammeOutcome outcome = await running.WaitAsync(s_waitLimit, TestContext.Current.CancellationToken).ConfigureAwait(false);
            Assert.Equal(ProgrammeOutcome.Skipped(recordedId, AsRunReason.NewsOmitted), outcome);
            AsRunEntry record = Assert.Single(reader.RecordsOf(recordedId));
            Assert.Equal((EntryKind.Programme, AsRunReason.NewsOmitted), (record.Kind, record.Reason));
            Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, "running-orders", recordedId + ".json")));
        }

        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, "running-orders")));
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
