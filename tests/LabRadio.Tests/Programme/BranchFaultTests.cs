// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Faults at the dependency boundary of each branch of the programme workflow: an exception, a timeout on the fake clock and an
/// internal cancellation, each in the pairs executor and in the podcast candidate. Each run is watched on the workflow's own event
/// stream: the running order is invoked with one news, one pairs and one podcast result, the run raises no workflow error or executor
/// failure event and yields one output; the other branch and the news run with no fault. A run whose own token is cancelled while
/// both branches stall ends with no branch result and no running order.
/// </summary>
public sealed class BranchFaultTests
{
    private const string RunningOrderId = "running-order";
    private const string PairsId = "pairs";
    private const string PodcastId = "podcast";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string PairsLogPrefix = "Pairs segment ";
    private const string PodcastLogPrefix = "Podcast segment ";

    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_pairsBudget = TimeSpan.FromSeconds(31);

    /// <summary>Five pairs, 9000001 to 9000005, each as long in code points as its last digit: every one is chosen.</summary>
    private static readonly (long PairId, int JaLength)[] s_five = [.. Enumerable.Range(1, 5).Select(i => (9000000L + i, i))];

    /// <summary>
    /// Pairs exception: the first English <c>speak</c> request throws in the speech client's pipeline; the speech client reports the
    /// call failed, so pairs <c>english_failed</c>.
    /// </summary>
    [Fact]
    public async Task Run_PairsSpeechThrows_PairsEnglishFailedAndTheBarrierReleasesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(speechFault: new InvalidOperationException("speech fault"));
        await SeedAsync(rig, episodeStored: true);

        // Act
        IReadOnlyList<WorkflowEvent> events = await WatchAsync(rig, _ => { });

        // Assert
        AssertReleased(rig, events, SegmentKind.Pairs, SegmentStatus.Fallback, SegmentReason.EnglishFailed);
    }

    /// <summary>
    /// Pairs timeout: with <c>Programme:PairsBudget</c> 31 s and a call timeout of 20 s, the first English call hangs once and its retry
    /// succeeds at 20 s; the second English call hangs past 31 s on the fake clock; pairs <c>budget_exhausted</c>.
    /// </summary>
    [Fact]
    public async Task Run_PairsSpeechHangsPastPairsBudget_PairsBudgetExhaustedAndTheBarrierReleasesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.PairsBudgetKey] = s_pairsBudget.ToString("c", CultureInfo.InvariantCulture);
            values[DirectorSettings.CallTimeoutKey] = s_callTimeout.ToString("c", CultureInfo.InvariantCulture);
        });
        await SeedAsync(rig, episodeStored: true);
        rig.Speech.Script(SpeechStep.Hang, SpeechStep.Success, SpeechStep.Hang);
        Task<IReadOnlyList<WorkflowEvent>> watching = WatchAsync(rig, _ => { });
        await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(s_callTimeout);
        await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(s_pairsBudget - s_callTimeout);
        IReadOnlyList<WorkflowEvent> events = await watching.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertReleased(rig, events, SegmentKind.Pairs, SegmentStatus.Fallback, SegmentReason.BudgetExhausted);
    }

    /// <summary>
    /// Pairs internal cancellation: the pairs executor's logger throws an <see cref="OperationCanceledException"/> of no token at the
    /// line that names the chosen pairs; pairs <c>executor_failed</c>.
    /// </summary>
    [Fact]
    public async Task Run_PairsInternalCancellation_PairsExecutorFailedAndTheBarrierReleasesAsync()
    {
        // Arrange
        ProgrammeRig.FailingPairsLogger logger = new(() => throw new OperationCanceledException());
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder => builder.Services.AddSingleton<ILogger<PairsExecutor>>(logger));
        await SeedAsync(rig, episodeStored: true);

        // Act
        IReadOnlyList<WorkflowEvent> events = await WatchAsync(rig, _ => { });

        // Assert
        AssertReleased(rig, events, SegmentKind.Pairs, SegmentStatus.Fallback, SegmentReason.ExecutorFailed, resultLineLogged: false);
    }

    /// <summary>Podcast exception: the enclosure client's pipeline throws an <see cref="InvalidOperationException"/>; podcast <c>executor_failed</c>.</summary>
    [Fact]
    public async Task Run_EnclosureClientThrows_PodcastExecutorFailedAndTheBarrierReleasesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartWithEnclosureFaultAsync(() => new InvalidOperationException("enclosure fault"));
        await SeedAsync(rig, episodeStored: false);

        // Act
        IReadOnlyList<WorkflowEvent> events = await WatchAsync(rig, _ => { });

        // Assert
        AssertReleased(rig, events, SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.ExecutorFailed);
    }

    /// <summary>
    /// Podcast timeout: the fake enclosure server stalls the body; once the pairs executor has completed, the
    /// fake clock passes <c>Programme:PodcastBudget</c> (1 min here); podcast <c>budget_exhausted</c>.
    /// </summary>
    [Fact]
    public async Task Run_EnclosureBodyStallsPastPodcastBudget_PodcastBudgetExhaustedAndTheBarrierReleasesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedAsync(rig, episodeStored: false);
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(128), HoldBody: body.Task));
        TaskCompletionSource pairsCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<WorkflowEvent>> watching = WatchAsync(rig, evt =>
        {
            if (evt is ExecutorCompletedEvent { ExecutorId: PairsId })
            {
                pairsCompleted.TrySetResult();
            }
        });
        await rig.Enclosures.WaitForRequestsAsync(2);
        await pairsCompleted.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        IReadOnlyList<WorkflowEvent> events = await watching.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertReleased(rig, events, SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.BudgetExhausted);
    }

    /// <summary>
    /// Podcast internal cancellation: the enclosure client's pipeline throws an <see cref="OperationCanceledException"/> with no token
    /// cancelled, the form of an HTTP client timeout; podcast <c>executor_failed</c>.
    /// </summary>
    [Fact]
    public async Task Run_EnclosureClientCancelledByNoToken_PodcastExecutorFailedAndTheBarrierReleasesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartWithEnclosureFaultAsync(() => new OperationCanceledException());
        await SeedAsync(rig, episodeStored: false);

        // Act
        IReadOnlyList<WorkflowEvent> events = await WatchAsync(rig, _ => { });

        // Assert
        AssertReleased(rig, events, SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.ExecutorFailed);
    }

    /// <summary>
    /// Own token: while the pairs executor's English call hangs and the enclosure body stalls, the watch token is cancelled and the run
    /// is cancelled. Both branches were still running at the cancel, so the run yields no output and no file is under
    /// <c>running-orders/</c>; that no branch made a result is proved by the absence of a branch result log line.
    /// </summary>
    [Fact]
    public async Task Run_OwnTokenCancelledWhileBothBranchesStall_EndsWithNoBranchResultAndNoRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedAsync(rig, episodeStored: false);
        rig.Speech.Script(SpeechStep.Hang);
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: body.Task));
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();
        PrepareProgramme start = ProgrammeRig.Window();
        List<WorkflowEvent> events = [];
        using CancellationTokenSource watch = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Exception? watchEnd;
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken);
        await using (run.ConfigureAwait(true))
        {
            Task watching = CollectAsync(run, events, _ => { }, watch.Token);
            await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
            await rig.Enclosures.WaitForRequestsAsync(2);

            // Act
            await watch.CancelAsync();
            watchEnd = await Record.ExceptionAsync(() => watching);
            await run.CancelRunAsync();
        }

        // Assert
        Assert.True(watchEnd is null or OperationCanceledException, watchEnd?.ToString());
        Assert.DoesNotContain(events, e => e is ExecutorCompletedEvent { ExecutorId: PairsId or PodcastId, Data: SegmentResult });
        Assert.DoesNotContain(events, e => e is ExecutorInvokedEvent { ExecutorId: RunningOrderId, Data: SegmentResult { Kind: SegmentKind.Pairs or SegmentKind.Podcast } });
        Assert.DoesNotContain(events, e => e is WorkflowOutputEvent);
        string runningOrders = Path.Combine(rig.Host.StateRoot, "running-orders");
        Assert.False(Directory.Exists(runningOrders) && Directory.EnumerateFiles(runningOrders).Any());
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith(PairsLogPrefix, StringComparison.Ordinal) || m.StartsWith(PodcastLogPrefix, StringComparison.Ordinal));
    }

    /// <summary>A rig whose enclosure client throws a new exception from the factory on every request.</summary>
    private static Task<ProgrammeRig> StartWithEnclosureFaultAsync(Func<Exception> fault) =>
        ProgrammeRig.StartAsync(configure: builder =>
            builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).AddHttpMessageHandler(() => new ProgrammeRig.ThrowingHandler(fault())));

    /// <summary>Writes the 5-pair pool and one episode of the podcast feed, with its file stored or to be downloaded; no news item.</summary>
    private static async Task SeedAsync(ProgrammeRig rig, bool episodeStored)
    {
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_five).ConfigureAwait(false);
        await rig.SeedEpisodesAsync(episodeStored ? rig.Episode(1, storedFrames: 25) : rig.Episode(1)).ConfigureAwait(false);
    }

    /// <summary>
    /// Asserts a released barrier: the running order was invoked with one news, one pairs and one podcast result; 0 workflow error
    /// events, 0 executor failure events and 1 output; the faulted branch has the given status and reason and the other is ready, and
    /// the host log holds exactly one result line of the faulted branch (not when the test replaces that branch's logger).
    /// </summary>
    private static void AssertReleased(ProgrammeRig rig, IReadOnlyList<WorkflowEvent> events, SegmentKind faulted, SegmentStatus status, SegmentReason reason, bool resultLineLogged = true)
    {
        IReadOnlyCollection<string> logMessages = rig.Host.Logs.Messages;
        List<SegmentResult> delivered = [.. events.OfType<ExecutorInvokedEvent>().Where(e => e.ExecutorId == RunningOrderId).Select(e => e.Data).OfType<SegmentResult>()];
        Assert.Equal([(SegmentKind.News, 1), (SegmentKind.Pairs, 1), (SegmentKind.Podcast, 1)], delivered.CountBy(r => r.Kind).OrderBy(c => c.Key).Select(c => (c.Key, c.Value)));
        Assert.Equal(0, events.Count(e => e is WorkflowErrorEvent));
        Assert.Equal(0, events.Count(e => e is ExecutorFailedEvent));
        Assert.Single(events, e => e is WorkflowOutputEvent);
        SegmentResult faultedResult = delivered.Single(r => r.Kind == faulted);
        Assert.Equal((status, (SegmentReason?)reason), (faultedResult.Status, faultedResult.Reason));
        Assert.Equal(SegmentStatus.Ready, delivered.Single(r => r.Kind is not SegmentKind.News && r.Kind != faulted).Status);
        if (resultLineLogged)
        {
            string prefix = faulted == SegmentKind.Pairs ? PairsLogPrefix : PodcastLogPrefix;
            Assert.Single(logMessages, m => m == $"{prefix}{status} ({reason}).");
        }
    }

    /// <summary>Watches one run of the rig's workflow with the window of the rig to its end; every event goes to the observer first.</summary>
    private static async Task<IReadOnlyList<WorkflowEvent>> WatchAsync(ProgrammeRig rig, Action<WorkflowEvent> observe)
    {
        Microsoft.Agents.AI.Workflows.Workflow workflow = rig.Services.GetRequiredService<Microsoft.Agents.AI.Workflows.Workflow>();
        PrepareProgramme start = ProgrammeRig.Window();
        List<WorkflowEvent> events = [];
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, start, sessionId: start.ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await CollectAsync(run, events, observe, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return events;
    }

    /// <summary>Passes each event of the run to the observer and adds it to the list, until the stream ends or the token is cancelled.</summary>
    private static async Task CollectAsync(StreamingRun run, List<WorkflowEvent> events, Action<WorkflowEvent> observe, CancellationToken cancellationToken)
    {
        await foreach (WorkflowEvent evt in run.WatchStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            observe(evt);
            events.Add(evt);
        }
    }
}
