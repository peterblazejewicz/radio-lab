// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for <see cref="PreparationRunner"/>: outcome mapping, <c>workflow_failed</c>, the backstop, SIGTERM and two runs at once.
/// </summary>
public sealed partial class PreparationRunnerTests
{
    private const string Route = "/control/prepare";
    private const string RunningOrdersFolder = "running-orders";
    private const string RunningOrderFile = "2026-12-15.json";
    private const string ErrorEventLine = "Preparation run event";
    private const string EarlyId = "2026-12-15T0700";
    private const string LateId = "2026-12-15T0730";

    /// <summary>
    /// A written outcome is returned with its programme id and writes no as-run record; a second run through the same runner completes, with an
    /// item that the first one does not hold.
    /// </summary>
    [Fact]
    public async Task RunAsync_TwoWrittenRuns_ReturnOutcomesAndWriteNoRecordAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome first = await rig.RunAsync("2026-12-15.1");
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Hall opens again"));
        ProgrammeOutcome second = await rig.RunAsync("2026-12-15.2");

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.1"), first);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15.2"), second);
        AsRunIndex reader = rig.Services.GetRequiredService<AsRunIndex>();
        Assert.Empty(reader.RecordsOf("2026-12-15.1"));
        Assert.Empty(reader.RecordsOf("2026-12-15.2"));
    }

    /// <summary>A written outcome puts its programme id on the playout channel, and playout airs that programme: a <c>started</c> and a <c>played</c> record per entry.</summary>
    [Fact]
    public async Task PrepareAsync_WrittenOutcome_IsAiredByPlayoutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        AsRunIndex reader = rig.Services.GetRequiredService<AsRunIndex>();

        // Act
        await rig.PrepareScheduledAsync();
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15T0700", TestContext.Current.CancellationToken))!;

        // The run's backstop has the same due time as playout's wait for the start and is always created first; take it without
        // advancing, so the advance waits for playout's own timer and cannot run before playout has set it.
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(15), TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
        foreach (RunningOrderEntry entry in order.Entries.SkipLast(1))
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter));
        }

        await rig.Time.AdvanceToTheLastMinuteAsync(order.HardOutAt);

        await Eventually.HoldsAsync(() => reader.RecordsOf("2026-12-15T0700").Count(r => r.Event == AsRunEvent.Ended) == order.Entries.Count);

        // Assert
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-15T0700");
        Assert.Equal(
            order.Entries.SelectMany(e => new (int?, AsRunEvent, AsRunOutcome?)[] { (e.Index, AsRunEvent.Started, null), (e.Index, AsRunEvent.Ended, AsRunOutcome.Played) }),
            records.Where(r => r.Event != AsRunEvent.Silence).Select(r => (r.EntryIndex, r.Event, r.Outcome)));
    }

    /// <summary>
    /// A development run is on from its start, here while the writer call hangs: the control has it as a block with news, sentence pairs and
    /// every lasting show, for one hour from now.
    /// </summary>
    [Fact]
    public async Task StartDevelopmentAsync_WhilePreparing_IsTheRunOfTheControlAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Act
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        Block run = Assert.Single(rig.Services.GetRequiredService<BroadcastControl>().RunBlocks);

        // Assert
        Assert.Equal(
            ("2026-12-15.1", new DateOnly(2026, 12, 15), ProgrammeRig.Now, ProgrammeRig.Now.AddHours(1)),
            (run.Id, run.BroadcastDay, run.PlannedStart, run.End));
        Assert.Equal((true, true, null, true), (run.News, run.Pairs, run.Repeats, run.Last));
        Assert.Equal(["radio-podcast-en"], run.Shows);
        Assert.True(Runner(rig).IsPreparing("2026-12-15.1"));
    }

    /// <summary>The runner tells which block is in preparation, here while the writer call hangs, and that none is after the end of the run.</summary>
    [Fact]
    public async Task IsPreparing_WhileARunGoesOn_NamesItsBlockOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        Task run = Runner(rig).PrepareAsync(rig.Scheduled, TestContext.Current.CancellationToken);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        (bool Own, bool Other) during = (Runner(rig).IsPreparing("2026-12-15T0700"), Runner(rig).IsPreparing("2026-12-15T0800"));
        await rig.Host.StopAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        Assert.Equal((true, false), during);
        Assert.False(Runner(rig).IsPreparing("2026-12-15T0700"));
    }

    /// <summary>
    /// A block that has its running order is never in preparation, not even while the runner finds that out after a restart: playout would
    /// take the block on air for a late one and air fill before the rest of its running order.
    /// </summary>
    [Fact]
    public async Task IsPreparing_BlockHasItsRunningOrder_IsNeverTrueAsync()
    {
        // Arrange
        ProgrammeRig? started = null;
        List<bool> seen = [];
        LineLogger<PreparationRunner> logger = new("Preparation of 2026-12-15T0700 not resumed: running_order_exists.", () => seen.Add(Runner(started!).IsPreparing("2026-12-15T0700")));
        using ProgrammeRig rig = started = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock, configure: b => b.Services.AddSingleton<ILogger<PreparationRunner>>(logger));
        await rig.Services.GetRequiredService<RunningOrderStore>().WriteAsync(PlayoutRig.Order(rig.Scheduled.End) with { ProgrammeId = "2026-12-15T0700" }, TestContext.Current.CancellationToken);

        // Act
        await Runner(rig).PrepareAsync(rig.Scheduled, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([false], seen);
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        foreach (string id in new[] { "2026-12-15T0700", "2026-12-15T0800" })
        {
            Task<ProgrammeOutcome> run = rig.RunAsync(id);
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(15));
            outcomes.Add(await run.WaitAsync(TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.Equal([ProgrammeOutcome.Skipped("2026-12-15T0700", AsRunReason.PreparationTimeout), ProgrammeOutcome.Skipped("2026-12-15T0800", AsRunReason.PreparationTimeout)], outcomes);
        AsRunIndex reader = rig.Services.GetRequiredService<AsRunIndex>();
        foreach (string id in new[] { "2026-12-15T0700", "2026-12-15T0800" })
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            adjust: DirectorTestHost.AddDayBlock,
            configure: b => b.Services.AddPreparationScheduler(),
            now: new DateTimeOffset(2026, 12, 15, 6, 44, 0, TimeSpan.Zero));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15T0700"));
        Assert.Equal("""{"programme_id":"2026-12-15T0700","starts":1}""", await File.ReadAllTextAsync(rig.CounterPath, TestContext.Current.CancellationToken));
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
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15.1"));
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
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>
    /// A scheduled preparation that throws while the host runs on, because its start cannot be counted, ends its programme: one
    /// <c>workflow_failed</c> record and one log line.
    /// </summary>
    [Fact]
    public async Task PrepareAsync_ThrowsWhileTheHostRuns_RecordsWorkflowFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(rig.CounterPath);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        AssertThrew(rig, "2026-12-15", scheduledAt: ProgrammeRig.Window().StartAt, rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
    }

    /// <summary>
    /// The look for the running order of a block fails, because the folder cannot be listed: the block gets its record as after a later
    /// failure, it does not count as in preparation then, and the signal tells that something changed.
    /// </summary>
    [Fact]
    public async Task PrepareAsync_RunningOrdersCannotBeListed_RecordsWorkflowFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Block block = rig.Scheduled;
        string folder = Path.Combine(rig.Host.StateRoot, RunningOrdersFolder);
        Directory.CreateDirectory(folder);
        bool? wasPreparing = null;
        rig.Host.Logs.Logged = message =>
        {
            if (message.StartsWith($"Preparation of {block.Id} failed.", StringComparison.Ordinal))
            {
                wasPreparing = Runner(rig).IsPreparing(block.Id);
            }
        };
        Task changed = rig.Services.GetRequiredService<BroadcastControl>().Changed;

        // Act
        using (DeniedRead.Of(folder))
        {
            await Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);
        }

        // Assert
        AssertThrew(rig, block.Id, block.PlannedStart, rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(block.Id));
        Assert.False(wasPreparing);
        Assert.True(changed.IsCompleted);
    }

    /// <summary>
    /// A development run that throws while the host runs on, because its workflow cannot be built, ends its programme: one
    /// <c>workflow_failed</c> record, on disk before another run can start, and one log line.
    /// </summary>
    [Fact]
    public async Task StartDevelopmentAsync_ThrowsWhileTheHostRuns_RecordsWorkflowFailedBeforeTheRunEndsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: BreakTheWorkflow);
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => control.DevelopmentRun is null);
        IReadOnlyList<AsRunEntry> records = rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15.1");

        // Assert
        AssertThrew(rig, "2026-12-15.1", scheduledAt: ProgrammeRig.Now, records);
    }

    /// <summary>The mute of a development run ends with the run, here because a step of its preparation throws.</summary>
    [Fact]
    public async Task StartDevelopmentAsync_FailsWithMuteOn_EndsMuteAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        MuteControl mute = rig.Services.GetRequiredService<MuteControl>();
        DevelopmentRun? run = await Runner(rig).StartDevelopmentAsync(ProgrammeRig.Now, 1, TimeSpan.FromHours(1), feedId: null, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        MuteChange change = await mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        runs.Fail("2026-12-15.1");
        await Eventually.HoldsAsync(() => !mute.State.On);

        // Assert
        Assert.Equal("2026-12-15.1", run?.Blocks[0].Id);
        Assert.Equal(("muted", "2026-12-15.1"), (change.Outcome, change.State.ProgrammeId));
    }

    /// <summary>
    /// One of two runs at once fails in a step or is cancelled by its time limit: it gets its own record, and the other one, which is in its
    /// news step then, ends with the running order, the checkpoints and the choices that it has when it runs alone over the same input.
    /// </summary>
    /// <param name="fails">Whether a step of the first run throws; otherwise its time limit cancels it.</param>
    /// <param name="reason">The reason of its record.</param>
    [Theory]
    [InlineData(true, "WorkflowFailed")]
    [InlineData(false, "PreparationTimeout")]
    public async Task PrepareAsync_OneOfTwoRunsFailsOrIsCancelled_TheOtherEndsAsItDoesAloneAsync(bool fails, string reason)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig pair = await StartAsync(runs);
        using ProgrammeRig single = await StartAsync(other: null);

        // Act
        PreparedFiles besideTheOther = await PrepareLateAsync(pair, runs);
        PreparedFiles alone = await PrepareLateAsync(single, other: null);

        // Assert
        AsRunIndex records = pair.Services.GetRequiredService<AsRunIndex>();
        Assert.Equal(Enum.Parse<AsRunReason>(reason), Assert.Single(records.RecordsOf(EarlyId)).Reason);
        Assert.Empty(records.RecordsOf(LateId));
        Assert.False(Directory.Exists(Path.Combine(pair.Host.StateRoot, "checkpoints", EarlyId)));
        Assert.Contains("The hall opens.", alone.Order, StringComparison.Ordinal);
        Assert.Equal(alone.Order, besideTheOther.Order);
        Assert.Equal(4, alone.Checkpoints.Length);
        Assert.Equal(alone.Checkpoints, besideTheOther.Checkpoints);
        Assert.Equal(alone.Choices, besideTheOther.Choices);

        // The first workflow of the pair is that of the run that does not end well; every other run is a real preparation.
        static async Task<ProgrammeRig> StartAsync(HeldRuns? other)
        {
            HeldRuns? next = other;
            ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(
                services => resumed => Interlocked.Exchange(ref next, null)?.Build() ?? ProgrammeWorkflow.Build(services, resumed))).ConfigureAwait(false);
            await rig.SeedEverySegmentAsync().ConfigureAwait(false);
            rig.Model.Script(ModelStep.Reply("The hall opens."));
            return rig;
        }

        async Task<PreparedFiles> PrepareLateAsync(ProgrammeRig rig, HeldRuns? other)
        {
            Task early = other is null ? Task.CompletedTask : Runner(rig).PrepareAsync(rig.Scheduled with { Id = EarlyId, End = Late(rig).PlannedStart }, TestContext.Current.CancellationToken);
            await Eventually.HoldsAsync(() => other is null || other.Started.Count == 1).ConfigureAwait(false);
            rig.Time.Advance(TimeSpan.FromMinutes(6));
            Task<ProgrammeOutcome> late;
            using (TimerHold inTheNewsStep = rig.Time.HoldNextTimer(TimeSpan.FromMinutes(10)))
            {
                late = Runner(rig).RunAsync(Late(rig), TestContext.Current.CancellationToken);
                await inTheNewsStep.WaitForTimerAsync().ConfigureAwait(false);
                if (fails)
                {
                    other?.Fail(EarlyId);
                    await early.ConfigureAwait(false);
                }

                // The time limit of the run that started 6 minutes before.
                rig.Time.Advance(TimeSpan.FromMinutes(9));
                await early.ConfigureAwait(false);
            }

            Assert.Equal(ProgrammeOutcome.Written(LateId), await late.ConfigureAwait(false));
            string checkpoints = Path.Combine(rig.Host.StateRoot, "checkpoints", LateId);
            return new PreparedFiles(
                await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, LateId + ".json"), TestContext.Current.CancellationToken).ConfigureAwait(false),
                [.. Directory.GetFiles(checkpoints, "*-*.json").Order(StringComparer.Ordinal).Select(ReadCheckpoint)],
                await File.ReadAllTextAsync(Path.Combine(checkpoints, "choices.json"), TestContext.Current.CancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>
    /// A programme whose preparation runs is not started a second time, nor a third time. The refused start changes nothing of the active
    /// run, here its last allowed one: no record, no deleted or added file, the same start count, and what the run chose stays held. When the
    /// run has ended, its id is free again.
    /// </summary>
    [Fact]
    public async Task PrepareAsync_ProgrammeIsInPreparation_RefusesTheSecondStartAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        Block block = rig.Scheduled with { Id = EarlyId };
        PreparationCounter counter = rig.Services.GetRequiredService<PreparationCounter>();
        await counter.WriteAsync(EarlyId, 4, TestContext.Current.CancellationToken);
        Task active = Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        await reservations.ChooseAsync(block, (_, own) => Task.FromResult((own with { Items = ["https://feed.example/a"] }, true)), TestContext.Current.CancellationToken);
        string folder = Path.Combine(rig.Host.StateRoot, "checkpoints", EarlyId);
        string[] before = [.. Directory.GetFiles(folder).Order(StringComparer.Ordinal)];

        // Act
        await Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);
        await Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(active.IsCompleted);
        Assert.Equal([EarlyId], runs.Started);
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(EarlyId));
        Assert.Equal(2, before.Length);
        Assert.Equal(before, Directory.GetFiles(folder).Order(StringComparer.Ordinal));
        Assert.Equal(5, await counter.ReadAsync(EarlyId, TestContext.Current.CancellationToken));
        Assert.Equal(
            ["https://feed.example/a"],
            await reservations.ChooseAsync(rig.Scheduled with { Id = LateId }, (held, own) => Task.FromResult((own, held.Items)), TestContext.Current.CancellationToken));
        Assert.Equal(2, rig.Host.Logs.Messages.Count(m => m == "Preparation of 2026-12-15T0700 not started: it runs already."));
        runs.End(EarlyId);
        await active.ConfigureAwait(true);
        await Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);
        Assert.Contains("Preparation of 2026-12-15T0700 not resumed: programme_ended.", rig.Host.Logs.Messages);
    }

    /// <summary>The signal at the end of a preparation comes when it has ended: whoever looks at it then finds it at work no more.</summary>
    [Fact]
    public async Task PrepareAsync_Ends_SignalsItAfterwardsAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        Task active = Runner(rig).PrepareAsync(rig.Scheduled with { Id = EarlyId }, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        bool before = Runner(rig).IsPreparing(EarlyId);
        Task changed = rig.Services.GetRequiredService<BroadcastControl>().Changed;

        // Act
        runs.End(EarlyId);
        await changed.ConfigureAwait(true);

        // Assert
        Assert.True(before);
        Assert.False(Runner(rig).IsPreparing(EarlyId));
        await active.ConfigureAwait(true);
    }

    /// <summary>The end of a development run ends that run only: a later one stays on.</summary>
    [Fact]
    public async Task EndRunBlock_AnotherRunIsOn_LeavesItOnAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await PlayoutRig.StartRunAsync(control, PlayoutRig.Run("2026-12-15.2"));

        // Act
        control.EndRunBlock("2026-12-15.1");

        // Assert
        Assert.Equal("2026-12-15.2", control.DevelopmentRun?.Blocks[0].Id);
    }

    /// <summary>Two runs at once have a time limit each, the preparation lead from the start of the run: the later one goes on after the end of the first.</summary>
    [Fact]
    public async Task PrepareAsync_TwoRunsAtOnce_EachHasItsOwnTimeLimitAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        Task early = Runner(rig).PrepareAsync(rig.Scheduled with { Id = EarlyId }, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        Task late = Runner(rig).PrepareAsync(Late(rig), TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(10));
        await early.ConfigureAwait(true);
        (bool Ended, int Records) lateAfterTheFirstLimit = (late.IsCompleted, rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(LateId).Count);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await late.ConfigureAwait(true);

        // Assert
        Assert.Equal((false, 0), lateAfterTheFirstLimit);
        Assert.Equal([EarlyId, LateId], runs.Cancelled);
        AsRunIndex records = rig.Services.GetRequiredService<AsRunIndex>();
        Assert.All([EarlyId, LateId], id => Assert.Equal(AsRunReason.PreparationTimeout, Assert.Single(records.RecordsOf(id)).Reason));
    }

    /// <summary>
    /// A run that starts while another one goes on leaves the states of the personas, which show the work of both; the next run with no other
    /// one beside it resets them.
    /// </summary>
    [Fact]
    public async Task PrepareAsync_AnotherRunIsActive_KeepsTheStatesOfThePersonasAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        NewsroomStatus status = rig.Services.GetRequiredService<NewsroomStatus>();
        Task early = Runner(rig).PrepareAsync(rig.Scheduled with { Id = EarlyId }, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        using (PersonaWork work = status.Begin(PersonaId.Voice))
        {
            work.Add(3);
            work.Done();
        }

        // Act
        Task late = Runner(rig).PrepareAsync(Late(rig), TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        PersonaState besideTheOther = VoiceOf(status);
        runs.End(EarlyId);
        runs.End(LateId);
        await Task.WhenAll(early, late);
        Task alone = Runner(rig).PrepareAsync(rig.Scheduled with { Id = "2026-12-15T0800" }, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 3);
        PersonaState besideNone = VoiceOf(status);
        runs.End("2026-12-15T0800");
        await alone.ConfigureAwait(true);

        // Assert
        Assert.Equal((WorkState.Done, 3), (besideTheOther.State, besideTheOther.Count));
        Assert.Equal((WorkState.Waiting, 0), (besideNone.State, besideNone.Count));

        static PersonaState VoiceOf(NewsroomStatus status) => Assert.Single(NewsroomChanges.Present(status), s => s.Id == PersonaId.Voice);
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
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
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
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>
    /// A failed preparation whose record cannot be written, because the as-run log is locked, lets the exception leave; its checkpoints go and
    /// what its block chose is free for another block.
    /// </summary>
    [Fact]
    public async Task PrepareAsync_FailureCannotBeRecorded_ReleasesTheChoicesAndDeletesTheCheckpointsAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: b => runs.Register(b.Services));
        Block block = rig.Scheduled with { Id = EarlyId };
        Task active = Runner(rig).PrepareAsync(block, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        Reservations reservations = rig.Services.GetRequiredService<Reservations>();
        await reservations.ChooseAsync(block, (_, own) => Task.FromResult((own with { Items = ["https://feed.example/a"] }, true)), TestContext.Current.CancellationToken);
        string asRun = rig.Services.GetRequiredService<StateRootPaths>().AsRun;
        Directory.CreateDirectory(Path.GetDirectoryName(asRun)!);

        // Act
        using (new FileStream(asRun, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            runs.Fail(EarlyId);
            await Assert.ThrowsAsync<IOException>(() => active);
        }

        // Assert
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, "checkpoints", EarlyId)));
        Assert.Empty(await reservations.ChooseAsync(Late(rig), (held, own) => Task.FromResult((own, held.Items)), TestContext.Current.CancellationToken));
        Assert.Empty(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(EarlyId));
    }

    /// <summary>
    /// A block that is too late when its preparation can start records <c>paused</c> when the broadcast was paused at the end of the block or
    /// at the moment when that preparation was due, 06:45 here, and <c>missed_slot</c> else. A block of a development run that has passed
    /// records <c>missed_slot</c> also after a pause.
    /// </summary>
    /// <param name="programmeId">The id of the block.</param>
    /// <param name="pausedAt">The start of the pause.</param>
    /// <param name="resumedAt">Its end.</param>
    /// <param name="preparedAt">The time of the preparation.</param>
    /// <param name="reason">The recorded reason.</param>
    [Theory]
    [InlineData(EarlyId, "06:30", "21:44", "21:44", "paused")]
    [InlineData(EarlyId, "06:30", "06:50", "21:44", "paused")]
    [InlineData(EarlyId, "06:46", "22:05", "22:05", "paused")]
    [InlineData(EarlyId, "06:30", "06:44", "21:44", "missed_slot")]
    [InlineData(EarlyId, "06:46", "21:44", "21:44", "missed_slot")]
    [InlineData("2026-12-15.1", "06:30", "22:05", "22:05", "missed_slot")]
    public async Task PrepareAsync_TooLateAfterAPause_RecordsTheReasonOfThePauseAsync(string programmeId, string pausedAt, string resumedAt, string preparedAt, string reason)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock, now: At("06:00"));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        rig.Time.SetUtcNow(At(pausedAt));
        await control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(At(resumedAt));
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(At(preparedAt));

        // Act
        await Runner(rig).PrepareAsync(rig.Scheduled with { Id = programmeId }, TestContext.Current.CancellationToken);

        // Assert
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId), r => r.Event != AsRunEvent.Silence);
        Assert.Equal(reason, RecordJson.NameOf(record.Reason!.Value));

        static DateTimeOffset At(string time) => new(new DateOnly(2026, 12, 15), TimeOnly.Parse(time, CultureInfo.InvariantCulture), TimeSpan.Zero);
    }

    private static PreparationRunner Runner(ProgrammeRig rig) => rig.Services.GetRequiredService<PreparationRunner>();

    /// <summary>The scheduled programme with the id and the start of the later one of two blocks.</summary>
    private static Block Late(ProgrammeRig rig) => rig.Scheduled with { Id = LateId, PlannedStart = rig.Scheduled.PlannedStart.AddMinutes(30) };

    /// <summary>A checkpoint without its random ids. The two branches end in any order, so their messages to the next step are sorted.</summary>
    private static string ReadCheckpoint(string file)
    {
        JsonNode checkpoint = JsonNode.Parse(RandomId().Replace(File.ReadAllText(file), "<id>"))!;
        JsonNode queues = checkpoint["checkpoint"]!["runnerData"]!["queuedMessages"]!;
        if (queues["running-order"] is JsonArray messages)
        {
            queues["running-order"] = new JsonArray([.. messages.Select(m => m!.DeepClone()).OrderBy(m => m.ToJsonString(), StringComparer.Ordinal)]);
        }

        return checkpoint.ToJsonString();
    }

    /// <summary>The random ids in a checkpoint, with and without hyphens.</summary>
    [GeneratedRegex("[0-9a-f]{8}-?([0-9a-f]{4}-?){3}[0-9a-f]{12}")]
    private static partial Regex RandomId();

    /// <summary>Makes the workflow of every run unbuildable.</summary>
    private static void BreakTheWorkflow(WebApplicationBuilder builder) =>
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ => throw new InvalidOperationException("no workflow"));

    /// <summary>Checks the one record and the one log line of a preparation that threw.</summary>
    private static void AssertThrew(ProgrammeRig rig, string programmeId, DateTimeOffset scheduledAt, IReadOnlyList<AsRunEntry> records)
    {
        AsRunEntry record = Assert.Single(records);
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.WorkflowFailed), (record.Kind, record.Outcome, record.Reason));
        Assert.Equal(scheduledAt, record.ScheduledAt);
        Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith($"Preparation of {programmeId} failed.", StringComparison.Ordinal));
    }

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

    /// <summary>What a run leaves: its running order, its checkpoints in order without their random ids, and its choice file.</summary>
    private sealed record PreparedFiles(string Order, string[] Checkpoints, string Choices);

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
