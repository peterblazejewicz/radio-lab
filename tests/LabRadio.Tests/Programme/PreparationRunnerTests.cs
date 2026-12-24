// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for <see cref="PreparationRunner"/>: outcome mapping, <c>workflow_failed</c>, the backstop and SIGTERM.</summary>
public sealed class PreparationRunnerTests
{
    private const string Route = "/control/prepare";
    private const string RunningOrdersFolder = "running-orders";
    private const string RunningOrderFile = "2026-12-15.json";
    private const string ErrorEventLine = "Preparation run event";

    /// <summary>A written outcome is returned with its programme id and writes no as-run record; a second run through the same runner completes.</summary>
    [Fact]
    public async Task RunAsync_TwoWrittenRuns_ReturnOutcomesAndWriteNoRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome first = await rig.RunAsync("2026-12-15.1");
        ProgrammeOutcome second = await rig.RunAsync("2026-12-15.2");

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), first);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), second);
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();
        Assert.Empty(reader.RecordsOf("2026-12-15.1"));
        Assert.Empty(reader.RecordsOf("2026-12-15.2"));
    }

    /// <summary>A written outcome puts its programme id on the playout channel, and playout airs that programme: a <c>started</c> and a <c>played</c> record per entry.</summary>
    [Fact]
    public async Task RunAsync_WrittenOutcome_IsAiredByPlayoutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;

        // The run's backstop has the same due time as playout's wait for the start and is always created first; take it without
        // advancing, so the advance waits for playout's own timer and cannot run before playout has set it.
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        foreach (RunningOrderEntry entry in order.Entries.SkipLast(1))
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter));
        }

        await Eventually.HoldsAsync(() => reader.RecordsOf("2026-12-15").Count(r => r.Event == AsRunEvent.Ended) == order.Entries.Count);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15");
        Assert.Equal(
            order.Entries.SelectMany(e => new (int?, AsRunEvent, AsRunOutcome?)[] { (e.Index, AsRunEvent.Started, null), (e.Index, AsRunEvent.Ended, AsRunOutcome.Played) }),
            records.Select(r => (r.EntryIndex, r.Event, r.Outcome)));
    }

    /// <summary>The runner holds the gate as <c>preparing</c> from its start, here while the writer call hangs.</summary>
    [Fact]
    public async Task RunAsync_WhilePreparing_HoldsPreparingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        ProgrammeGate gate = rig.Services.GetRequiredService<ProgrammeGate>();
        Task<ProgrammeOutcome> run = rig.RunAsync(cancellationToken: CancellationToken.None);

        // Act
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        ProgrammeGateHolder? holder = gate.Current;
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(new ProgrammeGateHolder("2026-12-15", ProgrammePhase.Preparing), holder);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A written run hands the programme to playout and leaves the gate held as <c>waiting_to_air</c> before <c>start_at</c>.</summary>
    [Fact]
    public async Task RunAsync_Written_HoldsWaitingToAirAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        ProgrammeGate gate = rig.Services.GetRequiredService<ProgrammeGate>();

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(new ProgrammeGateHolder("2026-12-15", ProgrammePhase.WaitingToAir), gate.Current);
    }

    /// <summary>A skipped outcome records its reason as one programme-level record.</summary>
    [Fact]
    public async Task RunAsync_Skipped_RecordsOneProgrammeLevelRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.ContentOmitted), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(ProgrammeRig.Window().StartAt, record.ScheduledAt);
    }

    /// <summary>A run that ends with an error event, or with no output, records <c>workflow_failed</c>.</summary>
    /// <param name="throws">Whether the only executor throws; otherwise it yields no output.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_ErrorEventOrNoOutput_RecordsWorkflowFailedAsync(bool throws)
    {
        // Arrange
        ExecutorBinding only = throws ? new ThrowingExecutor().BindExecutor() : new SilentExecutor().BindExecutor();
        Microsoft.Agents.AI.Workflows.Workflow broken = new WorkflowBuilder(only).WithOutputFrom(only).Build();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => broken));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.WorkflowFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal(AsRunReason.WorkflowFailed, record.Reason);
    }

    /// <summary>
    /// A <c>RunningOrderExecutor</c> run with no programme window in workflow state ends as a skipped outcome, and the runner
    /// records <c>running_order_failed</c> under its own programme id.
    /// </summary>
    [Fact]
    public async Task RunAsync_RunningOrderWithoutWindow_RecordsRunningOrderFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => _ =>
        {
            ExecutorBinding start = new ReadySegmentExecutor().BindExecutor();
            ExecutorBinding pairs = new OmittedPairsExecutor().BindExecutor();
            ExecutorBinding podcast = new OmittedPodcastExecutor().BindExecutor();
            Func<string, string, ValueTask<RunningOrderExecutor>> factory = (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<RunningOrderExecutor>(sp, id));
            ExecutorBinding runningOrder = factory.BindExecutor("running-order");
            return new WorkflowBuilder(start)
                .AddEdge(start, pairs)
                .AddEdge(start, podcast)
                .AddEdge(start, runningOrder)
                .AddEdge(pairs, runningOrder)
                .AddEdge(podcast, runningOrder)
                .WithOutputFrom(runningOrder)
                .Build();
        }));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.RunningOrderFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal(AsRunReason.RunningOrderFailed, record.Reason);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>
    /// Pairs withheld: a workflow with a news, a pairs and a podcast branch whose pairs executor emits nothing writes no running order;
    /// the programme is recorded <c>skipped</c>, <c>workflow_failed</c>, with no workflow error event.
    /// </summary>
    [Fact]
    public async Task RunAsync_PairsResultWithheld_RecordsWorkflowFailedWithoutErrorEventAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => _ =>
        {
            ExecutorBinding select = Factory<SelectExecutor>(sp).BindExecutor("select");
            ExecutorBinding news = Factory<NewsExecutor>(sp, false).BindExecutor("news");
            ExecutorBinding pairs = new SilentPairsExecutor().BindExecutor();
            ExecutorBinding podcast = new OmittedPodcastExecutor().BindExecutor();
            ExecutorBinding runningOrder = Factory<RunningOrderExecutor>(sp).BindExecutor("running-order");
            return new WorkflowBuilder(select)
                .AddEdge(select, news)
                .AddEdge(news, pairs)
                .AddEdge(news, podcast)
                .AddEdge(news, runningOrder)
                .AddEdge(pairs, runningOrder)
                .AddEdge(podcast, runningOrder)
                .WithOutputFrom(runningOrder)
                .Build();
        }));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.WorkflowFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith(ErrorEventLine, StringComparison.Ordinal));
    }

    /// <summary>
    /// All three omitted: with no feed item, no pair pool and no episode store the runner records one programme-level
    /// <c>content_omitted</c>, writes no running order and makes no <c>speak</c> call; no record holds <c>news_omitted</c>.
    /// </summary>
    [Fact]
    public async Task RunAsync_NewsPairsAndPodcastOmitted_RecordsContentOmittedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        await rig.RunAsync();

        // Assert
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped), (record.Kind, record.Outcome));
        Assert.Equal("content_omitted", JsonSerializer.Serialize(record.Reason, RecordJson.Options).Trim('"'));
        Assert.DoesNotContain("news_omitted", await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, "as-run", "as-run.jsonl"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>
    /// A run past its backstop, now + <c>PreparationLead</c> (15 min) set on every start, is cancelled,
    /// writes no running order and records <c>preparation_timeout</c>; two runs each get their own backstop.
    /// </summary>
    [Fact]
    public async Task RunAsync_PastItsBackstop_IsCancelledAndRecordsPreparationTimeoutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => Single((id, _) => new HangingExecutor(id))));
        List<ProgrammeOutcome> outcomes = [];

        // Act
        foreach (string id in new[] { "2026-12-15.1", "2026-12-15.2" })
        {
            Task<ProgrammeOutcome> run = rig.RunAsync(id);
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
            outcomes.Add(await run.WaitAsync(TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.Equal([ProgrammeOutcome.Skipped("2026-12-15.1", AsRunReason.PreparationTimeout), ProgrammeOutcome.Skipped("2026-12-15.2", AsRunReason.PreparationTimeout)], outcomes);
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();
        foreach (string id in new[] { "2026-12-15.1", "2026-12-15.2" })
        {
            AsRunEntry record = Assert.Single(reader.RecordsOf(id));
            Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout), (record.Kind, record.Outcome, record.Reason));
        }

        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>
    /// When the backstop fires while the last executor runs, that executor still ends with <c>running_order_failed</c> (its budget and the
    /// run token are both cancelled); the host has stopped reading the stream, so it records exactly one programme-level record,
    /// <c>preparation_timeout</c>.
    /// </summary>
    [Fact]
    public async Task RunAsync_BackstopFiresWhileLastExecutorFails_RecordsOnlyPreparationTimeoutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => Single((id, _) => new FailsOnCancelExecutor(id))));

        // Act
        Task<ProgrammeOutcome> run = rig.RunAsync();
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        ProgrammeOutcome outcome = await run.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.PreparationTimeout), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal(AsRunReason.PreparationTimeout, record.Reason);
    }

    /// <summary>
    /// SIGTERM during preparation: stopping the host during a scheduled preparation cancels the run, which writes no
    /// running order and no as-run record; the preparation counter written before the run stays, so a restart counts it.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringScheduledPreparation_WritesNoRunningOrderAndNoRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddPreparationScheduler(), now: new DateTimeOffset(2026, 12, 15, 6, 44, 0, TimeSpan.Zero));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
        Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal("""{"programme_id":"2026-12-15","starts":1}""", await File.ReadAllTextAsync(rig.CounterPath, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Stopping the host during the preparation of a triggered run cancels it through <c>ApplicationStopping</c>; the host stop
    /// returns only after the run's task ended (its last log line is written); no running order and no record.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringTriggeredPreparation_WaitsForTheRunAndWritesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains("Development run 2026-12-15.1 cancelled by the host stop.", rig.Host.Logs.Messages);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, "2026-12-15.1.json")));
        Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15.1"));
    }

    /// <summary>
    /// A card request that never answers ends at the download timeout (60 s here) on the time provider: the speech host is not ready,
    /// the run takes the speech-down fallbacks with no writer call, and with no last good bulletin and no pair pool it ends
    /// <c>content_omitted</c>.
    /// </summary>
    [Fact]
    public async Task RunAsync_ReadinessCheckHangs_EndsAtTheDownloadTimeoutAsNotReadyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust: v =>
        {
            v[DirectorSettings.CallBudgetKey] = "00:01:30";
            v[DirectorSettings.DownloadTimeoutKey] = "00:01:00";
            v[ProgrammeSettings.PairsBudgetKey] = "00:01:31";
        });
        rig.Speech.CardHangs = true;
        Task<ProgrammeOutcome> run = rig.RunAsync();
        await Eventually.HoldsAsync(() => rig.Speech.CardRequests == 1);

        // Act
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        ProgrammeOutcome outcome = await run.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        Assert.Empty(rig.Model.Requests);
        Assert.Contains("Speech host not ready (TaskCanceledException).", rig.Host.Logs.Messages);
    }

    /// <summary>
    /// The host stop cancels a run whose caller token stays uncancelled; the run throws <see cref="OperationCanceledException"/>
    /// and writes no record and no running order.
    /// </summary>
    [Fact]
    public async Task RunAsync_HostStopsWithCallerTokenUncancelled_ThrowsAndWritesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        Task<ProgrammeOutcome> run = rig.RunAsync(cancellationToken: CancellationToken.None);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TestContext.Current.CancellationToken));
        Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>
    /// A preparation that throws while the host runs on (the start count of the scheduled one cannot be written, the workflow of the
    /// development one cannot be built) ends its programme: one <c>workflow_failed</c> record, on disk before the programme gate is
    /// released, and one log line.
    /// </summary>
    /// <param name="development">Whether the preparation is a development run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prepare_ThrowsWhileTheHostRuns_RecordsWorkflowFailedBeforeTheGateIsReleasedAsync(bool development)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b =>
        {
            BlockTheStartCount(b);
            if (development)
            {
                b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => throw new InvalidOperationException("no workflow"));
            }
        });
        string programmeId = development ? "2026-12-15.1" : "2026-12-15";
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();
        TaskCompletionSource<IReadOnlyList<AsRunEntry>> atRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Services.GetRequiredService<ProgrammeGate>().OnHolderChanged(holder =>
        {
            // The gate gives this notice inside its release.
            if (holder is null)
            {
                atRelease.TrySetResult(reader.RecordsOf(programmeId));
            }
        });

        // Act
        if (development)
        {
            using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        }
        else
        {
            await rig.PrepareScheduledAsync();
            Assert.True(atRelease.Task.IsCompleted, "The gate was released with no notice.");
        }

        AsRunEntry record = Assert.Single(await atRelease.Task.WaitAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(development ? ProgrammeRig.Now : ProgrammeRig.Window().StartAt, record.ScheduledAt);
        Assert.Single(reader.RecordsOf(programmeId));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith($"Preparation of {programmeId} failed.", StringComparison.Ordinal));
    }

    /// <summary>Mute kept on across a restart ends with the programme whose preparation then throws.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_ThrowsWithMuteOn_EndsMuteAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b =>
        {
            BlockTheStartCount(b);
            string playout = Path.Combine(b.Configuration[HostSettings.StateRootKey]!, "playout");
            Directory.CreateDirectory(playout);
            File.WriteAllText(Path.Combine(playout, "mute.json"), """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T06:40:00+00:00"}""");
        });
        MuteControl mute = rig.Services.GetRequiredService<MuteControl>();
        bool onBefore = mute.State.On;

        // Act
        await rig.PrepareScheduledAsync();
        await mute.WaitForGateWorkAsync();

        // Assert
        Assert.True(onBefore);
        Assert.False(mute.State.On);
    }

    /// <summary>A scheduled preparation that the host stop ends writes no record, while the token of its caller is not cancelled.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_HostStops_ThrowsAndWritesNoRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        Task preparation = rig.PrepareScheduledAsync();
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preparation.WaitAsync(TestContext.Current.CancellationToken));
        Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
    }

    /// <summary>
    /// The host stop waits for a triggered run's task. An executor that, once cancelled, blocks until the test releases it keeps
    /// the host stop and the runner's own stop from completing; after the release the stop completes. The run cannot end before the
    /// release, so a stop that is complete before it did not wait for the run.
    /// </summary>
    [Fact]
    public async Task StopAsync_TriggeredRunBlocksAfterCancel_CompletesOnlyAfterTheRunEndsAsync()
    {
        // Arrange
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => Single((id, _) => new BlockingExecutor(id, started, cancelled, release))));
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();

        // Act
        Task stop = rig.Host.StopAsync();
        await cancelled.Task.WaitAsync(TestContext.Current.CancellationToken);
        Task runnerStop = runner.StopAsync(TestContext.Current.CancellationToken);
        bool stoppedWhileBlocked = stop.IsCompleted || runnerStop.IsCompleted;
        release.SetResult();
        await stop.WaitAsync(TestContext.Current.CancellationToken);
        await runnerStop.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(stoppedWhileBlocked);
        Assert.Contains("Development run 2026-12-15.1 cancelled by the host stop.", rig.Host.Logs.Messages);
    }

    /// <summary>
    /// Slots never fill, hanging branch: with the edges that a ready news result takes in the programme workflow and a podcast branch
    /// that never answers, the run ends at the backstop, <c>preparation_timeout</c>, writes no running order and has cancelled the branch.
    /// </summary>
    [Fact]
    public async Task RunAsync_PodcastBranchHangs_EndsAtTheBackstopWithPreparationTimeoutAsync()
    {
        // Arrange
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => _ => ProgrammeEdges(sp, new HangingPodcastExecutor(started, cancelled).BindExecutor())));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        Task<ProgrammeOutcome> run = rig.RunAsync();
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        ProgrammeOutcome outcome = await run.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.PreparationTimeout), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.PreparationTimeout), (record.Kind, record.Outcome, record.Reason));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));

        // The run ends only after its executors return, so a branch that hung until the cancellation has signalled it.
        Assert.True(cancelled.Task.IsCompleted);
    }

    /// <summary>
    /// Slots never fill, silent branch: with the edges that a ready news result takes in the programme workflow and a podcast branch
    /// that returns without sending, the run ends idle at once, <c>workflow_failed</c>, without the backstop, and writes no running order.
    /// </summary>
    [Fact]
    public async Task RunAsync_PodcastBranchReturnsWithoutSending_EndsIdleWithWorkflowFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => _ => ProgrammeEdges(sp, new SilentPodcastExecutor().BindExecutor())));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync().WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.WorkflowFailed), outcome);
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>Puts a folder at the path of the day's start count before the host starts, so the count cannot be written.</summary>
    private static void BlockTheStartCount(WebApplicationBuilder builder) =>
        Directory.CreateDirectory(Path.Combine(builder.Configuration[HostSettings.StateRootKey]!, "programmes", "2026-12-15.preparation.json"));

    /// <summary>A workflow of one executor, bound by a factory so that it can run more than once.</summary>
    private static Microsoft.Agents.AI.Workflows.Workflow Single<T>(Func<string, string, T> create)
        where T : Executor
    {
        Func<string, string, ValueTask<T>> factory = (id, sessionId) => ValueTask.FromResult(create(id, sessionId));
        ExecutorBinding only = factory.BindExecutor("only");
        return new WorkflowBuilder(only).WithOutputFrom(only).Build();
    }

    private static Func<string, string, ValueTask<T>> Factory<T>(IServiceProvider services, params object[] arguments)
        where T : Executor =>
        (id, _) => ValueTask.FromResult(ActivatorUtilities.CreateInstance<T>(services, [id, .. arguments]));

    /// <summary>
    /// The edges that a ready news result takes in the programme workflow, with the given podcast branch: fan-out from news; news and
    /// both branches to the running order.
    /// </summary>
    private static Microsoft.Agents.AI.Workflows.Workflow ProgrammeEdges(IServiceProvider services, ExecutorBinding podcast)
    {
        ExecutorBinding select = Factory<SelectExecutor>(services).BindExecutor("select");
        ExecutorBinding news = Factory<NewsExecutor>(services, false).BindExecutor("news");
        ExecutorBinding pairs = new OmittedPairsExecutor().BindExecutor();
        ExecutorBinding runningOrder = Factory<RunningOrderExecutor>(services).BindExecutor("running-order");
        return new WorkflowBuilder(select)
            .AddEdge(select, news)
            .AddFanOutEdge(news, [pairs, podcast])
            .AddEdge(news, runningOrder)
            .AddEdge(pairs, runningOrder)
            .AddEdge(podcast, runningOrder)
            .WithOutputFrom(runningOrder)
            .Build();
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

    /// <summary>Sends an omitted pairs segment for any segment it gets.</summary>
    private sealed class OmittedPairsExecutor() : Executor<SegmentResult, SegmentResult>("omitted-pairs")
    {
        public override ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SegmentResult(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []));
    }

    /// <summary>Sends an omitted podcast segment for any segment it gets.</summary>
    private sealed class OmittedPodcastExecutor() : Executor<SegmentResult, SegmentResult>("omitted-podcast")
    {
        public override ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []));
    }

    /// <summary>Takes the news segment and emits nothing, so the pairs slot of the running order stays empty.</summary>
    private sealed class SilentPairsExecutor() : Executor<SegmentResult>("pairs")
    {
        public override ValueTask HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Takes the news segment, signals its start and then waits on the run token until the run is cancelled; signals the
    /// cancellation and lets it propagate.
    /// </summary>
    private sealed class HangingPodcastExecutor(TaskCompletionSource started, TaskCompletionSource cancelled) : Executor<SegmentResult, SegmentResult>("hanging-podcast")
    {
        public override async ValueTask<SegmentResult> HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }

            return new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []);
        }
    }

    /// <summary>Takes the news segment and emits nothing, so the podcast slot of the running order stays empty.</summary>
    private sealed class SilentPodcastExecutor() : Executor<SegmentResult>("silent-podcast")
    {
        public override ValueTask HandleAsync(SegmentResult message, IWorkflowContext context, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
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

    /// <summary>Waits on the run token until the run is cancelled.</summary>
    private sealed class HangingExecutor(string id) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return ProgrammeOutcome.Written(message.ProgrammeId);
        }
    }

    /// <summary>Ends as <c>RunningOrderExecutor</c> does when its budget and the run token are both cancelled: <c>running_order_failed</c>.</summary>
    private sealed class FailsOnCancelExecutor(string id) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Both tokens are cancelled: the executor reports a failure instead of propagating.
            }

            return ProgrammeOutcome.Skipped(message.ProgrammeId, AsRunReason.RunningOrderFailed);
        }
    }

    /// <summary>Signals its start; once cancelled, signals that and blocks until the test releases it, then ends skipped.</summary>
    private sealed class BlockingExecutor(string id, TaskCompletionSource started, TaskCompletionSource cancelled, TaskCompletionSource release)
        : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                await release.Task.ConfigureAwait(false);
            }

            return ProgrammeOutcome.Skipped(message.ProgrammeId, AsRunReason.RunningOrderFailed);
        }
    }
}
