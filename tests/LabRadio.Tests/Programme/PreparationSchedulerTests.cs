// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the scheduler over the blocks of the day, with the test configuration: zone <c>Etc/UTC</c>, on air 06:00–22:00, lead 15 min,
/// minimum length 2 min. The blocks of a test start at the times that it names; each one lasts until the next, the last one until 22:00.
/// </summary>
public sealed class PreparationSchedulerTests
{
    private const string FirstId = "2026-12-15T0600";
    private const string SecondId = "2026-12-15T0630";
    private const string ThirdId = "2026-12-15T0640";
    private static readonly TimeSpan s_lead = TimeSpan.FromMinutes(15);
    private static readonly string[] s_blocks = ["06:00", "06:30", "06:40"];

    /// <summary>
    /// At the planned start minus the lead (05:45) one run starts for the block, with its id, its planned start and its end, which is the
    /// start of the next block; nothing starts before, and the next block is not due.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AtPlannedStartMinusLead_StartsOneRunForTheBlockAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(At("05:00"), ["06:00", "09:30"]);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(45), TestContext.Current.CancellationToken);
        bool earlyCounter = File.Exists(CounterPath(rig, FirstId));

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(45));
        await Eventually.HoldsAsync(() => HasOrder(rig, FirstId));

        // Assert
        Assert.False(earlyCounter);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(FirstId, TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal((At("06:00"), At("09:30")), (order.StartAt, order.HardOutAt));
        Assert.Equal("""{"programme_id":"2026-12-15T0600","starts":1}""", await File.ReadAllTextAsync(CounterPath(rig, FirstId), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(CounterPath(rig, "2026-12-15T0930")));
        Assert.Single(rig.Model.Requests);
    }

    /// <summary>
    /// The run of a block starts at its time while the block before it plays, here in the middle of its first entry. Its written running
    /// order leaves that block as the one on air.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_WhileABlockPlays_StartsTheRunOfTheNextBlockAsync()
    {
        // Arrange
        ScriptedAudioPlayer? player = null;
        using ProgrammeRig rig = await StartAsync(
            At("05:44"),
            s_blocks,
            b => b.Services.AddSingleton<IAudioPlayer>(sp => player = new ScriptedAudioPlayer((FakeTimeProvider)sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(5))));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The bridge closes."));

        // The first play is the probe of the sink.
        player!.Script(ScriptedResult.Played, ScriptedResult.Held);

        // Playout has set its wait for the first block before the clock moves, else the timers below come in another order.
        await StationRig.PlayoutIdleAsync(rig.Host);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await Eventually.HoldsAsync(() => HasOrder(rig, FirstId));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Bridge closes"));

        // The time limit of the run is as long as the wait of playout for the start of the block and is set first.
        await rig.Time.WaitForTimerAsync(s_lead, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(s_lead);
        await player.WaitForHeldAsync(TestContext.Current.CancellationToken);
        bool early = File.Exists(CounterPath(rig, SecondId));

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(30), TestContext.Current.CancellationToken);
        rig.Time.Advance(At("06:15") - rig.Time.GetUtcNow());
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m.StartsWith("Preparation ended: Written", StringComparison.Ordinal)) == 2);

        // Assert
        Assert.False(early);
        Assert.True(HasOrder(rig, SecondId));
        Assert.Equal(new PlayingBlock(FirstId, HasStarted: true), rig.Services.GetRequiredService<BlockPlayer>().Current);
        AsRunEntry onAir = Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(FirstId));
        Assert.Equal((0, AsRunEvent.Started), (onAir.EntryIndex, onAir.Event));
    }

    /// <summary>
    /// Two runs go on at once. The third block that is due waits until one of them has ended, however it ends, and then its run starts.
    /// </summary>
    /// <param name="end">How the first run ends.</param>
    [Theory]
    [InlineData("written")]
    [InlineData("nothing to air")]
    [InlineData("fails")]
    [InlineData("time limit")]
    public async Task ExecuteAsync_ThirdBlockIsDue_StartsWhenARunHasEndedAsync(string end)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("06:12"), s_blocks, b => runs.Register(b.Services));
        await HandledAsync(rig, runs, FirstId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(3));
        await HandledAsync(rig, runs, SecondId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(10));
        await HandledAsync(rig, runs, ThirdId);
        IReadOnlyList<string> startedWhenDue = runs.Started;

        // Act
        switch (end)
        {
            case "written":
                await StateSeed.RunningOrderAsync(rig.Host.StateRoot, PlayoutRig.Order(At("06:30")) with { ProgrammeId = FirstId, StartAt = At("06:00") });
                runs.End(FirstId, ProgrammeOutcome.Written(FirstId));
                break;
            case "nothing to air":
                runs.End(FirstId);
                break;
            case "fails":
                runs.Fail(FirstId);
                break;
            case "time limit":
                rig.Time.Advance(TimeSpan.FromMinutes(2));
                break;
        }

        await Eventually.HoldsAsync(() => runs.Started.Contains(ThirdId));

        // Assert
        Assert.Equal([FirstId, SecondId], startedWhenDue);
        Assert.Equal([FirstId, SecondId, ThirdId], runs.Started);
        Assert.DoesNotContain(SecondId, runs.Cancelled);
    }

    /// <summary>
    /// While a development run is on, no preparation of a block starts, with both places free. The one that is due starts at the resume after
    /// the run, and keeps the next run out.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DevelopmentRunIsOn_StartsTheDueRunAfterItAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("05:40"), s_blocks, b => runs.Register(b.Services));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await PlayoutRig.StartRunAsync(control, PlayoutRig.Run("2026-12-15.1"));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(5));
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Contains($"The broadcast is paused; the preparation of {FirstId} waits for the resume."));
        IReadOnlyList<string> startedBefore = runs.Started;

        // Act
        control.EndRunBlock("2026-12-15.1");
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        await control.PauseAsync(TestContext.Current.CancellationToken);
        DevelopmentRun? again = await TryStartRunAsync(control);

        // Assert
        Assert.Null(again);
        Assert.Empty(startedBefore);
        Assert.Equal([FirstId], runs.Started);
    }

    /// <summary>A development run does not start while the preparation of a block runs, and it can when that has ended with nothing to air.</summary>
    [Fact]
    public async Task ExecuteAsync_RunOfABlockIsOn_LeavesNoRoomForADevelopmentRunAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("05:45"), s_blocks, b => runs.Register(b.Services));
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await HandledAsync(rig, runs, FirstId);

        // Act
        await control.PauseAsync(TestContext.Current.CancellationToken);
        DevelopmentRun? during = await TryStartRunAsync(control);
        runs.End(FirstId);
        DevelopmentRun? afterwards = null;
        while (afterwards is null)
        {
            await Task.Yield();
            afterwards = await TryStartRunAsync(control);
        }

        // Assert
        Assert.Null(during);
        Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(Records(rig, FirstId)).Reason);
    }

    /// <summary>The wait for a place takes nothing from the time limit of a run: the limit is the whole lead from the start of the run.</summary>
    [Fact]
    public async Task ExecuteAsync_BlockHasWaitedForAPlace_GetsTheWholeTimeLimitAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("06:12"), s_blocks, b => runs.Register(b.Services));
        await HandledAsync(rig, runs, FirstId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(3));
        await HandledAsync(rig, runs, SecondId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(10));
        await HandledAsync(rig, runs, ThirdId);
        await rig.Time.WaitForTimerAsync(s_lead, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_lead, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        // Act
        runs.End(FirstId);
        await Eventually.HoldsAsync(() => runs.Started.Contains(ThirdId));

        // Assert
        Assert.True(rig.Time.HasTimer(s_lead));
    }

    /// <summary>
    /// A block that waits for a place until it is too late for its run: it is judged when it gets the place, and gets its record with no
    /// run. Here the two runs before it do not end at their cancellation, until the test ends one.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_TooLateWhenItGetsAPlace_RecordsMissedSlotAsync()
    {
        // Arrange
        HeldRuns runs = new() { HoldsCancelled = true };
        using ProgrammeRig rig = await StartAsync(At("06:12"), ["06:00", "06:30", "06:40", "06:50"], b => runs.Register(b.Services));
        await HandledAsync(rig, runs, FirstId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(3));
        await HandledAsync(rig, runs, SecondId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(10));
        await HandledAsync(rig, runs, ThirdId);
        rig.Time.Advance(At("06:33") + TimeSpan.FromSeconds(1) - rig.Time.GetUtcNow());
        int recordsWhileItWaits = Records(rig, ThirdId).Count;

        // Act
        runs.End(FirstId);
        await Eventually.HoldsAsync(() => Records(rig, ThirdId).Count > 0 || runs.Started.Contains(ThirdId));
        runs.End(SecondId);

        // Assert
        Assert.Equal(0, recordsWhileItWaits);
        Assert.Equal(AsRunReason.MissedSlot, Assert.Single(Records(rig, ThirdId)).Reason);
        Assert.Equal([FirstId, SecondId], runs.Started);
    }

    /// <summary>
    /// When now + lead is later than the end of the block − <c>MinimumLength</c>, no run starts and one skip <c>missed_slot</c> is recorded
    /// with the planned start, also when the block has passed. The limit is 06:13 for the block that ends at 06:30 and 21:43 for the last one.
    /// </summary>
    /// <param name="programmeId">The block.</param>
    /// <param name="plannedStart">Its planned start.</param>
    /// <param name="now">The time at which the host starts.</param>
    /// <param name="missed">Whether its time for a run has passed.</param>
    [Theory]
    [InlineData(FirstId, "06:00", "06:12:59", false)]
    [InlineData(FirstId, "06:00", "06:13:00", false)]
    [InlineData(FirstId, "06:00", "06:13:01", true)]
    [InlineData(SecondId, "06:30", "21:42:59", false)]
    [InlineData(SecondId, "06:30", "21:43:00", false)]
    [InlineData(SecondId, "06:30", "21:43:01", true)]
    [InlineData(SecondId, "06:30", "23:00:00", true)]
    public async Task ExecuteAsync_AroundTheMissedSlotLimit_RecordsMissedSlotAfterItAsync(string programmeId, string plannedStart, string now, bool missed)
    {
        // Arrange
        HeldRuns runs = new();

        // Act
        using ProgrammeRig rig = await StartAsync(At(now), ["06:00", "06:30"], b => runs.Register(b.Services));
        await Eventually.HoldsAsync(() => runs.Started.Contains(programmeId) || Records(rig, programmeId).Count > 0);

        // Assert
        Assert.Equal(!missed, runs.Started.Contains(programmeId));
        Assert.Equal(!missed, File.Exists(CounterPath(rig, programmeId)));
        Assert.Equal(
            missed ? [(EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.MissedSlot, At(plannedStart))] : [],
            Records(rig, programmeId).Select(r => (r.Kind, r.Outcome!.Value, r.Reason!.Value, r.ScheduledAt)));
        Assert.Equal(missed ? 0 : 1, rig.Speech.CardRequests);
    }

    /// <summary>
    /// The blocks of the next broadcast day follow those of the present one, each at its time: here a host that starts after the three
    /// blocks of its day, which all get their record.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DayIsOver_GoesOnWithTheBlocksOfTheNextDayAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("21:50"), s_blocks, b => runs.Register(b.Services));

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes((7 * 60) + 55), TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => Records(rig, ThirdId).Count > 0);
        IReadOnlyList<string> startedToday = runs.Started;
        rig.Time.Advance(TimeSpan.FromMinutes((7 * 60) + 55));
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(30));
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);

        // Assert
        Assert.Empty(startedToday);
        Assert.All(s_blocks, start => Assert.Equal(AsRunReason.MissedSlot, Assert.Single(Records(rig, "2026-12-15T" + start.Remove(2, 1)), r => r.IsProgrammeLevel).Reason));
        Assert.Equal(["2026-12-16T0600", "2026-12-16T0630"], runs.Started);
    }

    /// <summary>An empty timetable starts nothing: the scheduler ends without a failure, and the host runs on.</summary>
    [Fact]
    public async Task ExecuteAsync_EmptyTimetable_StartsNothingAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("06:44"), [], b => runs.Register(b.Services));

        // Act
        await Scheduler(rig.Services).ExecuteTask!.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(runs.Started);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, "programmes")));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("failed", StringComparison.Ordinal));
        Assert.False(rig.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
    }

    /// <summary>
    /// A failure of one block, here because the as-run log cannot be written, is logged and gives the place back: each of the three blocks is
    /// tried, and the next day is scheduled.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_BlocksFail_LogsEachAndSchedulesTheNextDayAsync()
    {
        // Arrange & Act
        using ProgrammeRig rig = await StartAsync(
            At("21:50"),
            s_blocks,
            b =>
            {
                string asRun = Path.Combine(b.Configuration[HostSettings.StateRootKey]!, "as-run", "as-run.jsonl");
                File.Delete(asRun);
                Directory.CreateDirectory(asRun);
            });
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes((7 * 60) + 55), TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => FailureLines(rig).Length == 3);

        // Assert
        Assert.Equal(
            [
                "Scheduled preparation of 2026-12-15T0600 failed. System.UnauthorizedAccessException",
                "Scheduled preparation of 2026-12-15T0630 failed. System.UnauthorizedAccessException",
                "Scheduled preparation of 2026-12-15T0640 failed. System.UnauthorizedAccessException",
            ],
            FailureLines(rig).Select(line => line[..line.IndexOf(':', StringComparison.Ordinal)]).Order(StringComparer.Ordinal));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// With a programme-level record for the block, the host starts no run, re-runs nothing and writes no second skip; it waits for the next
    /// day.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ProgrammeLevelRecordExists_StartsNoRunAndWritesNoSecondSkipAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At("05:00"), ["06:00"], b => runs.Register(b.Services));
        await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(FirstId, At("06:00"), AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(45));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromDays(1));
        await Eventually.HoldsAsync(() => runs.Started.Contains("2026-12-16T0600"));

        // Assert
        Assert.Equal(AsRunReason.PreparationTimeout, Assert.Single(Records(rig, FirstId), r => r.IsProgrammeLevel).Reason);
        Assert.False(File.Exists(CounterPath(rig, FirstId)));
        Assert.Equal(["2026-12-16T0600"], runs.Started);
    }

    /// <summary>
    /// The host stop cancels both runs, and the scheduler ends only after both: here they end after their cancellation, one by one. The block
    /// that waits for a place gets no run. Nothing is recorded, the starts stay counted, and no failure is logged.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_HostStops_WaitsForBothRunsAndRecordsNothingAsync()
    {
        // Arrange
        HeldRuns runs = new() { HoldsCancelled = true };
        using ProgrammeRig rig = await StartAsync(At("06:12"), s_blocks, b => runs.Register(b.Services));
        await HandledAsync(rig, runs, FirstId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(3));
        await HandledAsync(rig, runs, SecondId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(10));
        await HandledAsync(rig, runs, ThirdId);
        Task loop = Scheduler(rig.Services).ExecuteTask!;

        // Act
        Task stop = rig.Host.StopAsync();
        await Eventually.HoldsAsync(() => runs.Cancelled.Count == 2);
        runs.End(SecondId);
        bool[] endedBeforeBoth = [loop.IsCompleted, stop.IsCompleted];
        runs.End(FirstId);
        await stop.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([false, false], endedBeforeBoth);
        Assert.True(loop.IsCompletedSuccessfully);
        Assert.Equal([FirstId, SecondId], runs.Started);
        Assert.All([FirstId, SecondId, ThirdId], id => Assert.Empty(Records(rig, id)));
        Assert.Equal([true, true, false], new[] { FirstId, SecondId, ThirdId }.Select(id => File.Exists(CounterPath(rig, id))));
        Assert.Empty(FailureLines(rig));
    }

    /// <summary>
    /// The host stop cancels a scheduled run through <c>ApplicationStopping</c> before it stops the scheduler; the scheduler
    /// ends as on a stop, with no failure log. A test service that stops before the scheduler waits for the scheduler's loop to end.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_HostStopsDuringTheRun_EndsWithoutAFailureLogAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(
            At("05:44"),
            s_blocks,
            b =>
            {
                b.Services.AddSingleton<StopBarrier>();
                b.Services.AddHostedService(sp => sp.GetRequiredService<StopBarrier>());
            });
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.True(rig.Services.GetRequiredService<StopBarrier>().SchedulerEnded);
        Assert.Empty(FailureLines(rig));
    }

    /// <summary>Starts a rig with the scheduler and a timetable of blocks with news and one lasting show.</summary>
    private static Task<ProgrammeRig> StartAsync(DateTimeOffset now, string[] blocks, Action<WebApplicationBuilder>? configure = null) =>
        ProgrammeRig.StartAsync(
            adjust: values =>
            {
                DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null });
                for (int index = 0; index < blocks.Length; index++)
                {
                    DirectorTestHost.AddBlock(values, index, new TimetableEntry(TimeOnly.Parse(blocks[index], CultureInfo.InvariantCulture), News: true, Pairs: false, ["show-a"], Repeats: null));
                }
            },
            configure: b =>
            {
                b.Services.AddPreparationScheduler();
                configure?.Invoke(b);
            },
            now: now);

    /// <summary>Waits until the scheduler has started the run of a due block or has said that the block waits for a place.</summary>
    private static Task HandledAsync(ProgrammeRig rig, HeldRuns runs, string programmeId) =>
        Eventually.HoldsAsync(() => runs.Started.Contains(programmeId) || rig.Host.Logs.Messages.Contains($"Two preparations run; that of {programmeId} waits until one has ended."));

    private static PreparationScheduler Scheduler(IServiceProvider services) => services.GetServices<IHostedService>().OfType<PreparationScheduler>().Single();

    private static DateTimeOffset At(string time) => new(new DateOnly(2026, 12, 15), TimeOnly.Parse(time, CultureInfo.InvariantCulture), TimeSpan.Zero);

    private static string CounterPath(ProgrammeRig rig, string programmeId) => Path.Combine(rig.Host.StateRoot, "programmes", programmeId + ".preparation.json");

    private static bool HasOrder(ProgrammeRig rig, string programmeId) => File.Exists(Path.Combine(rig.Host.StateRoot, "running-orders", programmeId + ".json"));

    private static IReadOnlyList<AsRunEntry> Records(ProgrammeRig rig, string programmeId) => rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId);

    private static string[] FailureLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith("Scheduled preparation of ", StringComparison.Ordinal))];

    /// <summary>
    /// Registered after the scheduler, so it stops first: waits for the scheduler's loop to end, which only the host stopping token
    /// can cause at that point, as the scheduler's own stop has not run yet.
    /// </summary>
    private sealed class StopBarrier(IServiceProvider services) : IHostedService
    {
        /// <summary>Gets a value indicating whether the scheduler's loop had ended when this service stopped.</summary>
        public bool SchedulerEnded { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            Task? loop = Scheduler(services).ExecuteTask;
            if (loop is not null)
            {
                await loop.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            this.SchedulerEnded = loop?.IsCompleted == true;
        }
    }

    private static Task<DevelopmentRun?> TryStartRunAsync(BroadcastControl control) =>
        control.TryStartRunAsync(() => Task.FromResult(PlayoutRig.Run("2026-12-15.1")), TestContext.Current.CancellationToken);
}
