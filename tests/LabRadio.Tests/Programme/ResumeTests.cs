// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the start of a scheduled preparation that an earlier process began: the checks before a resume and their order, the resume
/// from the newest checkpoint, the start from the beginning when no checkpoint can be used, steps that run twice, and the deletion of
/// the checkpoints. The fake clock starts at 06:45, the slot is 07:00 and the hard out 22:00.
/// </summary>
public sealed class ResumeTests
{
    private const string ProgrammeId = "2026-12-15";
    private const string DevelopmentId = "2026-12-15.1";
    private const string BriefText = "The hall opens.";
    private const string EnclosurePath = "/episodes/1.mp3";

    /// <summary>The start count after which no further start of a preparation is allowed.</summary>
    private const int LastStart = 5;

    /// <summary>A checkpoint file that an earlier run left and that no resume can use.</summary>
    private const string LeftFile = "000001-left.json";

    /// <summary>A budget that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_pairsBudget = TimeSpan.FromSeconds(70);

    /// <summary>A time from which a preparation cannot end early enough before the hard out.</summary>
    private static readonly DateTimeOffset s_tooLate = new(2026, 12, 15, 21, 44, 0, TimeSpan.Zero);

    /// <summary>
    /// A running order beside a checkpoint: nothing starts and no record is written, also when the slot is missed, no start is left
    /// and the checkpoint is that of a finished run.
    /// </summary>
    /// <param name="othersApply">Whether the state also meets every later check.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareScheduledAsync_RunningOrderExists_StartsNothingAndWritesNoRecordAsync(bool othersApply)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, othersApply ? s_tooLate : ProgrammeRig.Now);
        int starts = othersApply ? LastStart : 1;
        await LeaveCheckpointsAsync(rig, finished: othersApply, starts);
        await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(PlayoutRig.Order(ProgrammeRig.Window().HardOutAt), TestContext.Current.CancellationToken);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Empty(Records(rig));
        await AssertNoRunAsync(rig, runs, starts);
    }

    /// <summary>
    /// A programme-level record beside a checkpoint: nothing starts and no second record is written, also when the state meets every
    /// later check.
    /// </summary>
    /// <param name="othersApply">Whether the state also meets every later check.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareScheduledAsync_ProgrammeRecordExists_StartsNothingAndWritesNoRecordAsync(bool othersApply)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, othersApply ? s_tooLate : ProgrammeRig.Now);
        int starts = othersApply ? LastStart : 1;
        await LeaveCheckpointsAsync(rig, finished: othersApply, starts);
        await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, ProgrammeRig.Window().StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(AsRunReason.PreparationTimeout, Assert.Single(Records(rig)).Reason);
        await AssertNoRunAsync(rig, runs, starts);
    }

    /// <summary>
    /// A slot that is missed beside a checkpoint: <c>missed_slot</c> and no run, also when the checkpoint is that of a finished run and
    /// when no start is left.
    /// </summary>
    /// <param name="finished">Whether the run of the checkpoint is finished.</param>
    /// <param name="starts">The start count.</param>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, LastStart)]
    public async Task PrepareScheduledAsync_SlotTooLate_RecordsMissedSlotAsync(bool finished, int starts)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, s_tooLate);
        await LeaveCheckpointsAsync(rig, finished, starts);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, AsRunReason.MissedSlot);
        await AssertNoRunAsync(rig, runs, starts);
    }

    /// <summary>
    /// A preparation that four starts did not end: the fifth one resumes it and is counted; when it is killed too, the sixth records
    /// <c>preparation_failed</c> and starts no run.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_FifthStartWasKilled_RecordsPreparationFailedAsync()
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold firstKill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig fifth = await first.RestartOnCopyAsync();
        await fifth.Services.GetRequiredService<PreparationCounter>().WriteAsync(ProgrammeId, LastStart - 1, TestContext.Current.CancellationToken);
        using TimerHold fifthKill = await fifth.KillAtAsync(s_pairsBudget);
        using ProgrammeRig sixth = await fifth.RestartOnCopyAsync(configure: b => ForbidRuns(b, runs));

        // Act
        await sixth.PrepareScheduledAsync();

        // Assert
        fifth.AssertResumed(step: 1);
        AssertSkipped(sixth, AsRunReason.PreparationFailed);
        await AssertNoRunAsync(sixth, runs, starts: LastStart);
    }

    /// <summary>
    /// A kill right after the fifth start was counted, before the run used it: the count is 5 beside a checkpoint of an earlier run,
    /// unfinished or finished, and the next start records <c>preparation_failed</c>.
    /// </summary>
    /// <param name="finished">Whether the run of the checkpoint is finished.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareScheduledAsync_KilledRightAfterTheCount_RecordsPreparationFailedAsync(bool finished)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, ProgrammeRig.Now);
        await LeaveCheckpointsAsync(rig, finished, starts: LastStart);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, AsRunReason.PreparationFailed);
        await AssertNoRunAsync(rig, runs, starts: LastStart);
    }

    /// <summary>
    /// A run that ended with nothing to air and was killed before its record: the next start records <c>workflow_failed</c> at once, on
    /// a clock that does not move, builds no workflow and does not count a start. A resume of such a run would never end, so the
    /// workflow builder of the test throws in place of a wait.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_FinishedRun_RecordsWorkflowFailedWithoutARunAsync()
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, ProgrammeRig.Now);
        await LeaveCheckpointsAsync(rig, finished: true, starts: 1);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, AsRunReason.WorkflowFailed);
        await AssertNoRunAsync(rig, runs, starts: 1);
        Assert.Equal(ProgrammeRig.Now, rig.Time.GetUtcNow());
    }

    /// <summary>
    /// The first counted start of a programme never uses a checkpoint that is left in its folder, here that of a finished run: the
    /// preparation runs from the beginning and is counted as the first.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_FirstStartBesideALeftCheckpoint_RunsFromTheBeginningAsync()
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => RecordRuns(b, runs));
        await LeaveCheckpointsAsync(rig, finished: true, starts: 0);

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(rig.PrepareScheduledAsync);

        // Assert
        Assert.Equal([(false, 1)], runs);
        Assert.Contains("select", executors);
        AssertSkipped(rig, AsRunReason.ContentOmitted);
    }

    /// <summary>
    /// The resumed run hangs: its backstop is the preparation lead from the restart, five minutes later than that of the first run, and
    /// gives <c>preparation_timeout</c>.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_ResumedRunHangs_EndsAtItsOwnBackstopAsync()
    {
        // Arrange
        using SemaphoreSlim hanging = new(0);
        using ProgrammeRig first = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => TwoSteps(id => new HangingExecutor(id, hanging))));
        Task killed = first.PrepareScheduledAsync();
        await hanging.WaitAsync(TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync(ProgrammeRig.Now + TimeSpan.FromMinutes(5));

        // Act
        Task resumed = second.PrepareScheduledAsync();
        await hanging.WaitAsync(TestContext.Current.CancellationToken);
        await second.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        await resumed.ConfigureAwait(true);

        // Assert
        second.AssertResumed(step: 0);
        AssertSkipped(second, AsRunReason.PreparationTimeout);
        Assert.Equal(2, await StartsAsync(second));
        Assert.False(killed.IsCompleted);
    }

    /// <summary>A resume that starts after the slot, here at 07:05, keeps the start and the hard out of the first run.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_ResumedAfterTheSlot_KeepsStartAndHardOutAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(new DateTimeOffset(2026, 12, 15, 7, 5, 0, TimeSpan.Zero));

        // Act
        await second.PrepareScheduledAsync();

        // Assert
        second.AssertResumed(step: 1);
        RunningOrder order = Assert.IsType<RunningOrder>(await second.Services.GetRequiredService<RunningOrderStore>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), order.StartAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), order.HardOutAt);
    }

    /// <summary>
    /// The pairs step is killed 60 s into its budget of 70 s: when it runs again it sets a timer of the full budget, and when it hangs
    /// until that timer it ends with <c>budget_exhausted</c>, while the programme is written without its pairs.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_ResumedBranchHangs_SpendsAFullBudgetAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(ProgrammeRig.Now + TimeSpan.FromSeconds(60));

        // Act
        TimerHold hang = second.Time.HoldNextTimer(s_pairsBudget);
        Task resumed = second.PrepareScheduledAsync();
        using (hang)
        {
            await hang.WaitForTimerAsync();
            second.Time.Advance(s_pairsBudget);
        }

        await resumed.ConfigureAwait(true);

        // Assert
        second.AssertResumed(step: 1);
        Assert.Equal(SegmentReason.BudgetExhausted, await SegmentReasonAsync(second, SegmentKind.Pairs));
        string order = await second.OrderTextAsync();
        Assert.Contains(BriefText, order, StringComparison.Ordinal);
        Assert.DoesNotContain("pair_japanese", order, StringComparison.Ordinal);
    }

    /// <summary>
    /// Killed in the news step with the speech host down and resumed with it up: the resumed run asks the speech host for no readiness
    /// and keeps the answer of the first run, so the news is omitted with <c>speech_unavailable</c> and no writer call.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_SpeechUpAfterTheKill_KeepsTheReadinessOfTheCheckpointAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartRigAsync();
        first.Speech.CardFails = true;
        using TimerHold kill = await first.KillAtAsync(TimeSpan.FromMinutes(10));
        using ProgrammeRig second = await first.RestartOnCopyAsync();
        first.Speech.CardFails = false;

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        second.AssertResumed(step: 0);
        Assert.Equal(["last-good-bulletin", "news", "pairs", "podcast", "running-order"], executors.Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(SegmentReason.SpeechUnavailable, await SegmentReasonAsync(second, SegmentKind.News));
        Assert.Equal(1, first.Speech.CardRequests);
        Assert.Empty(first.WriterHost.Model.Requests);
    }

    /// <summary>
    /// A host stop during the news step leaves no record and keeps the checkpoints; the next start resumes after the select step, is
    /// counted as the second and writes the running order of an uninterrupted run.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_HostWasStopped_ResumesAsync()
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig first = await ProgrammeRig.StartAsync();
        await first.SeedEverySegmentAsync();
        first.Model.Script(ModelStep.Hang, ModelStep.Reply(BriefText));
        Task stopped = first.PrepareScheduledAsync();
        await first.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await first.Host.StopAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        Assert.NotEmpty(Directory.EnumerateFiles(CheckpointFolder(first)));
        using ProgrammeRig second = await first.RestartOnCopyAsync(configure: b => RecordRuns(b, runs));

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Empty(Records(first));
        second.AssertResumed(step: 0);
        Assert.Equal([(true, 2)], runs);
        Assert.Equal(["news", "pairs", "podcast", "running-order"], executors.Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
    }

    /// <summary>
    /// No checkpoint: the preparation runs from the beginning as the second counted start. The writer answers the recorded request from
    /// the corpus, so the running order is that of an uninterrupted run with no second model request.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_NoCheckpoint_RunsFromTheBeginningAsync()
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(configure: b => RecordRuns(b, runs));
        Directory.Delete(CheckpointFolder(second), recursive: true);

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Equal([(true, 2)], runs);
        Assert.Contains("select", executors);
        Assert.Single(first.WriterHost.Model.Requests);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
    }

    /// <summary>
    /// A newest checkpoint that is cut, or that is whole and that the workflow package refuses to restore, gives one log line with the
    /// failure; the preparation runs from the beginning, with a workflow object that the refused restore does not hold.
    /// </summary>
    /// <param name="cut">Whether the file is cut; otherwise it names another first executor than the workflow has.</param>
    /// <param name="failure">The exception type in the log line.</param>
    /// <param name="workflows">How many workflow objects the start builds.</param>
    [Theory]
    [InlineData(true, "JsonException", 1)]
    [InlineData(false, "InvalidDataException", 2)]
    public async Task PrepareScheduledAsync_DamagedCheckpoint_RunsFromTheBeginningAsync(bool cut, string failure, int workflows)
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(configure: b => RecordRuns(b, runs));
        await ChangeNewestCheckpointAsync(second, text => cut
            ? text[..(text.Length / 2)]
            : text.Replace("\"startExecutorId\":\"select\"", "\"startExecutorId\":\"other\"", StringComparison.Ordinal));

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Single(second.Host.Logs.Messages, m => m == $"Preparation of 2026-12-15 not resumed: checkpoint_damaged ({failure}).");
        Assert.Equal(Enumerable.Repeat((true, 2), workflows), runs);
        Assert.Contains("select", executors);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
    }

    /// <summary>A newest checkpoint that another build wrote: the preparation runs from the beginning as the second counted start.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_CheckpointOfAnotherBuild_RunsFromTheBeginningAsync()
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(configure: b => RecordRuns(b, runs));
        await ChangeNewestCheckpointAsync(second, WithAnotherBuild);

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Equal([(true, 2)], runs);
        Assert.Contains("select", executors);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
    }

    /// <summary>
    /// The checkpoint of a finished run that another build wrote is not usable, so it does not end the programme: the preparation runs
    /// from the beginning and records its own reason.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_FinishedRunOfAnotherBuild_RunsFromTheBeginningAsync()
    {
        // Arrange
        ConcurrentQueue<(bool Resumed, int Starts)> runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => RecordRuns(b, runs));
        await LeaveCheckpointsAsync(rig, finished: true, starts: 1);
        await ChangeNewestCheckpointAsync(rig, WithAnotherBuild);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal([(true, 2)], runs);
        AssertSkipped(rig, AsRunReason.ContentOmitted);
    }

    /// <summary>
    /// A file at the path of the programme's checkpoint folder, so that no checkpoint can be written: each one is logged, and the
    /// preparation writes the running order of a run with checkpoints.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_CheckpointsCannotBeWritten_WritesTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(CheckpointFolder(rig))!);
        await File.WriteAllTextAsync(CheckpointFolder(rig), string.Empty, TestContext.Current.CancellationToken);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Checkpoint of 2026-12-15 not written (", StringComparison.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), await rig.OrderTextAsync());
    }

    /// <summary>
    /// Every step run twice for one programme: a request that the corpus answers is not sent again, while the model server is asked for
    /// its health again before the first item.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_StepsRunTwice_SendNoRecordedWriterRequestAgainAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        await LeaveAWholeRunAsync(rig);
        int health = rig.WriterHost.Model.HealthRequests.Count;

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Single(rig.WriterHost.Model.Requests);
        Assert.Equal((1, 2), (health, rig.WriterHost.Model.HealthRequests.Count));
        Assert.Contains(BriefText, await rig.OrderTextAsync(), StringComparison.Ordinal);
    }

    /// <summary>Every step run twice for one programme: stored audio is not downloaded again and no file is written again or added.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_StepsRunTwice_ReuseTheStoredAudioAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        await LeaveAWholeRunAsync(rig);
        int requests = rig.Speech.AudioRequests;
        (string, DateTime)[] files = AudioFiles(rig);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.NotEqual(0, requests);
        Assert.Equal(requests, rig.Speech.AudioRequests);
        Assert.Equal(files, AudioFiles(rig));
    }

    /// <summary>The pairs step run twice for one programme chooses the same five pairs of the twelve in the pool, in the same order.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_StepsRunTwice_ChooseTheSamePairsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, 12).Select(i => (9000000L + i, i))]);
        string[] first = PairsOf(await LeaveAWholeRunAsync(rig));

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(5, first.Length);
        Assert.Equal(first, PairsOf(await rig.OrderTextAsync()));
    }

    /// <summary>The podcast step run twice for one programme requests the enclosure once and airs the stored episode.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_StepsRunTwice_RequestTheEnclosureOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        await LeaveAWholeRunAsync(rig);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Contains("Placeholder episode 1", await rig.OrderTextAsync(), StringComparison.Ordinal);
    }

    /// <summary>A kill while the body of the one episode arrives: its URL is not requested again, so the programme has no podcast.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheOnlyDownload_RequestsTheEnclosureOnceAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartRigAsync();
        await first.SeedEpisodesAsync(first.Episode(1));
        first.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(40), HoldBody: new TaskCompletionSource().Task, BodyBeforeHold: 100));
        Task killed = first.PrepareScheduledAsync();
        await Eventually.HoldsAsync(() => first.Enclosures.RequestsTo(EnclosurePath).Count == 1);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        await second.PrepareScheduledAsync();

        // Assert
        second.AssertResumed(step: 1);
        Assert.Single(first.Enclosures.RequestsTo(EnclosurePath));
        Assert.Equal(SegmentReason.NoEpisode, await SegmentReasonAsync(second, SegmentKind.Podcast));
        Assert.False(killed.IsCompleted);
        await first.StopInTheDownloadAsync(killed);
    }

    /// <summary>Every step run twice for one programme writes the same running order.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_StepsRunTwice_WriteTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        string first = await LeaveAWholeRunAsync(rig);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(first, await rig.OrderTextAsync());
    }

    /// <summary>
    /// A killed development run is not resumed: the next start deletes its checkpoints. The next development run takes the same id and
    /// begins with no checkpoint, also when the deletion at the start did not work.
    /// </summary>
    [Fact]
    public async Task StartDevelopmentAsync_EarlierRunWasKilled_BeginsWithNoCheckpointAsync()
    {
        // Arrange
        List<int> checkpointsAtTheBuild = [];
        using ProgrammeRig first = await StartRigAsync();
        using TimerHold kill = first.Time.HoldNextTimer(s_pairsBudget);
        string killedId = await StartDevelopmentAsync(first);
        await kill.WaitForTimerAsync();
        int killedCheckpoints = Directory.GetFiles(CheckpointFolder(first, DevelopmentId)).Length;
        using ProgrammeRig second = await first.RestartOnCopyAsync(configure: b => RecordCheckpoints(b, DevelopmentId, checkpointsAtTheBuild));
        bool keptByTheStart = Directory.Exists(CheckpointFolder(second, DevelopmentId));
        await LeaveFolderAsync(second, DevelopmentId);

        // Act
        string id = string.Empty;
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(async () =>
        {
            id = await StartDevelopmentAsync(second).ConfigureAwait(false);
            await second.Services.GetRequiredService<PreparationRunner>().StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        });

        // Assert
        Assert.Equal((DevelopmentId, 2), (killedId, killedCheckpoints));
        Assert.False(keptByTheStart);
        Assert.Equal(DevelopmentId, id);
        Assert.Equal([0], checkpointsAtTheBuild);
        Assert.Contains("select", executors);
        Assert.DoesNotContain(second.Host.Logs.Messages, m => m.Contains("resumed", StringComparison.Ordinal));
        Assert.False(Directory.Exists(CheckpointFolder(second, DevelopmentId)));
    }

    /// <summary>
    /// A scheduled run from the beginning, the first start or a later one with a checkpoint of another build, begins with no
    /// checkpoint: a kill before its own first one leaves nothing of an earlier run to the next start.
    /// </summary>
    /// <param name="starts">The start count.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PrepareScheduledAsync_RunsFromTheBeginning_BeginsWithNoCheckpointAsync(int starts)
    {
        // Arrange
        List<int> checkpointsAtTheBuild = [];
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => RecordCheckpoints(b, ProgrammeId, checkpointsAtTheBuild));
        await LeaveCheckpointsAsync(rig, finished: false, starts);
        await ChangeNewestCheckpointAsync(rig, WithAnotherBuild);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal([0], checkpointsAtTheBuild);
        Assert.Equal(starts + 1, await StartsAsync(rig));
    }

    /// <summary>A development run too late for its slot is recorded and starts no run; the left checkpoints of its id are deleted too.</summary>
    [Fact]
    public async Task StartDevelopmentAsync_SlotTooLate_DeletesTheLeftCheckpointsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(now: s_tooLate);
        await LeaveFolderAsync(rig, DevelopmentId);

        // Act
        string id = await StartDevelopmentAsync(rig);

        // Assert
        Assert.Equal(DevelopmentId, id);
        Assert.Equal(AsRunReason.MissedSlot, Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf(id)).Reason);
        Assert.False(Directory.Exists(CheckpointFolder(rig, id)));
    }

    /// <summary>
    /// A programme that gets its running order, or its record because it has nothing to air, has no checkpoint left; its first start gives
    /// no line about a resume.
    /// </summary>
    /// <param name="content">Whether there is something to air.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareScheduledAsync_RunEnds_DeletesTheCheckpointsAsync(bool content)
    {
        // Arrange
        using ProgrammeRig rig = await (content ? StartRigAsync() : ProgrammeRig.StartAsync()).ConfigureAwait(true);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(content, File.Exists(rig.OrderPath));
        Assert.Equal(content ? [] : [AsRunReason.ContentOmitted], Records(rig).Select(r => r.Reason));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("resumed", StringComparison.Ordinal));
        Assert.False(Directory.Exists(CheckpointFolder(rig)));
    }

    /// <summary>A run that ends with an error event has no checkpoint left.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_RunFails_DeletesTheCheckpointsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => TwoSteps(id => new FailingExecutor(id))));

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, AsRunReason.WorkflowFailed);
        Assert.False(Directory.Exists(CheckpointFolder(rig)));
    }

    /// <summary>A run that its backstop ends has no checkpoint left.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_BackstopEndsTheRun_DeletesTheCheckpointsAsync()
    {
        // Arrange
        using SemaphoreSlim hanging = new(0);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => TwoSteps(id => new HangingExecutor(id, hanging))));

        // Act
        Task preparation = rig.PrepareScheduledAsync();
        await hanging.WaitAsync(TestContext.Current.CancellationToken);
        int written = Directory.GetFiles(CheckpointFolder(rig)).Length;
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        await preparation.ConfigureAwait(true);

        // Assert
        Assert.Equal(1, written);
        AssertSkipped(rig, AsRunReason.PreparationTimeout);
        Assert.False(Directory.Exists(CheckpointFolder(rig)));
    }

    /// <summary>A start that ends the programme with no run deletes the checkpoints that the earlier runs left.</summary>
    /// <param name="late">Whether the slot is too late.</param>
    /// <param name="finished">Whether the run of the checkpoint is finished.</param>
    /// <param name="starts">The start count.</param>
    /// <param name="reason">The reason of the record.</param>
    [Theory]
    [InlineData(true, false, 1, "MissedSlot")]
    [InlineData(false, false, LastStart, "PreparationFailed")]
    [InlineData(false, true, 1, "WorkflowFailed")]
    public async Task PrepareScheduledAsync_EndsWithNoRun_DeletesTheCheckpointsAsync(bool late, bool finished, int starts, string reason)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig rig = await StartForbiddingRunsAsync(runs, late ? s_tooLate : ProgrammeRig.Now);
        await LeaveCheckpointsAsync(rig, finished, starts);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, Enum.Parse<AsRunReason>(reason));
        Assert.False(Directory.Exists(CheckpointFolder(rig)));
    }

    /// <summary>A day that is refused with no run ends the mute that its programme kept on across a restart.</summary>
    /// <param name="late">Whether the slot is too late.</param>
    /// <param name="finished">Whether the run of the checkpoint is finished.</param>
    /// <param name="starts">The start count.</param>
    /// <param name="reason">The reason of the record.</param>
    [Theory]
    [InlineData(true, false, 1, "MissedSlot")]
    [InlineData(false, false, LastStart, "PreparationFailed")]
    [InlineData(false, true, 1, "WorkflowFailed")]
    public async Task PrepareScheduledAsync_RefusedWithMuteOn_EndsMuteAsync(bool late, bool finished, int starts, string reason)
    {
        // Arrange
        ConcurrentQueue<bool> runs = new();
        using ProgrammeRig first = await StartForbiddingRunsAsync(runs, late ? s_tooLate : ProgrammeRig.Now);
        await LeaveCheckpointsAsync(first, finished, starts);
        string muteFile = first.Services.GetRequiredService<StateRootPaths>().Mute;
        Directory.CreateDirectory(Path.GetDirectoryName(muteFile)!);
        await File.WriteAllTextAsync(
            muteFile,
            """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T06:40:00+00:00"}""",
            TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync();
        MuteControl mute = second.Services.GetRequiredService<MuteControl>();
        FakeAudioPlayer player = (FakeAudioPlayer)second.Services.GetRequiredService<IProcessRunner>();
        bool onBefore = mute.State.On;

        // Act
        await second.PrepareScheduledAsync();
        await mute.WaitForGateWorkAsync();

        // Assert
        AssertSkipped(second, Enum.Parse<AsRunReason>(reason));
        Assert.True(onBefore);
        Assert.False(mute.State.On);
        Assert.Equal(["set-mute", "@DEFAULT_AUDIO_SINK@", "0"], player.SinkStarts[^1].Arguments);
        Assert.False(File.Exists(second.Services.GetRequiredService<StateRootPaths>().Mute));
    }

    /// <summary>A preparation that throws before its run opens, here because the start cannot be counted, has no checkpoint left.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_Throws_DeletesTheCheckpointsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await LeaveFolderAsync(rig, ProgrammeId);
        Directory.CreateDirectory(rig.CounterPath);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertSkipped(rig, AsRunReason.WorkflowFailed);
        Assert.False(Directory.Exists(CheckpointFolder(rig)));
    }

    /// <summary>
    /// The start of the host deletes the checkpoints of every programme but the scheduled one of the present and of the next local day:
    /// the preparation for a slot shortly after midnight starts on the day before. A start with no checkpoint folder at all logs nothing.
    /// </summary>
    [Fact]
    public async Task StartAsync_LeftCheckpoints_KeepsThoseOfThePresentAndTheNextDayAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        foreach (string id in new[] { "2026-12-14", "2026-12-15", DevelopmentId, "2026-12-16", "2026-12-17" })
        {
            await LeaveFolderAsync(rig, id);
        }

        // Act
        await rig.Services.GetRequiredService<PreparationRunner>().StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["2026-12-15", "2026-12-16"], CheckpointFolders(rig));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith("Deletion of the old checkpoints failed", StringComparison.Ordinal));
    }

    /// <summary>An as-run log that cannot be read ends the deletion at the start of the host with one log line, and the host starts.</summary>
    [Fact]
    public async Task StartAsync_AsRunLogCannotBeRead_LogsAndDeletesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await LeaveFolderAsync(rig, "2026-12-14");

        // Playout reads the log in the background after the start of the host; it releases the gate when it has.
        await rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken);
        string asRun = rig.Services.GetRequiredService<StateRootPaths>().AsRun;
        Directory.CreateDirectory(Path.GetDirectoryName(asRun)!);
        using FileStream locked = new(asRun, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        // Act
        await rig.Services.GetRequiredService<PreparationRunner>().StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["Deletion of the old checkpoints failed (IOException)."], rig.Host.Logs.Messages.Where(m => m.Contains("checkpoints", StringComparison.Ordinal)));
        Assert.Equal(["2026-12-14"], CheckpointFolders(rig));
    }

    /// <summary>
    /// The start of the host keeps the checkpoints of the present day only while a start of its preparation is left and the programme has
    /// neither a running order nor a record.
    /// </summary>
    /// <param name="starts">The start count.</param>
    /// <param name="order">Whether the programme has a running order.</param>
    /// <param name="record">Whether the programme has a programme-level record.</param>
    /// <param name="kept">Whether the checkpoints are kept.</param>
    [Theory]
    [InlineData(1, false, false, true)]
    [InlineData(LastStart - 1, false, false, true)]
    [InlineData(LastStart, false, false, false)]
    [InlineData(1, true, false, false)]
    [InlineData(1, false, true, false)]
    public async Task StartAsync_CheckpointsOfThePresentDay_KeepsThemWhileAResumeIsLeftAsync(int starts, bool order, bool record, bool kept)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await LeaveFolderAsync(rig, ProgrammeId);
        await rig.Services.GetRequiredService<PreparationCounter>().WriteAsync(ProgrammeId, starts, TestContext.Current.CancellationToken);
        if (order)
        {
            await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(PlayoutRig.Order(ProgrammeRig.Window().HardOutAt), TestContext.Current.CancellationToken);
        }

        if (record)
        {
            await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, ProgrammeRig.Window().StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.Services.GetRequiredService<PreparationRunner>().StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(kept ? [ProgrammeId] : [], CheckpointFolders(rig));
    }

    /// <summary>
    /// Checkpoints that cannot be deleted are logged and stop neither the start of the host nor the preparation, which writes the running
    /// order.
    /// </summary>
    [Fact]
    public async Task StartAsync_CheckpointsCannotBeDeleted_LogsAndGoesOnAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        await LeaveFolderAsync(rig, "2026-12-14");
        await LeaveFolderAsync(rig, ProgrammeId);
        using IDisposable yesterday = BlockDeletion(CheckpointFolder(rig, "2026-12-14"));
        using IDisposable today = BlockDeletion(CheckpointFolder(rig));

        // Act
        await rig.Services.GetRequiredService<PreparationRunner>().StartAsync(TestContext.Current.CancellationToken);
        int linesOfTheStart = rig.Host.Logs.Messages.Count(m => m.StartsWith("Checkpoints of 2026-12-14 not deleted (", StringComparison.Ordinal));
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(1, linesOfTheStart);
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Checkpoints of 2026-12-15 not deleted (", StringComparison.Ordinal));
        Assert.Empty(Records(rig));
        Assert.Equal(await UninterruptedOrderAsync(), await rig.OrderTextAsync());
    }

    /// <summary>No checkpoint of a whole run holds the value of a configured secret.</summary>
    [Fact]
    public async Task Checkpoints_OfAWholeRun_HoldNoConfiguredSecretAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartRigAsync();
        IConfiguration configuration = rig.Services.GetRequiredService<IConfiguration>();
        string[] secrets =
        [
            configuration[HostSettings.ControlTokenKey]!,
            configuration[LanPageSettings.TokenKey]!,
            configuration[HostSettings.OtlpHeadersKey]!.Split('=')[1],
        ];

        // Act
        await LeaveCheckpointsAsync(rig, finished: true, starts: 1);

        // Assert
        string[] checkpoints = [.. Directory.EnumerateFiles(CheckpointFolder(rig)).Order(StringComparer.Ordinal).Select(File.ReadAllText)];
        Assert.Equal(4, checkpoints.Length);
        Assert.Contains(BriefText, checkpoints[1], StringComparison.Ordinal);
        Assert.All(secrets, secret => Assert.True(secret.Length >= 8));
        Assert.All(checkpoints, text => Assert.DoesNotContain(secrets, secret => text.Contains(secret, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Each reason for which a start does not resume the preparation that it finds gives one log line with the programme and the reason,
    /// a damaged checkpoint with the exception type too.
    /// </summary>
    /// <param name="reason">The reason.</param>
    /// <param name="line">The end of the log line.</param>
    [Theory]
    [InlineData("running_order_exists", "running_order_exists.")]
    [InlineData("programme_ended", "programme_ended.")]
    [InlineData("missed_slot", "missed_slot.")]
    [InlineData("preparation_failed", "preparation_failed.")]
    [InlineData("workflow_failed", "workflow_failed.")]
    [InlineData("no_checkpoint", "no_checkpoint.")]
    [InlineData("checkpoint_damaged", "checkpoint_damaged (JsonException).")]
    [InlineData("other_build", "other_build.")]
    public async Task PrepareScheduledAsync_DoesNotResume_LogsOneLineWithTheReasonAsync(string reason, string line)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(now: reason == "missed_slot" ? s_tooLate : ProgrammeRig.Now);
        await LeaveCheckpointsAsync(rig, finished: reason == "workflow_failed", starts: reason == "preparation_failed" ? LastStart : 1);
        switch (reason)
        {
            case "running_order_exists":
                await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(PlayoutRig.Order(ProgrammeRig.Window().HardOutAt), TestContext.Current.CancellationToken);
                break;
            case "programme_ended":
                await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, ProgrammeRig.Window().StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
                break;
            case "no_checkpoint":
                Directory.Delete(CheckpointFolder(rig), recursive: true);
                break;
            case "checkpoint_damaged":
                await ChangeNewestCheckpointAsync(rig, text => text[..(text.Length / 2)]);
                break;
            case "other_build":
                await ChangeNewestCheckpointAsync(rig, WithAnotherBuild);
                break;
        }

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(["Preparation of 2026-12-15 not resumed: " + line], rig.Host.Logs.Messages.Where(m => m.Contains("resumed", StringComparison.Ordinal)));
    }

    /// <summary>A preparation that is resumed gives one log line with the programme and the step, and none that refuses the resume.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_Resumes_LogsOneLineWithTheStepAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await LeaveCheckpointsAsync(rig, finished: false, starts: 1);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        rig.AssertResumed(step: 3);
    }

    /// <summary>
    /// The killed run and the resumed run are two traces, each with one root <c>prepare_programme</c> activity and the same
    /// <c>programme_id</c>. The day is one that no other test prepares.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_Resumes_GivesATraceOfItsOwnAsync()
    {
        // Arrange
        const string Day = "2026-12-18";
        ConcurrentQueue<Activity> roots = new();
        using ActivityListener listener = new()
        {
            ShouldListenTo = source => source.Name == "labradio.director",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "prepare_programme" && activity.GetTagItem("programme_id") as string == Day)
                {
                    roots.Enqueue(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using SemaphoreSlim hanging = new(0);
        using ProgrammeRig first = await ProgrammeRig.StartAsync(
            now: ProgrammeRig.Now.AddDays(3),
            configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => TwoSteps(id => new HangingExecutor(id, hanging))));
        Task killed = PrepareDayAsync(first);
        await hanging.WaitAsync(TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        Task resumed = PrepareDayAsync(second);
        await hanging.WaitAsync(TestContext.Current.CancellationToken);
        await second.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        await resumed.ConfigureAwait(true);
        Activity[] ofTheResume = [.. roots];
        await first.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        await killed.ConfigureAwait(true);

        // Assert
        Assert.Contains("Preparation of 2026-12-18 resumed after step 0.", second.Host.Logs.Messages);
        Activity ofTheKill = Assert.Single(roots, a => a != Assert.Single(ofTheResume));
        Assert.All(roots, a => Assert.Equal(default, a.ParentSpanId));
        Assert.NotEqual(ofTheKill.TraceId, ofTheResume[0].TraceId);

        static async Task PrepareDayAsync(ProgrammeRig rig)
        {
            await rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            await rig.Services.GetRequiredService<PreparationRunner>().PrepareScheduledAsync(new DateOnly(2026, 12, 18), TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Starts a rig with a writer host whose running order holds every segment, with the one writer reply that a run needs.</summary>
    private static async Task<ProgrammeRig> StartRigAsync()
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            adjust: v => v[ProgrammeSettings.PairsBudgetKey] = s_pairsBudget.ToString(),
            writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        rig.WriterHost.Model.Script(ModelStep.Reply(BriefText));
        return rig;
    }

    /// <summary>Starts a rig with nothing to air, on which a run may not start.</summary>
    private static Task<ProgrammeRig> StartForbiddingRunsAsync(ConcurrentQueue<bool> runs, DateTimeOffset now) =>
        ProgrammeRig.StartAsync(configure: b => ForbidRuns(b, runs), now: now);

    /// <summary>Makes the workflow builder of a host note each call and throw, so that a wrong start ends at once and is seen.</summary>
    private static void ForbidRuns(WebApplicationBuilder builder, ConcurrentQueue<bool> runs) =>
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => resumed =>
        {
            runs.Enqueue(resumed);
            throw new InvalidOperationException("No run may start.");
        });

    /// <summary>Makes the workflow builder of a host note each workflow object: its resumed flag and the start count on disk at that time.</summary>
    private static void RecordRuns(WebApplicationBuilder builder, ConcurrentQueue<(bool Resumed, int Starts)> runs) =>
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(services => resumed =>
        {
            runs.Enqueue((resumed, services.GetRequiredService<PreparationCounter>().ReadAsync(ProgrammeId, CancellationToken.None).GetAwaiter().GetResult()));
            return ProgrammeWorkflow.Build(services, resumed);
        });

    /// <summary>Makes the workflow builder of a host note how many checkpoints the programme has when a workflow object is built.</summary>
    private static void RecordCheckpoints(WebApplicationBuilder builder, string programmeId, List<int> checkpoints) =>
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(services => resumed =>
        {
            string folder = services.GetRequiredService<StateRootPaths>().ProgrammeCheckpoints(programmeId);
            checkpoints.Add(Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0);
            return ProgrammeWorkflow.Build(services, resumed);
        });

    /// <summary>
    /// Leaves what a killed preparation with nothing to air leaves: the checkpoints of a real run that the runner does not see, all of
    /// them or all but the last, and the start count.
    /// </summary>
    private static async Task LeaveCheckpointsAsync(ProgrammeRig rig, bool finished, int starts)
    {
        CheckpointStore store = rig.Services.GetRequiredService<CheckpointStore>();
        StreamingRun run = await InProcessExecution.RunStreamingAsync(
            ProgrammeWorkflow.Build(rig.Services, resumed: false), ProgrammeRig.Window(), CheckpointManager.CreateJson(store), ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await using (run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            {
                Assert.False(evt is WorkflowErrorEvent or ExecutorFailedEvent, evt.ToString());
            }
        }

        if (!finished)
        {
            File.Delete(NewestCheckpoint(rig));
        }

        Assert.Equal(finished, (await store.ReadNewestAsync(ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false))?.Finished);
        await rig.Services.GetRequiredService<PreparationCounter>().WriteAsync(ProgrammeId, starts, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Leaves what a kill at the very end of a first run would leave if its running order and its checkpoints were lost: every step has
    /// run once and its results are stored, and the next start runs every step again from the beginning.
    /// </summary>
    /// <returns>The running order of the first run.</returns>
    private static async Task<string> LeaveAWholeRunAsync(ProgrammeRig rig)
    {
        await LeaveCheckpointsAsync(rig, finished: true, starts: 1).ConfigureAwait(false);
        string order = await rig.OrderTextAsync().ConfigureAwait(false);
        File.Delete(rig.OrderPath);
        Directory.Delete(CheckpointFolder(rig), recursive: true);
        return order;
    }

    /// <summary>Leaves a checkpoint folder with one file that no resume can use.</summary>
    private static Task LeaveFolderAsync(ProgrammeRig rig, string programmeId)
    {
        string folder = Directory.CreateDirectory(CheckpointFolder(rig, programmeId)).FullName;
        return File.WriteAllTextAsync(Path.Combine(folder, LeftFile), "{}", TestContext.Current.CancellationToken);
    }

    /// <summary>Makes a folder with one file undeletable until the disposal: an open file on Windows, a folder with no write permission elsewhere.</summary>
    private static IDisposable BlockDeletion(string folder)
    {
        string file = Path.Combine(folder, LeftFile);
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.ReadOnly);
        return new Undo(() => File.SetAttributes(folder, FileAttributes.Directory));
    }

    /// <summary>Starts a development run of the rig's day as the trigger does: takes the programme gate and calls the runner.</summary>
    private static async Task<string> StartDevelopmentAsync(ProgrammeRig rig)
    {
        await rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return await rig.Services.GetRequiredService<PreparationRunner>()
            .StartDevelopmentAsync(rig.Services.GetRequiredService<ProgrammeClock>().Day(new DateOnly(2026, 12, 15)), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static (string, DateTime)[] AudioFiles(ProgrammeRig rig) =>
        [.. Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "audio")).Order(StringComparer.Ordinal).Select(f => (Path.GetFileName(f), File.GetLastWriteTimeUtc(f)))];

    /// <summary>The pair ids of the Japanese entries of a running order, in air order.</summary>
    private static string[] PairsOf(string order) =>
        [.. JsonSerializer.Deserialize<RunningOrder>(order, RecordJson.Options)!.Entries.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds)];

    private static string CheckpointFolder(ProgrammeRig rig, string programmeId = ProgrammeId) => Path.Combine(rig.Host.StateRoot, "checkpoints", programmeId);

    private static IEnumerable<string?> CheckpointFolders(ProgrammeRig rig) =>
        Directory.EnumerateDirectories(Path.Combine(rig.Host.StateRoot, "checkpoints")).Select(Path.GetFileName).Order(StringComparer.Ordinal);

    private static string NewestCheckpoint(ProgrammeRig rig) => Directory.EnumerateFiles(CheckpointFolder(rig)).Max(StringComparer.Ordinal)!;

    private static async Task ChangeNewestCheckpointAsync(ProgrammeRig rig, Func<string, string> change)
    {
        string file = NewestCheckpoint(rig);
        string text = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken).ConfigureAwait(false);
        string changed = change(text);
        Assert.NotEqual(text, changed);
        await File.WriteAllTextAsync(file, changed, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static string WithAnotherBuild(string checkpoint) => checkpoint.Replace(BuildStamp.Current, "another-build", StringComparison.Ordinal);

    private static IReadOnlyList<AsRunEntry> Records(ProgrammeRig rig) => rig.Services.GetRequiredService<AsRunReader>().RecordsOf(ProgrammeId);

    private static Task<int> StartsAsync(ProgrammeRig rig) =>
        rig.Services.GetRequiredService<PreparationCounter>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken);

    /// <summary>The running order of a preparation that nothing interrupts, on a state root of its own.</summary>
    private static async Task<string> UninterruptedOrderAsync()
    {
        using ProgrammeRig rig = await StartRigAsync().ConfigureAwait(false);
        await rig.PrepareScheduledAsync().ConfigureAwait(false);
        return await rig.OrderTextAsync().ConfigureAwait(false);
    }

    private static async Task<SegmentReason?> SegmentReasonAsync(ProgrammeRig rig, SegmentKind kind)
    {
        SegmentSummary? summary = await rig.Services.GetRequiredService<SegmentSummaryStore>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return Assert.Single(summary!.Segments, s => s.Kind == kind).Reason;
    }

    /// <summary>Checks that the programme has one record, a programme-level skip with this reason.</summary>
    private static void AssertSkipped(ProgrammeRig rig, AsRunReason reason)
    {
        AsRunEntry record = Assert.Single(Records(rig));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, reason), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(ProgrammeRig.Window().StartAt, record.ScheduledAt);
    }

    /// <summary>Checks that no workflow was built, that no start was counted and that the programme gate is free.</summary>
    private static async Task AssertNoRunAsync(ProgrammeRig rig, ConcurrentQueue<bool> runs, int starts)
    {
        Assert.Empty(runs);
        Assert.Equal(starts, await StartsAsync(rig).ConfigureAwait(false));
        Assert.True(rig.Services.GetRequiredService<ProgrammeGate>().TryTake());
    }

    /// <summary>Two steps: the first passes the start message on, the second is given.</summary>
    private static Microsoft.Agents.AI.Workflows.Workflow TwoSteps<T>(Func<string, T> last)
        where T : Executor
    {
        Func<string, string, ValueTask<PassingExecutor>> first = (id, _) => ValueTask.FromResult(new PassingExecutor(id));
        Func<string, string, ValueTask<T>> second = (id, _) => ValueTask.FromResult(last(id));
        ExecutorBinding passing = first.BindExecutor("passing");
        ExecutorBinding ending = second.BindExecutor("last");
        return new WorkflowBuilder(passing).AddEdge(passing, ending).WithOutputFrom(ending).Build();
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private sealed class PassingExecutor(string id) : Executor<PrepareProgramme, PrepareProgramme>(id)
    {
        public override ValueTask<PrepareProgramme> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(message);
    }

    /// <summary>Signals its start, then waits on the run token until the run is cancelled.</summary>
    private sealed class HangingExecutor(string id, SemaphoreSlim hanging) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            hanging.Release();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return ProgrammeOutcome.Written(message.ProgrammeId);
        }
    }

    private sealed class FailingExecutor(string id) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The step fails.");
    }
}
