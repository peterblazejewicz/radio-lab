// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the development trigger <c>POST /control/prepare</c>, with the test configuration:
/// zone <c>Etc/UTC</c>, on air 06:00–22:00, no block of the timetable unless a test says so, lead 15 min, minimum length 2 min.
/// </summary>
public sealed class DevelopmentTriggerTests
{
    private const string AsRunFolder = "as-run";
    private const string AsRunFile = "as-run.jsonl";
    private const string RunningOrdersFolder = "running-orders";
    private const string Route = "/control/prepare";
    private const string PauseRoute = "/control/pause";
    private const string ResumeRoute = "/control/resume";
    private const string Started = """{"outcome":"started","programme_id":"2026-12-15.1","blocks":[{"id":"2026-12-15.1","start_at":"2026-12-15T06:45:00+00:00","end_at":"2026-12-15T07:45:00+00:00"}]}""";
    private const string Busy = """{"outcome":"busy"}""";
    private const string UnknownFeed = """{"error":"unknown_feed"}""";
    private const string NamedShow = "named-show";
    private const string OneBlockRun = """{"requested_at":"2026-12-15T06:40:00+00:00","minutes":10,"feed_id":"named-show","blocks":[{"id":"2026-12-15.4","start_at":"2026-12-15T06:40:00+00:00","end_at":"2026-12-15T06:50:00+00:00"}]}""";
    private const string OffAir = """{"outcome":"off_air"}""";
    private const string InvalidRun = """{"error":"invalid_run"}""";

    /// <summary>The log line of a run that ended written: the runner has handed the programme to playout and its backstop is gone.</summary>
    private const string WrittenLog = "Preparation ended: Written, reason (null).";

    /// <summary>The start of the log line of a run that ended, whatever its outcome.</summary>
    private const string PreparationEndedLog = "Preparation ended: ";
    private static readonly DateTimeOffset s_hardOut = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);
    private static readonly string[] s_threeIds = ["2026-12-15.1", "2026-12-15.2", "2026-12-15.3"];

    /// <summary>
    /// Development <c>programme_id</c>: a trigger without numbers gives 202 with one block, which has the day's id and sequence 1; its
    /// <c>start_at</c> is now and its <c>hard_out_at</c> 60 minutes later.
    /// </summary>
    [Fact]
    public async Task PostPrepare_InsideOnAirHours_StartsRunWithDevelopmentIdAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, "2026-12-15.1")));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Started, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal((ProgrammeRig.Now, ProgrammeRig.Now.AddMinutes(60)), (order.StartAt, order.HardOutAt));
    }

    /// <summary>Day's programme still airs: after a run that aired in a pause and the resume, the day's scheduled programme prepares and airs.</summary>
    [Fact]
    public async Task PostPrepare_BeforeTheScheduledRun_LeavesTheDaysProgrammeToAirAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 30, 0, TimeSpan.Zero), scheduler: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        await PauseAsync(rig);
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");
        await PostOkAsync(rig, ResumeRoute);

        // Act
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m == WrittenLog) == 2);
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await AirAsync(rig, "2026-12-15T0700");

        // Assert
        IReadOnlyList<AsRunEntry> records = rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15T0700");
        AsRunEntry[] ended = [.. records.Where(r => r.Event == AsRunEvent.Ended)];
        Assert.All(ended, r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(ended.Select(r => r.EntryIndex), records.Where(r => r.Event == AsRunEvent.Started).Select(r => r.EntryIndex));
    }

    /// <summary>
    /// A triggered run's <c>played</c> items stay selectable for the scheduled programme: after a triggered run aired an item, the
    /// day's scheduled programme selects it.
    /// </summary>
    [Fact]
    public async Task PostPrepare_AfterATriggeredRunAired_LeavesItsItemsToTheDaysProgrammeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 30, 0, TimeSpan.Zero), scheduler: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        await PauseAsync(rig);
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");
        await PostOkAsync(rig, ResumeRoute);

        // Act
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m.StartsWith(PreparationEndedLog, StringComparison.Ordinal)) == 2);

        // Assert
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15T0700", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal(["https://feed.example/a"], order.Entries.SelectMany(e => e.RefIds).Distinct());
    }

    /// <summary>
    /// A triggered run re-airs aired items after the items that no run has aired: a second triggered run takes the new item first,
    /// then the item the first run aired.
    /// </summary>
    [Fact]
    public async Task PostPrepare_AfterATriggeredRunAired_ReAirsItsItemsAfterItemsNoRunAiredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The bridge closes."), ModelStep.Reply("The hall opens."));
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");
        await rig.StoreAsync(ProgrammeRig.Item("b", "Bridge closes"));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, "2026-12-15.2")));

        // Assert
        Assert.Equal(["2026-12-15.2"], (await BlocksAsync(response)).Select(b => b.Id));
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15.2", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal(["https://feed.example/b", "https://feed.example/a"], order.Entries.SelectMany(e => e.RefIds).Distinct());
    }

    /// <summary>Second trigger refused as busy: a trigger while a programme is being prepared gives 409 busy.</summary>
    [Fact]
    public async Task PostPrepare_WhileARunPrepares_GivesBusyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Hang);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        using HttpResponseMessage second = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(Busy, await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A trigger while a scheduled programme waits to air (running order written, before <c>start_at</c>) gives 409 busy.</summary>
    [Fact]
    public async Task PostPrepare_WhileAProgrammeWaitsToAir_GivesBusyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 44, 0, TimeSpan.Zero), scheduler: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(1));
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, "2026-12-15T0700")));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Busy, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A trigger while a programme airs (playout waits in an entry gap) gives 409 busy.</summary>
    [Fact]
    public async Task PostPrepare_WhileAProgrammeAirs_GivesBusyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);

        // Act
        using HttpResponseMessage second = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(1, Played(rig, "2026-12-15.1"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(Busy, await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// While the broadcast is on it leaves no room for a run, here in a block that its preparation has skipped, and in the next one an hour after
    /// its last entry, when nothing goes on: a trigger gives 409 busy until the pause, then 202.
    /// </summary>
    /// <param name="hoursLater">The hours after the last entry of the second block; null for the first block.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task PostPrepare_BroadcastIsOn_GivesBusyUntilThePauseAsync(int? hoursLater)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, scheduler: true, configure: b =>
        {
            StateRootPaths paths = new(b.Configuration[HostSettings.StateRootKey]!);
            new RunningOrderStore(paths).WriteAsync(PlayoutRig.Order(s_hardOut), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        });

        await rig.Time.WaitForTimerAsync(rig.Time.UntilTheLastMinute(PlayoutRig.StartAt), TestContext.Current.CancellationToken);
        if (hoursLater is { } hours)
        {
            rig.Time.Advance(rig.Time.UntilTheLastMinute(PlayoutRig.StartAt));
            for (int gap = 0; gap < 6; gap++)
            {
                await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
            }

            await Eventually.HoldsAsync(() => rig.Time.HasTimer(rig.Time.UntilTheLastMinute(s_hardOut)));
            rig.Time.Advance(TimeSpan.FromHours(hours));
        }

        // Act
        using HttpResponseMessage whileOn = await rig.Host.PostAsync(Route);
        await PostOkAsync(rig, PauseRoute);
        using HttpResponseMessage paused = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, whileOn.StatusCode);
        Assert.Equal(Busy, await whileOn.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Accepted, paused.StatusCode);
    }

    /// <summary>
    /// Trigger outside the on-air hours: before <c>OnAirStart</c> and from <c>OnAirEnd</c> on a trigger gives 409 off_air; at
    /// <c>OnAirStart</c> it starts.
    /// </summary>
    /// <param name="hour">The hour of now.</param>
    /// <param name="minute">The minute of now.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="body">The expected body.</param>
    [Theory]
    [InlineData(5, 59, 409, OffAir)]
    [InlineData(22, 0, 409, OffAir)]
    [InlineData(6, 0, 202, """{"outcome":"started","programme_id":"2026-12-15.1","blocks":[{"id":"2026-12-15.1","start_at":"2026-12-15T06:00:00+00:00","end_at":"2026-12-15T07:00:00+00:00"}]}""")]
    public async Task PostPrepare_AroundTheOnAirHours_GivesOffAirOutsideAsync(int hour, int minute, int status, string body)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, hour, minute, 0, TimeSpan.Zero));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Development run writes no last good bulletin: a triggered run that ends ready leaves no last good bulletin.</summary>
    [Fact]
    public async Task PostPrepare_RunEndsReady_WritesNoLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, "2026-12-15.1")));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(3, (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken))!.Entries.Count(e => e.Kind is EntryKind.DateLine or EntryKind.Attribution or EntryKind.NewsItem));
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, "news", "last-good-bulletin.json")));
    }

    /// <summary>A non-loopback and a missing remote address each give 403 with no body, and one warning.</summary>
    /// <param name="address">The remote address, or null for none.</param>
    [Theory]
    [InlineData("192.0.2.10")]
    [InlineData("192.0.2.1")]
    [InlineData(null)]
    public async Task PostPrepare_RemoteAddressNotLoopback_Gives403Async(string? address)
    {
        // Arrange
        using ListLoggerProvider warnings = new(LogLevel.Warning);
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => b.Logging.AddProvider(warnings));
        rig.Host.RemoteAddress = address is null ? null : IPAddress.Parse(address);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(rig.Model.Requests);
        Assert.Equal("Route /control/prepare: not from this machine; request refused.", Assert.Single(warnings.Messages, m => m.Contains("refused", StringComparison.Ordinal)));
    }

    /// <summary>A missing or wrong control token gives 401.</summary>
    /// <param name="credential">The bearer credential, or null for no header.</param>
    [Theory]
    [InlineData("wrong-token")]
    [InlineData(null)]
    public async Task PostPrepare_MissingOrWrongToken_Gives401Async(string? credential)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route, credential);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// Any other failure (here the file of the run cannot be written) gives 500 with no body and starts nothing, so the next trigger starts
    /// a run with the first id.
    /// </summary>
    [Fact]
    public async Task PostPrepare_OtherFailure_Gives500WithNoBodyAndStartsNothingAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        Directory.CreateDirectory(RunFile(rig));

        // Act
        using HttpResponseMessage failed = await rig.Host.PostAsync(Route);
        IReadOnlyList<string> startedByIt = runs.Started;
        Directory.Delete(RunFile(rig));
        using HttpResponseMessage next = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Empty(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(startedByIt);
        Assert.Equal(HttpStatusCode.Accepted, next.StatusCode);
        Assert.Equal(Started, await next.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A caller that goes away while its trigger waits for another change of the broadcast starts no run, and no error line tells of it.</summary>
    [Fact]
    public async Task PostPrepare_CallerLeavesWhileItWaits_StartsNothingAndLogsNoErrorAsync()
    {
        // Arrange
        HeldRuns runs = new();
        ListLoggerProvider errors = new(LogLevel.Error);
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b =>
        {
            runs.Register(b.Services);
            b.Logging.AddProvider(errors);
        });
        TaskCompletionSource<DevelopmentRun> plan = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DevelopmentRun?> other = rig.Services.GetRequiredService<BroadcastControl>().TryStartRunAsync(() => plan.Task, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.PostAndLeaveAsync(Route);
        plan.SetResult(PlayoutRig.Run("2026-12-15.9"));
        await other.ConfigureAwait(true);

        // Assert
        Assert.Empty(errors.Messages);
        Assert.Empty(runs.Started);
        Assert.Equal("2026-12-15.9", rig.Services.GetRequiredService<BroadcastControl>().DevelopmentRun?.Blocks[0].Id);
    }

    /// <summary>
    /// Near the end of the on-air hours a trigger without numbers gives one block up to their end, down to 5 minutes, also when a block of
    /// the timetable would be too late for its preparation there; with fewer minutes left it gives 409 off_air.
    /// </summary>
    /// <param name="now">The time of the trigger.</param>
    /// <param name="end">The end of the block; null when the trigger is refused.</param>
    [Theory]
    [InlineData("20:59:59", "21:59:59")]
    [InlineData("21:00:01", "22:00:00")]
    [InlineData("21:50:00", "22:00:00")]
    [InlineData("21:55:00", "22:00:00")]
    [InlineData("21:55:01", null)]
    public async Task PostPrepare_NoNumbersNearTheEnd_GivesABlockUpToTheEndAsync(string now, string? end)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At(now), configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        if (end is null)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(OffAir, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.False(File.Exists(RunFile(rig)));
            return;
        }

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal([("2026-12-15.1", At(now), At(end))], await BlocksAsync(response));
        await Eventually.HoldsAsync(() => runs.Started.Contains("2026-12-15.1"));
        Assert.Empty(Records(rig, "2026-12-15.1"));
    }

    /// <summary>A triggered run that ends skipped (no items and no pair pool: <c>content_omitted</c>) is over: the next trigger starts.</summary>
    [Fact]
    public async Task PostPrepare_AfterASkippedRun_StartsTheNextRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15.1").Count == 1);

        // Act
        using HttpResponseMessage second = await PostWhenFreeAsync(rig);

        // Assert
        Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(rig.Services.GetRequiredService<AsRunIndex>().RecordsOf("2026-12-15.1")).Reason);
        Assert.Equal(["2026-12-15.2"], (await BlocksAsync(second)).Select(b => b.Id));
    }

    /// <summary>A failure in the background part of a triggered run (the skip cannot be recorded) is logged and ends the run.</summary>
    [Fact]
    public async Task PostPrepare_RunFailsInTheBackground_LogsAndEndsTheRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        string asRun = Path.Combine(rig.Host.StateRoot, AsRunFolder, AsRunFile);
        Directory.CreateDirectory(asRun);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Any(m => m.StartsWith("Development run 2026-12-15.1 failed.", StringComparison.Ordinal)));
        Directory.Delete(asRun);

        // Act
        using HttpResponseMessage second = await PostWhenFreeAsync(rig);

        // Assert
        Assert.Equal(Started, await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Started, await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A trigger with the id of a configured show, dated or lasting, gives that id to the run; a trigger without one gives none, so the
    /// turn of the shows decides.
    /// </summary>
    /// <param name="query">The query of the request.</param>
    /// <param name="expected">The feed id in the start message of the run.</param>
    [Theory]
    [InlineData("", null)]
    [InlineData("?feed=named-show", NamedShow)]
    [InlineData("?feed=radio-podcast-en", "radio-podcast-en")]
    public async Task PostPrepare_NamedShow_StartsTheRunWithTheShowAsync(string query, string? expected)
    {
        // Arrange
        TaskCompletionSource<PrepareProgramme> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => b.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ =>
        {
            ExecutorBinding only = new StartMessageExecutor(message => started.TrySetResult(message)).BindExecutor();
            return new WorkflowBuilder(only).WithOutputFrom(only).Build();
        }), adjust: AddNamedShow);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Started, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        PrepareProgramme message = await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(("2026-12-15.1", expected), (message.ProgrammeId, message.FeedId));
    }

    /// <summary>
    /// A run that names a show plays the stored episode of that show, and not the newer one of the show before it in the list.
    /// </summary>
    [Fact]
    public async Task PostPrepare_NamedShow_PlaysItsEpisodeAsync()
    {
        // Arrange
        FeedDefinition show = LastingShow();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, adjust: AddNamedShow);
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25, tag: "other"));
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, NamedShow, rig.Episode(2, storedFrames: 25, tag: "named", show: show));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?feed=" + NamedShow);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Any(m => m.StartsWith(PreparationEndedLog, StringComparison.Ordinal)));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        RunningOrderEntry episode = Assert.Single(order.Entries, e => e.Kind == EntryKind.Episode);
        Assert.Equal((NamedShow, "https://podcast.example/episodes/2"), (episode.FeedId, Assert.Single(episode.RefIds)));
    }

    /// <summary>A run that names a show plays its stored episode although it aired in a scheduled programme, and its running order says so.</summary>
    [Fact]
    public async Task PostPrepare_NamedShowWhoseEpisodeAired_PlaysItAgainAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, adjust: AddNamedShow);
        await EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, NamedShow, rig.Episode(2, storedFrames: 25, show: LastingShow()));
        await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), NamedShow, EpisodeStoreSeed.EpisodeId(2));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?feed=" + NamedShow);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Any(m => m.StartsWith(PreparationEndedLog, StringComparison.Ordinal)));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15.1", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        RunningOrderEntry episode = Assert.Single(order.Entries, e => e.Kind == EntryKind.Episode);
        Assert.Equal((NamedShow, "https://podcast.example/episodes/2", true), (episode.FeedId, Assert.Single(episode.RefIds), episode.Replay));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A <c>feed</c> that is not the id of one configured show, is empty or comes twice gives 400 with an error that does not repeat it,
    /// and starts nothing: the next trigger starts a run, and it has the first sequence number.
    /// </summary>
    /// <param name="query">The query of the request.</param>
    [Theory]
    [InlineData("?feed=unknown-show")]
    [InlineData("?feed=NAMED-SHOW")]
    [InlineData("?feed=mainichi-en")]
    [InlineData("?feed=")]
    [InlineData("?feed")]
    [InlineData("?feed=named-show&feed=named-show")]
    public async Task PostPrepare_FeedIsNotOneShow_GivesUnknownFeedAndStartsNothingAsync(string query)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, adjust: AddNamedShow);
        await WaitUntilFreeAsync(rig);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(UnknownFeed, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using HttpResponseMessage next = await rig.Host.PostAsync(Route);
        Assert.Equal(Started, await next.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>While a run is on an unknown show still gives 400, and a configured one gives 409 busy.</summary>
    [Fact]
    public async Task PostPrepare_NamedShowWhileARunIsOn_ChecksTheShowFirstAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services), adjust: AddNamedShow);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        // Act
        using HttpResponseMessage unknown = await rig.Host.PostAsync(Route + "?feed=unknown-show");
        using HttpResponseMessage known = await rig.Host.PostAsync(Route + "?feed=" + NamedShow);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, known.StatusCode);
        Assert.Equal(Busy, await known.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Three blocks of 10 minutes: the reply and the file of the run have their times, fixed from the request. They play one after another, the
    /// first one as soon as it is ready and each other one when the one before it has nothing more to play, at most 60 s early, and end with
    /// one sign-off. Then the file is gone.
    /// </summary>
    [Fact]
    public async Task PostPrepare_ThreeBlocks_PlayOneAfterAnotherWithOneSignOffAsync()
    {
        // Arrange
        const string Blocks = """[{"id":"2026-12-15.1","start_at":"2026-12-15T06:45:00+00:00","end_at":"2026-12-15T06:55:00+00:00"},{"id":"2026-12-15.2","start_at":"2026-12-15T06:55:00+00:00","end_at":"2026-12-15T07:05:00+00:00"},{"id":"2026-12-15.3","start_at":"2026-12-15T07:05:00+00:00","end_at":"2026-12-15T07:15:00+00:00"}]""";
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        await SeedPairsAsync(rig, 300);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=3&minutes=10");
        string file = await File.ReadAllTextAsync(RunFile(rig), TestContext.Current.CancellationToken);
        await AirBlocksAsync(rig, s_threeIds);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("""{"outcome":"started","programme_id":"2026-12-15.1","blocks":""" + Blocks + "}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("""{"requested_at":"2026-12-15T06:45:00+00:00","minutes":10,"feed_id":null,"blocks":""" + Blocks + "}", file);
        AsRunEntry[] records = [.. s_threeIds.SelectMany(id => Records(rig, id))];
        Assert.Equal(records.OrderBy(r => r.At).Select(r => r.ProgrammeId), records.Select(r => r.ProgrammeId));
        Assert.All(s_threeIds, (id, i) => Assert.All(Records(rig, id), r => Assert.InRange(r.At, ProgrammeRig.Now.AddMinutes(i == 0 ? 0 : (10 * i) - 1), ProgrammeRig.Now.AddMinutes(10 * (i + 1)))));
        Assert.All(s_threeIds.Skip(1), id => Assert.True(Records(rig, id)[0].At < Records(rig, id)[0].ScheduledAt));
        Assert.All(records.Where(r => r.Event == AsRunEvent.Ended), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        RunningOrderStore orders = rig.Services.GetRequiredService<RunningOrderStore>();
        RunningOrder[] written = [.. (await Task.WhenAll(s_threeIds.Select(id => orders.ReadAsync(id, TestContext.Current.CancellationToken)))).OfType<RunningOrder>()];
        Assert.Equal([5, 5, 5], written.Select(o => o.Entries.Count(e => e.Kind == EntryKind.PairJapanese && !e.Fill)));
        Assert.Equal(written.Select(o => o.Entries.Count), s_threeIds.Select(id => Records(rig, id).Count(r => r.Event == AsRunEvent.Ended && r.EntryIndex < RunningOrder.FillIndexBase)));
        Assert.Equal(records[^1], Assert.Single(records, r => r.Kind == EntryKind.SignOff && r.Event == AsRunEvent.Ended));
        Assert.Equal(TimeSpan.Zero, records[0].ScheduledAt - ProgrammeRig.Now);
        Assert.True(records[0].At < ProgrammeRig.Now.AddSeconds(10));
        Assert.False(File.Exists(RunFile(rig)));
    }

    /// <summary>
    /// The first two blocks are prepared at once. The third one starts when a place is free, here because the first one has nothing to air,
    /// long before its time.
    /// </summary>
    [Fact]
    public async Task PostPrepare_ThreeBlocks_PreparesTwoAtOnceAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=3&minutes=10");
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();
        bool[] atFirst = [.. s_threeIds.Select(runner.IsPreparing)];
        runs.End("2026-12-15.1");
        await Eventually.HoldsAsync(() => runs.Started.Count == 3);

        // Assert
        Assert.Equal([true, true, false], atFirst);
        Assert.Equal(["2026-12-15.1", "2026-12-15.2"], runs.Started.Take(2).Order(StringComparer.Ordinal));
        Assert.Equal("2026-12-15.3", runs.Started[2]);
        Assert.Equal(ProgrammeRig.Now, rig.Time.GetUtcNow());
        Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(Records(rig, "2026-12-15.1")).Reason);
    }

    /// <summary>
    /// The time limit of a preparation is the end of its block, not the lead of the timetable, be the block longer or shorter: at the end of
    /// the first block its preparation is cancelled and recorded, and that of the second one goes on to the end of that one.
    /// </summary>
    /// <param name="minutes">The minutes of each block.</param>
    [Theory]
    [InlineData(20)]
    [InlineData(5)]
    public async Task PostPrepare_PreparationDoesNotEnd_IsCancelledAtTheEndOfItsBlockAsync(int minutes)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=2&minutes=" + minutes);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);

        // Act
        bool[] limits = [rig.Time.HasTimer(TimeSpan.FromMinutes(minutes)), rig.Time.HasTimer(TimeSpan.FromMinutes(2 * minutes))];
        rig.Time.Advance(TimeSpan.FromMinutes(minutes));
        await Eventually.HoldsAsync(() => Records(rig, "2026-12-15.1").Count == 1);
        IReadOnlyList<string> atTheEndOfTheFirst = runs.Cancelled;
        rig.Time.Advance(TimeSpan.FromMinutes(minutes));
        await WaitUntilFreeAsync(rig);

        // Assert
        Assert.Equal([true, true], limits);
        Assert.Equal(["2026-12-15.1"], atTheEndOfTheFirst);
        Assert.All(s_threeIds[..2], id => Assert.Equal(AsRunReason.PreparationTimeout, Assert.Single(Records(rig, id)).Reason));
        Assert.False(File.Exists(RunFile(rig)));
    }

    /// <summary>A run of which every block has nothing to air is over: its file is gone, and the next run has the ids after those of its blocks.</summary>
    [Fact]
    public async Task PostPrepare_EveryBlockWasSkipped_EndsTheRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);

        // Act
        using HttpResponseMessage first = await rig.Host.PostAsync(Route + "?blocks=3&minutes=10");
        await WaitUntilFreeAsync(rig);
        bool kept = File.Exists(RunFile(rig));
        using HttpResponseMessage next = await rig.Host.PostAsync(Route + "?blocks=2&minutes=10");

        // Assert
        Assert.All(s_threeIds, id => Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(Records(rig, id)).Reason));
        Assert.False(kept);
        Assert.Equal(["2026-12-15.4", "2026-12-15.5"], (await BlocksAsync(next)).Select(b => b.Id));
    }

    /// <summary>A show that the request names is that of every block of the run, in the start message and in the file of the run.</summary>
    [Fact]
    public async Task PostPrepare_NamedShowAndTwoBlocks_GivesTheShowToEachBlockAsync()
    {
        // Arrange
        ConcurrentQueue<PrepareProgramme> started = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => KeepStartMessages(b, started), adjust: AddNamedShow);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=2&minutes=10&feed=" + NamedShow);
        await WaitUntilFreeAsync(rig);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            [("2026-12-15.1", NamedShow, false), ("2026-12-15.2", NamedShow, true)],
            started.OrderBy(m => m.ProgrammeId, StringComparer.Ordinal).Select(m => (m.ProgrammeId, m.FeedId, m.Block.Last)));
        Assert.All(started, m => Assert.Equal((true, true, null), (m.Block.News, m.Block.Pairs, m.Block.Repeats)));
    }

    /// <summary>
    /// A run that airs a news item, sentence pairs and an episode counts none of them as aired: each one stays new for the blocks of the
    /// timetable.
    /// </summary>
    [Fact]
    public async Task PostPrepare_EverySegmentAirs_CountsNothingAsAiredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, adjust: DirectorTestHost.MakePodcastShowLasting);
        await rig.SeedEverySegmentAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");

        // Assert
        AsRunIndex index = rig.Services.GetRequiredService<AsRunIndex>();
        Assert.Equal(
            [EntryKind.NewsItem, EntryKind.PairJapanese, EntryKind.Episode],
            Records(rig, "2026-12-15.1").Where(r => r.Outcome == AsRunOutcome.Played).Select(r => r.Kind)
                .Where(k => k is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.Episode).Distinct());
        Assert.Empty(index.AiredItemIds());
        Assert.Empty(index.PairAirings(scheduledOnly: true));
        Assert.Empty(index.EpisodeAirings(unnamedFeedId: null));
        Assert.Empty(index.StoryStarts());
    }

    /// <summary>A run reads no feed: the one request of the host's start stays the only one, from the trigger to the end of the run.</summary>
    [Fact]
    public async Task PostPrepare_RunOfTwoBlocks_FetchesNoFeedAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ProgrammeRig rig = await StartAsync(
            ProgrammeRig.Now,
            configure: b =>
            {
                server.PinFeedClient(b.Services);
                b.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<FetchEtiquetteRegistry>(services, new FixedRandom(0.5)));
                b.Services.AddFeedSourceService();
            },
            adjust: values => DirectorTestHost.ServeOnlyFirstFeed(values, server.FeedUrl));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(3), TestContext.Current.CancellationToken);
        await SeedPairsAsync(rig, 10);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=2&minutes=5");
        await AirBlocksAsync(rig, s_threeIds[..2]);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(server.RequestsTo(FakeFeedServer.FeedPath));
    }

    /// <summary>
    /// After a restart in the middle of a run the run goes on from its file: the block on air with the entries that have not ended, a cut
    /// phrase from its start, and the two unfinished preparations from their checkpoints. A trigger is busy until the run has ended with the
    /// sign-off of its last block.
    /// </summary>
    [Fact]
    public async Task Restart_InTheRun_GoesOnWithItsBlocksAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig first = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        Player(first).Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        using HttpResponseMessage started = await first.Host.PostAsync(Route + "?blocks=3&minutes=10");
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        await EndWrittenAsync(first, runs, 1);
        await Eventually.HoldsAsync(() => runs.Started.Count == 3);
        await first.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await Player(first).WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        using ProgrammeRig second = await first.RestartOnCopyAsync();
        await Eventually.HoldsAsync(() => runs.Started.Count == 5);
        using HttpResponseMessage beside = await second.Host.PostAsync(Route);
        await AirAsync(second, "2026-12-15.1", playedBefore: 1);
        await EndWrittenAsync(second, runs, 2);
        await EndWrittenAsync(second, runs, 3);
        await AirBlocksAsync(second, s_threeIds[1..]);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(["2026-12-15.2", "2026-12-15.3"], runs.Started.Skip(3).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Preparation of 2026-12-15.2 resumed after step ", "Preparation of 2026-12-15.3 resumed after step "],
            second.Host.Logs.Messages.Where(m => m.Contains("resumed after step", StringComparison.Ordinal)).Select(m => m[..47]).Order(StringComparer.Ordinal));
        Assert.Equal(Busy, await beside.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal([1, 2, 1, 1, 1, 1, 1], Enumerable.Range(0, 7).Select(i => Records(second, "2026-12-15.1").Count(r => r.EntryIndex == i && r.Event == AsRunEvent.Started)));
        Assert.All(s_threeIds, id => Assert.Equal(7, Records(second, id).Count(r => r.Outcome == AsRunOutcome.Played)));
        Assert.False(File.Exists(RunFile(second)));
    }

    /// <summary>After a restart a block whose preparation had not begun gets the show that the request named, from the file of the run.</summary>
    [Fact]
    public async Task Restart_RunOfANamedShow_GivesTheShowToTheBlockThatHadNotBegunAsync()
    {
        // Arrange
        ConcurrentQueue<PrepareProgramme> started = new();

        // Act
        using ProgrammeRig rig = await StartAsync(
            ProgrammeRig.Now,
            configure: b =>
            {
                KeepStartMessages(b, started);
                WriteRunFile(b, OneBlockRun);
            },
            adjust: AddNamedShow);
        await WaitUntilFreeAsync(rig);

        // Assert
        PrepareProgramme message = Assert.Single(started);
        Assert.Equal(("2026-12-15.4", NamedShow), (message.ProgrammeId, message.FeedId));
        Assert.Equal((At("06:40"), At("06:50"), true), (message.Block.PlannedStart, message.Block.End, message.Block.Last));
        Assert.False(File.Exists(RunFile(rig)));
    }

    /// <summary>
    /// A block of a run that passed while the host was off, in the pause that the run needs, gets <c>missed_slot</c>: the pause did not keep it
    /// from airing.
    /// </summary>
    [Fact]
    public async Task Restart_BlockOfTheRunPassedInThePause_GetsMissedSlotAsync()
    {
        // Arrange
        static void Leave(WebApplicationBuilder builder)
        {
            WriteRunFile(builder, OneBlockRun);
            File.WriteAllText(new StateRootPaths(builder.Configuration[HostSettings.StateRootKey]!).Pause, """{"since":"2026-12-15T06:30:00+00:00"}""");
        }

        // Act
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now.AddMinutes(5), configure: Leave);
        await WaitUntilFreeAsync(rig);

        // Assert
        Assert.Equal(AsRunReason.MissedSlot, Assert.Single(Records(rig, "2026-12-15.4")).Reason);
        Assert.False(File.Exists(RunFile(rig)));
    }

    /// <summary>
    /// A host that was killed after the last record of a run, and before the removal of the run's file, ends the run at the next start: the
    /// block has its running order and its record, so nothing plays.
    /// </summary>
    [Fact]
    public async Task Restart_BlockHasItsOrderAndItsRecord_EndsTheRunAsync()
    {
        // Arrange
        static void Leave(WebApplicationBuilder builder)
        {
            string stateRoot = builder.Configuration[HostSettings.StateRootKey]!;
            WriteRunFile(builder, OneBlockRun);
            StateSeed.RunningOrderAsync(stateRoot, PlayoutRig.Order(At("06:50")) with { ProgrammeId = "2026-12-15.4", StartAt = At("06:40") }).GetAwaiter().GetResult();
            StationRig.RecordsAsync(stateRoot, StationRig.ProgrammeSkip("2026-12-15.4", At("06:40"), AsRunReason.RunningOrderUnreadable, At("06:41"))).GetAwaiter().GetResult();
        }

        // Act
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: Leave);
        await WaitUntilFreeAsync(rig);

        // Assert
        Assert.Empty(Player(rig).Plays);
        Assert.Single(Records(rig, "2026-12-15.4"));
        Assert.False(File.Exists(RunFile(rig)));
    }

    /// <summary>A stop of the host while a block is prepared ends the preparation but not the run: its file stays for the next start.</summary>
    [Fact]
    public async Task HostStop_WhileARunPrepares_KeepsTheRunAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services), adjust: AddNamedShow);
        using HttpResponseMessage started = await rig.Host.PostAsync(Route + "?feed=" + NamedShow);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(["2026-12-15.1"], runs.Cancelled);
        Assert.Contains("\"feed_id\":\"named-show\"", await File.ReadAllTextAsync(RunFile(rig), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    /// <summary>A running order of a run whose file was lost keeps its id: the next run takes the number after it.</summary>
    [Fact]
    public async Task PostPrepare_OrderWithoutARecordIsLeft_TakesTheNextNumberAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        await StateSeed.RunningOrderAsync(rig.Host.StateRoot, PlayoutRig.Order(s_hardOut) with { ProgrammeId = "2026-12-15.3" });

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(["2026-12-15.4"], (await BlocksAsync(response)).Select(b => b.Id));
    }

    /// <summary>A silence of an earlier run keeps the id of its block: the next run takes the number after it, so the record is not taken for one of its own.</summary>
    [Fact]
    public async Task PostPrepare_OnlyASilenceOfABlockIsLeft_TakesTheNextNumberAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        await StationRig.RecordsAsync(rig.Host.StateRoot, StationRig.Silence("2026-12-15.3", ProgrammeRig.Now.AddHours(-1)));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(["2026-12-15.4"], (await BlocksAsync(response)).Select(b => b.Id));
    }

    /// <summary>
    /// A restart after the times of a run closes it: the block that was on air gets <c>hard_out</c> for what did not play, a block with no
    /// running order <c>missed_slot</c>, and nothing plays. The run is over.
    /// </summary>
    [Fact]
    public async Task Restart_AfterTheTimesOfTheRun_ClosesItAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig first = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));
        Player(first).Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        using HttpResponseMessage started = await first.Host.PostAsync(Route + "?blocks=3&minutes=10");
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        await EndWrittenAsync(first, runs, 1);
        await Eventually.HoldsAsync(() => runs.Started.Count == 3);
        await first.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        await Player(first).WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        using ProgrammeRig second = await first.RestartOnCopyAsync(ProgrammeRig.Now.AddMinutes(30));
        await WaitUntilFreeAsync(second);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Empty(Player(second).Plays);
        Assert.Equal(3, runs.Started.Count);
        Assert.Equal(
            [(0, null), (1, null), (2, AsRunReason.HardOut), (3, AsRunReason.HardOut), (4, AsRunReason.HardOut), (5, AsRunReason.HardOut), (6, AsRunReason.HardOut)],
            Records(second, "2026-12-15.1").Where(r => r.Event == AsRunEvent.Ended).Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.All(s_threeIds[1..], id => Assert.Equal(AsRunReason.MissedSlot, Assert.Single(Records(second, id)).Reason));
        Assert.False(File.Exists(RunFile(second)));
        using HttpResponseMessage next = await second.Host.PostAsync(Route);
        Assert.Equal(["2026-12-15.4"], (await BlocksAsync(next)).Select(b => b.Id));
    }

    /// <summary>
    /// A file of a run that cannot be read counts as no run: the host starts, one error line names the kind of fault and nothing of the file,
    /// and a trigger starts a run.
    /// </summary>
    /// <param name="content">The content of the file.</param>
    [Theory]
    [InlineData("hidden-text")]
    [InlineData("null")]
    [InlineData("""{"requested_at":"2026-12-15T06:40:00+00:00","minutes":10,"feed_id":"hidden-text"}""")]
    [InlineData("""{"requested_at":"2026-12-15T06:40:00+00:00","minutes":10,"feed_id":"hidden-text","blocks":[]}""")]
    [InlineData("""{"requested_at":"2026-12-15T06:40:00+00:00","minutes":10,"feed_id":null,"blocks":[{"id":"hidden-text","start_at":"2026-12-15T06:40:00+00:00","end_at":"2026-12-15T06:50:00+00:00"}]}""")]
    public async Task Restart_RunFileUnreadable_CountsAsNoRunAsync(string content)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b =>
        {
            runs.Register(b.Services);
            WriteRunFile(b, content);
        });

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(Started, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("The file of the development run is not readable (", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("hidden-text", StringComparison.Ordinal));
    }

    /// <summary>
    /// Numbers outside 1 to 6 blocks, 5 to 60 minutes and 120 minutes together, and a value that is no whole number or comes twice, give 400
    /// and start nothing. A run of blocks without the minutes has 60 for each.
    /// </summary>
    /// <param name="query">The query of the request.</param>
    [Theory]
    [InlineData("?blocks=7&minutes=5")]
    [InlineData("?blocks=0&minutes=10")]
    [InlineData("?blocks=1&minutes=4")]
    [InlineData("?blocks=1&minutes=61")]
    [InlineData("?blocks=5&minutes=25")]
    [InlineData("?blocks=3&minutes=41")]
    [InlineData("?blocks=3")]
    [InlineData("?blocks=-1&minutes=10")]
    [InlineData("?blocks=two&minutes=10")]
    [InlineData("?blocks=2&minutes=10.5")]
    [InlineData("?blocks=&minutes=10")]
    [InlineData("?blocks=2&blocks=2&minutes=10")]
    [InlineData("?blocks=2&minutes=10&minutes=10")]
    [InlineData("?minutes=99999999999")]
    [InlineData("?blocks=%2B2&minutes=10")]
    [InlineData("?blocks=2&minutes=%2010")]
    public async Task PostPrepare_OtherNumbers_GivesInvalidRunAsync(string query)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(InvalidRun, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(File.Exists(RunFile(rig)));
        Assert.Empty(runs.Started);
    }

    /// <summary>The least and the most of each number are valid; one number alone goes with the other one's default.</summary>
    /// <param name="query">The query of the request.</param>
    /// <param name="blocks">The blocks of the run.</param>
    /// <param name="minutes">The minutes of each.</param>
    [Theory]
    [InlineData("?blocks=1&minutes=5", 1, 5)]
    [InlineData("?blocks=6&minutes=5", 6, 5)]
    [InlineData("?blocks=6&minutes=20", 6, 20)]
    [InlineData("?blocks=2&minutes=60", 2, 60)]
    [InlineData("?blocks=2", 2, 60)]
    [InlineData("?minutes=5", 1, 5)]
    public async Task PostPrepare_NumbersAtTheirLimits_StartsTheRunAsync(string query, int blocks, int minutes)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            Enumerable.Range(0, blocks).Select(i => ($"2026-12-15.{i + 1}", ProgrammeRig.Now.AddMinutes(i * minutes), ProgrammeRig.Now.AddMinutes((i + 1) * minutes))),
            await BlocksAsync(response));
    }

    /// <summary>A run with a number must end inside the on-air hours: one that ends with them starts, one that ends after them is off_air.</summary>
    /// <param name="now">The time of the trigger.</param>
    /// <param name="query">The query of the request.</param>
    /// <param name="status">The expected status.</param>
    [Theory]
    [InlineData("20:00:00", "?blocks=2&minutes=60", 202)]
    [InlineData("20:00:01", "?blocks=2&minutes=60", 409)]
    [InlineData("21:55:00", "?minutes=5", 202)]
    [InlineData("21:55:01", "?minutes=5", 409)]
    [InlineData("21:30:00", "?blocks=1", 409)]
    [InlineData("05:59:59", "?minutes=5", 409)]
    public async Task PostPrepare_RunAroundTheEndOfTheOnAirHours_GivesOffAirWhenItEndsAfterThemAsync(string now, string query, int status)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At(now), configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(status == 409, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken) == OffAir);
    }

    /// <summary>
    /// The first fault of a request decides its reply: a number or a show that is not valid before the on-air hours, and those before a
    /// broadcast that is on.
    /// </summary>
    /// <param name="now">The time of the trigger.</param>
    /// <param name="query">The query of the request.</param>
    /// <param name="body">The expected body.</param>
    [Theory]
    [InlineData("23:00", "?blocks=7&minutes=5", InvalidRun)]
    [InlineData("23:00", "?blocks=7&minutes=5&feed=unknown-show", InvalidRun)]
    [InlineData("23:00", "?feed=unknown-show", UnknownFeed)]
    [InlineData("23:00", "?blocks=1&minutes=5", OffAir)]
    [InlineData("12:00", "?blocks=7&minutes=5", InvalidRun)]
    [InlineData("12:00", "?blocks=1&minutes=5", Busy)]
    [InlineData("21:58", "?blocks=1&minutes=5", OffAir)]
    public async Task PostPrepare_SeveralFaults_ReportsTheFirstOfTheOrderAsync(string now, string query, string body)
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(At(now), scheduler: true, configure: b => runs.Register(b.Services));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(body, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Of two requests at once one starts a run and the other one is busy; there is one run with one id.</summary>
    [Fact]
    public async Task PostPrepare_TwoRequestsAtOnce_StartsOneRunAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b => runs.Register(b.Services));

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(rig.Host.PostAsync(Route), rig.Host.PostAsync(Route));
        string[] bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));

        // Assert
        Assert.Equal([Busy, Started], bodies.Order(StringComparer.Ordinal));
        Assert.All(responses, r => r.Dispose());
    }

    /// <summary>Waits until the run has ended (just after its last record or log line), then posts.</summary>
    private static async Task<HttpResponseMessage> PostWhenFreeAsync(ProgrammeRig rig)
    {
        await WaitUntilFreeAsync(rig).ConfigureAwait(false);
        return await rig.Host.PostAsync(Route).ConfigureAwait(false);
    }

    /// <summary>Waits until no development run is on.</summary>
    private static Task WaitUntilFreeAsync(ProgrammeRig rig)
    {
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        return Eventually.HoldsAsync(() => control.DevelopmentRun is null);
    }

    /// <summary>Pauses the broadcast and waits until the work that still ran, such as the first look of the scheduler, has ended.</summary>
    private static async Task PauseAsync(ProgrammeRig rig)
    {
        await PostOkAsync(rig, PauseRoute).ConfigureAwait(false);
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await Eventually.HoldsAsync(async () => (await control.PauseAsync(TestContext.Current.CancellationToken).ConfigureAwait(false)).Running.Count == 0).ConfigureAwait(false);
    }

    /// <summary>Posts to a route that answers 200.</summary>
    private static async Task PostOkAsync(ProgrammeRig rig, string route)
    {
        using HttpResponseMessage response = await rig.Host.PostAsync(route).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A time of the day of the tests.</summary>
    private static DateTimeOffset At(string time) => new(new DateOnly(2026, 12, 15), TimeOnly.Parse(time, CultureInfo.InvariantCulture), TimeSpan.Zero);

    private static string RunFile(ProgrammeRig rig) => Path.Combine(rig.Host.StateRoot, "playout", "development-run.json");

    private static ScriptedAudioPlayer Player(ProgrammeRig rig) => (ScriptedAudioPlayer)rig.Services.GetRequiredService<IAudioPlayer>();

    private static IReadOnlyList<AsRunEntry> Records(ProgrammeRig rig, string programmeId) => rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId);

    /// <summary>Writes a pool of sentence pairs, of which a block takes five.</summary>
    private static async Task SeedPairsAsync(ProgrammeRig rig, int count) =>
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, count).Select(n => (9000000L + n, 4))]).ConfigureAwait(false);

    /// <summary>The blocks of the reply of a started run.</summary>
    private static async Task<(string Id, DateTimeOffset StartAt, DateTimeOffset EndAt)[]> BlocksAsync(HttpResponseMessage response)
    {
        using JsonDocument reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        return
        [
            .. reply.RootElement.GetProperty("blocks").EnumerateArray()
                .Select(b => (b.GetProperty("id").GetString()!, b.GetProperty("start_at").GetDateTimeOffset(), b.GetProperty("end_at").GetDateTimeOffset())),
        ];
    }

    /// <summary>Writes the file of a run into the state root of a host that starts.</summary>
    private static void WriteRunFile(WebApplicationBuilder builder, string content)
    {
        string file = Path.Combine(builder.Configuration[HostSettings.StateRootKey]!, "playout", "development-run.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    /// <summary>Makes each preparation of a host end at once with nothing to air and keeps its start message.</summary>
    private static void KeepStartMessages(WebApplicationBuilder builder, ConcurrentQueue<PrepareProgramme> started) =>
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(_ => _ =>
        {
            ExecutorBinding only = new StartMessageExecutor(started.Enqueue).BindExecutor();
            return new WorkflowBuilder(only).WithOutputFrom(only).Build();
        });

    /// <summary>
    /// Ends a held preparation of the run of three blocks of 10 minutes from <see cref="ProgrammeRig.Now"/> with a running order of seven
    /// entries: only the last block has a sign-off, another one a fourth item.
    /// </summary>
    private static async Task EndWrittenAsync(ProgrammeRig rig, HeldRuns runs, int sequence)
    {
        string id = s_threeIds[sequence - 1];
        DateTimeOffset end = ProgrammeRig.Now.AddMinutes(10 * sequence);
        RunningOrder order = PlayoutRig.Order(end) with { ProgrammeId = id, StartAt = end.AddMinutes(-10) };
        if (sequence < s_threeIds.Length)
        {
            order = order with { Entries = [.. order.Entries.SkipLast(1), PlayoutRig.Entry(6, 4, EntryKind.NewsItem, 3, 0)] };
        }

        await StateSeed.RunningOrderAsync(rig.Host.StateRoot, order).ConfigureAwait(false);
        runs.End(id, ProgrammeOutcome.Written(id));
    }

    /// <summary>
    /// Airs the blocks of a run one after another, once all are prepared, because the budgets of a preparation are on the same clock. Each one
    /// starts at once: the first one is due, and the others follow in the last minute of the one before.
    /// </summary>
    private static async Task AirBlocksAsync(ProgrammeRig rig, string[] ids)
    {
        PreparationRunner runner = rig.Services.GetRequiredService<PreparationRunner>();
        await Eventually.HoldsAsync(() => ids.All(id => File.Exists(OrderPath(rig, id)) && !runner.IsPreparing(id))).ConfigureAwait(false);
        foreach (string id in ids)
        {
            await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<BlockPlayer>().Current?.Id == id).ConfigureAwait(false);
            await AirAsync(rig, id).ConfigureAwait(false);
        }

        await WaitUntilFreeAsync(rig).ConfigureAwait(false);
    }

    private static FeedDefinition LastingShow() => DirectorTestHost.Show(NamedShow) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Adds the lasting show that a request names after the podcast feed of the test feed list.</summary>
    private static void AddNamedShow(IDictionary<string, string?> values) => DirectorTestHost.AddShow(values, 3, LastingShow());

    /// <summary>
    /// Starts a rig with a scripted player on the rig's clock and, when asked, with the scheduler and two blocks: one from 06:00 that an
    /// earlier session has skipped, so that a run can start in the on-air hours before the other one, from 07:00.
    /// </summary>
    private static Task<ProgrammeRig> StartAsync(DateTimeOffset now, bool scheduler = false, Action<WebApplicationBuilder>? configure = null, Action<IDictionary<string, string?>>? adjust = null) =>
        ProgrammeRig.StartAsync(
            scheduler ? AddTwoBlocks : adjust,
            configure: b =>
            {
                b.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer((FakeTimeProvider)sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(5)));
                if (scheduler)
                {
                    AsRunEntry skipped = StationRig.ProgrammeSkip("2026-12-15T0600", now, AsRunReason.PreparationFailed, now);
                    StationRig.RecordsAsync(b.Configuration[HostSettings.StateRootKey]!, skipped).GetAwaiter().GetResult();
                    b.Services.AddPreparationScheduler();
                }

                configure?.Invoke(b);
            },
            now: now);

    private static void AddTwoBlocks(IDictionary<string, string?> values)
    {
        DirectorTestHost.MakePodcastShowLasting(values);
        DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(6, 0), News: true, Pairs: true, [DirectorTestHost.PodcastShow.Id], Repeats: null));
        DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [DirectorTestHost.PodcastShow.Id], Repeats: null));
    }

    /// <summary>Triggers a development run of one block of 10 minutes and airs its running order.</summary>
    private static async Task AirDevelopmentRunAsync(ProgrammeRig rig, string programmeId)
    {
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + "?blocks=1&minutes=10").ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, programmeId))).ConfigureAwait(false);
        await AirAsync(rig, programmeId).ConfigureAwait(false);
        await WaitUntilFreeAsync(rig).ConfigureAwait(false);
    }

    /// <summary>
    /// Advances the clock by each entry gap of the programme's running order once playout waits on it (the scripted player moves
    /// the clock through each play), then over the fill to the last minute of the block, in which it signs off or ends, and waits until every
    /// entry of the running order has played.
    /// </summary>
    private static async Task AirAsync(ProgrammeRig rig, string programmeId, int playedBefore = 0)
    {
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;
        foreach (RunningOrderEntry entry in order.Entries.Skip(playedBefore).Where(e => e.GapAfter > 0))
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter)).ConfigureAwait(false);
        }

        int signOffs = order.Entries[^1].Kind == EntryKind.SignOff ? 1 : 0;
        await Eventually.HoldsAsync(() => Played(rig, programmeId) == order.Entries.Count - signOffs).ConfigureAwait(false);

        // Fill can follow, with gaps of the same lengths, until nothing fits any more.
        TimeSpan[] gaps = [.. order.Entries.Where(e => e.GapAfter > 0).Select(e => TimeSpan.FromSeconds(e.GapAfter)).Distinct()];
        while (rig.Time.GetUtcNow() < order.HardOutAt.AddSeconds(-60))
        {
            await Eventually.HoldsAsync(() => gaps.Any(rig.Time.HasTimer) || rig.Time.HasTimer(rig.Time.UntilTheLastMinute(order.HardOutAt))).ConfigureAwait(false);
            await (gaps.Any(rig.Time.HasTimer) ? rig.Time.AdvanceTimerAsync(gaps.First(rig.Time.HasTimer)) : rig.Time.AdvanceToTheLastMinuteAsync(order.HardOutAt)).ConfigureAwait(false);
        }

        // Before the sign-off a short piece can still come in the last minute. A gap that is there after the block belongs to the next one.
        BlockPlayer player = rig.Services.GetRequiredService<BlockPlayer>();
        while (player.Current?.Id == programmeId)
        {
            await Eventually.HoldsAsync(() => player.Current?.Id != programmeId || gaps.Any(rig.Time.HasTimer)).ConfigureAwait(false);
            if (gaps.Any(rig.Time.HasTimer) && player.Current?.Id == programmeId)
            {
                await rig.Time.AdvanceTimerAsync(gaps.First(rig.Time.HasTimer)).ConfigureAwait(false);
            }
        }

        await Eventually.HoldsAsync(() => Played(rig, programmeId) == order.Entries.Count).ConfigureAwait(false);
    }

    /// <summary>The played entries of the running order, its fill included, without what playout adds in the block.</summary>
    private static int Played(ProgrammeRig rig, string programmeId) =>
        rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId).Count(r => r.Outcome == AsRunOutcome.Played && r.EntryIndex < RunningOrder.FillIndexBase);

    private static string OrderPath(ProgrammeRig rig, string programmeId) => Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json");

    /// <summary>Keeps the start message of the run and ends the run without a programme.</summary>
    private sealed class StartMessageExecutor(Action<PrepareProgramme> started) : Executor<PrepareProgramme, ProgrammeOutcome>("start-message")
    {
        public override ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            started(message);
            return ValueTask.FromResult(ProgrammeOutcome.Skipped(message.ProgrammeId, AsRunReason.ContentOmitted));
        }
    }
}
