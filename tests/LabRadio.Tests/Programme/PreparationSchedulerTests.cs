// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the daily scheduler (US4 scenarios 1, 5 and 6, FR-033, FR-037, SC-008 cases 1 and 4, SC-019; research.md R23), with the
/// test configuration: zone <c>Etc/UTC</c>, on air 06:00–22:00, slot 07:00, lead 15 min, minimum length 2 min.
/// </summary>
public sealed class PreparationSchedulerTests
{
    private const string ProgrammeId = "2026-12-15";
    private const string WaitsForGate = "The programme gate is held; the scheduled preparation waits.";
    private static readonly DateTimeOffset s_slot = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_hardOut = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_waitLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Scenario 1: at the slot time minus the lead (06:45) one run starts for the day's <c>programme_id</c>, with its <c>start_at</c> and
    /// <c>hard_out_at</c>; nothing starts before.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AtSlotMinusLead_StartsOneRunForTheDayAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(45)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        bool earlyCounter = File.Exists(CounterPath(rig));

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(45));
        await Eventually.HoldsAsync(() => File.Exists(Path.Combine(rig.Host.StateRoot, "running-orders", "2026-12-15.json")));

        // Assert
        Assert.False(earlyCounter);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal((s_slot, s_hardOut), (order.StartAt, order.HardOutAt));
        Assert.Equal("""{"programme_id":"2026-12-15","starts":1}""", await File.ReadAllTextAsync(CounterPath(rig), TestContext.Current.CancellationToken));
        Assert.Single(rig.Model.Requests);
    }

    /// <summary>
    /// Scenario 5, SC-008 case 1: when now + lead is later than <c>hard_out_at</c> − <c>MinimumLength</c> (21:58), no run starts and one skip
    /// <c>missed_slot</c> is recorded, also for a host that starts after <c>hard_out_at</c>; the scheduler then waits for the next day.
    /// </summary>
    /// <param name="hour">The start hour.</param>
    /// <param name="minute">The start minute.</param>
    /// <param name="minutesToNextDue">The minutes from the start to 06:45 of the next day.</param>
    [Theory]
    [InlineData(21, 44, 541)]
    [InlineData(23, 0, 465)]
    public async Task ExecuteAsync_PastTheMissedSlotLimit_RecordsMissedSlotAndStartsNoRunAsync(int hour, int minute, int minutesToNextDue)
    {
        // Arrange
        DateTimeOffset start = new(2026, 12, 15, hour, minute, 0, TimeSpan.Zero);

        // Act
        using ProgrammeRig rig = await StartAsync(start);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(minutesToNextDue)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);

        // Assert
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf(ProgrammeId));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.MissedSlot, s_slot), (record.Kind, record.Outcome, record.Reason, record.ScheduledAt));
        Assert.False(File.Exists(CounterPath(rig)));
        Assert.Equal(0, rig.Speech.CardRequests);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>A failure of one day's preparation (here the as-run log cannot be written) is logged and the next day is scheduled.</summary>
    [Fact]
    public async Task ExecuteAsync_OneDayFails_LogsAndSchedulesTheNextDayAsync()
    {
        // Arrange
        DateTimeOffset start = new(2026, 12, 15, 21, 44, 0, TimeSpan.Zero);

        // Act
        using ProgrammeRig rig = await StartAsync(start, configure: b => Directory.CreateDirectory(Path.Combine(b.Configuration[HostSettings.StateRootKey]!, "as-run", "as-run.jsonl")));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(541)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Scheduled preparation of 2026-12-15 failed. System.UnauthorizedAccessException", StringComparison.Ordinal));
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>At 21:43, now + lead equals <c>hard_out_at</c> − <c>MinimumLength</c>: the slot is not missed and the run starts.</summary>
    [Fact]
    public async Task ExecuteAsync_AtTheMissedSlotLimit_StartsTheRunAsync()
    {
        // Arrange
        DateTimeOffset start = new(2026, 12, 15, 21, 43, 0, TimeSpan.Zero);

        // Act
        using ProgrammeRig rig = await StartAsync(start);
        await Eventually.HoldsAsync(() => File.Exists(CounterPath(rig)));

        // Assert
        Assert.DoesNotContain(rig.Services.GetRequiredService<AsRunReader>().RecordsOf(ProgrammeId), r => r.Reason == AsRunReason.MissedSlot);
    }

    /// <summary>
    /// Scenario 6, SC-008 case 4: with a programme-level record for the day, the host starts no run, re-runs nothing and writes no
    /// second skip; it waits for the next day.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ProgrammeLevelRecordExists_StartsNoRunAndWritesNoSecondSkipAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, s_slot, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));

        // Act
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(45)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromDays(1)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);

        // Assert
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf(ProgrammeId));
        Assert.Equal(AsRunReason.PreparationTimeout, record.Reason);
        Assert.False(File.Exists(CounterPath(rig)));
        Assert.Equal(0, rig.Speech.CardRequests);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// FR-037, SC-019 (scheduled preparation waits): the scheduled preparation that falls due (06:45) while a development programme airs
    /// waits for the programme gate; it starts, under the <c>missed_slot</c> check, only after playout ended the development programme.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DueDuringDevelopmentRun_WaitsUntilItEndsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 44, 30, TimeSpan.Zero), scripted: true);
        rig.Speech.Seconds = 10;
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        AsRunReader reader = rig.Services.GetRequiredService<AsRunReader>();

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync("/control/prepare");

        // Each entry plays 10 s; the third (the attribution) passes 06:45, when the scheduled preparation falls due. Playout then waits
        // in the entry gap after it.
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMilliseconds(500)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Contains(WaitsForGate));
        bool counterWhileAiring = File.Exists(CounterPath(rig));
        int recordsWhileAiring = reader.RecordsOf("2026-12-15.1").Count;
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => File.Exists(CounterPath(rig)));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(counterWhileAiring);
        Assert.Equal(3, recordsWhileAiring);
        Assert.Equal(5, reader.RecordsOf("2026-12-15.1").Count);
        Assert.All(reader.RecordsOf("2026-12-15.1"), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.DoesNotContain(reader.RecordsOf(ProgrammeId), r => r.Reason == AsRunReason.MissedSlot);
    }

    /// <summary>
    /// FR-045, SC-019: the host stop cancels a scheduled run through <c>ApplicationStopping</c> before it stops the scheduler; the scheduler
    /// ends as on a stop, with no failure log. A test service that stops before the scheduler waits for the scheduler's loop to end.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_HostStopsDuringTheRun_EndsWithoutAFailureLogAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 44, 0, TimeSpan.Zero), configure: b =>
        {
            b.Services.AddSingleton<StopBarrier>();
            b.Services.AddHostedService(sp => sp.GetRequiredService<StopBarrier>());
        });
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1)).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitLimit, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.True(rig.Services.GetRequiredService<StopBarrier>().SchedulerEnded);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith("Scheduled preparation of 2026-12-15 failed.", StringComparison.Ordinal));
    }

    /// <summary>Starts a rig with the scheduler opted in; a scripted player on the rig's clock when asked.</summary>
    private static Task<ProgrammeRig> StartAsync(DateTimeOffset now, bool scripted = false, Action<WebApplicationBuilder>? configure = null) =>
        ProgrammeRig.StartAsync(
            configure: b =>
            {
                b.Services.AddPreparationScheduler();
                if (scripted)
                {
                    b.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer((FakeTimeProvider)sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(5)));
                }

                configure?.Invoke(b);
            },
            now: now);

    private static string CounterPath(ProgrammeRig rig) => Path.Combine(rig.Host.StateRoot, "programmes", ProgrammeId + ".preparation.json");

    /// <summary>Registered after the scheduler, so it stops first: waits (at most 10 s) for the scheduler's loop to end.</summary>
    private sealed class StopBarrier(IServiceProvider services) : IHostedService
    {
        /// <summary>Gets a value indicating whether the scheduler's loop had ended when this service stopped.</summary>
        public bool SchedulerEnded { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            Task? loop = services.GetServices<IHostedService>().OfType<PreparationScheduler>().Single().ExecuteTask;
            if (loop is not null)
            {
                await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken)).ConfigureAwait(false);
            }

            this.SchedulerEnded = loop?.IsCompleted == true;
        }
    }
}
