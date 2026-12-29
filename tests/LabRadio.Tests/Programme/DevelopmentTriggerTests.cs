// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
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
/// zone <c>Etc/UTC</c>, on air 06:00–22:00, slot 07:00, lead 15 min, minimum length 2 min.
/// </summary>
public sealed class DevelopmentTriggerTests
{
    private const string AsRunFolder = "as-run";
    private const string AsRunFile = "as-run.jsonl";
    private const string RunningOrdersFolder = "running-orders";
    private const string Route = "/control/prepare";
    private const string Started = """{"outcome":"started","programme_id":"2026-12-15.1"}""";
    private const string Busy = """{"outcome":"busy"}""";
    private const string UnknownFeed = """{"error":"unknown_feed"}""";
    private const string NamedShow = "named-show";
    private const string OffAir = """{"outcome":"off_air"}""";

    /// <summary>The log line of a run that ended written: the runner has handed the programme to playout and its backstop is gone.</summary>
    private const string WrittenLog = "Preparation ended: Written, reason (null).";

    /// <summary>The start of the log line of a run that ended, whatever its outcome.</summary>
    private const string PreparationEndedLog = "Preparation ended: ";
    private static readonly DateTimeOffset s_hardOut = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Development <c>programme_id</c>: a trigger gives 202 with the day's id and sequence 1; the run's <c>start_at</c> is now and
    /// its <c>hard_out_at</c> the day's.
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
        Assert.Equal((ProgrammeRig.Now, s_hardOut), (order.StartAt, order.HardOutAt));
    }

    /// <summary>Day's programme still airs: after a triggered run has aired, the day's scheduled programme prepares and airs.</summary>
    [Fact]
    public async Task PostPrepare_BeforeTheScheduledRun_LeavesTheDaysProgrammeToAirAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 6, 30, 0, TimeSpan.Zero), scheduler: true);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The hall opens."));
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");

        // Act
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m == WrittenLog) == 2);
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await AirAsync(rig, "2026-12-15");

        // Assert
        IReadOnlyList<AsRunEntry> records = rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15");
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
        await AirDevelopmentRunAsync(rig, "2026-12-15.1");

        // Act
        rig.Time.Advance(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero) - rig.Time.GetUtcNow());
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Count(m => m.StartsWith(PreparationEndedLog, StringComparison.Ordinal)) == 2);

        // Assert
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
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
        Assert.Equal("""{"outcome":"started","programme_id":"2026-12-15.2"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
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
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, "2026-12-15")));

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
    /// A running order of an earlier run that the playout start-up scan adopts holds the programme gate; a trigger gives
    /// 409 busy until playout ends that programme, then 202.
    /// </summary>
    [Fact]
    public async Task PostPrepare_WhileStartupScanHoldsAdoptedProgramme_GivesBusyUntilItEndsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, configure: b =>
        {
            StateRootPaths paths = new(b.Configuration[HostSettings.StateRootKey]!);
            new RunningOrderStore(paths).WriteAsync(PlayoutRig.Order(s_hardOut), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        });

        // Act
        using HttpResponseMessage whileAdopted = await rig.Host.PostAsync(Route);
        rig.Time.Advance(PlayoutRig.StartAt - rig.Time.GetUtcNow());
        await AirAsync(rig, "2026-12-15");
        using HttpResponseMessage afterEnd = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, whileAdopted.StatusCode);
        Assert.Equal(Busy, await whileAdopted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Accepted, afterEnd.StatusCode);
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
    [InlineData(6, 0, 202, Started)]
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

    /// <summary>A non-loopback and a missing remote address each give 403 with no body.</summary>
    /// <param name="address">The remote address, or null for none.</param>
    [Theory]
    [InlineData("192.0.2.10")]
    [InlineData("192.0.2.1")]
    [InlineData(null)]
    public async Task PostPrepare_RemoteAddressNotLoopback_Gives403Async(string? address)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        rig.Host.RemoteAddress = address is null ? null : IPAddress.Parse(address);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(rig.Model.Requests);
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
    /// Any other failure (here the as-run log cannot be written) gives 500 with no body and frees the
    /// programme gate, so the next trigger starts.
    /// </summary>
    [Fact]
    public async Task PostPrepare_OtherFailure_Gives500WithNoBodyAndFreesTheGateAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new DateTimeOffset(2026, 12, 15, 21, 50, 0, TimeSpan.Zero));
        string asRun = Path.Combine(rig.Host.StateRoot, AsRunFolder, AsRunFile);
        Directory.CreateDirectory(asRun);

        // Act
        using HttpResponseMessage failed = await rig.Host.PostAsync(Route);
        Directory.Delete(asRun);
        using HttpResponseMessage next = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Empty(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Accepted, next.StatusCode);
        Assert.Equal(Started, await next.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A trigger inside the on-air hours when now + lead is later than <c>hard_out_at</c> −
    /// <c>MinimumLength</c> (21:50 + 15 min &gt; 21:58) gives 202 started, starts no run, writes no running order and no counter, and records
    /// one skip <c>missed_slot</c> under the development id.
    /// </summary>
    [Fact]
    public async Task PostPrepare_PastTheMissedSlotLimit_RecordsMissedSlotUnderDevelopmentIdAsync()
    {
        // Arrange
        DateTimeOffset now = new(2026, 12, 15, 21, 50, 0, TimeSpan.Zero);
        using ProgrammeRig rig = await StartAsync(now);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(Started, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15.1"));
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.MissedSlot, now), (record.Kind, record.Outcome, record.Reason, record.ScheduledAt));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, "programmes")));
        Assert.Equal(0, rig.Speech.CardRequests);
        Assert.Empty(rig.Model.Requests);
        using HttpResponseMessage second = await rig.Host.PostAsync(Route);
        Assert.Equal("""{"outcome":"started","programme_id":"2026-12-15.2"}""", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A triggered run that ends skipped (no items and no pair pool: <c>content_omitted</c>) frees the programme gate: the next trigger starts.</summary>
    [Fact]
    public async Task PostPrepare_AfterASkippedRun_StartsTheNextRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15.1").Count == 1);

        // Act
        using HttpResponseMessage second = await PostWhenGateFreeAsync(rig);

        // Assert
        Assert.Equal(AsRunReason.ContentOmitted, Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15.1")).Reason);
        Assert.Equal("""{"outcome":"started","programme_id":"2026-12-15.2"}""", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A failure in the background part of a triggered run (the skip cannot be recorded) is logged and frees the programme gate.</summary>
    [Fact]
    public async Task PostPrepare_RunFailsInTheBackground_LogsAndFreesTheGateAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now);
        string asRun = Path.Combine(rig.Host.StateRoot, AsRunFolder, AsRunFile);
        Directory.CreateDirectory(asRun);
        using HttpResponseMessage first = await rig.Host.PostAsync(Route);
        await Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Any(m => m.StartsWith("Development run 2026-12-15.1 failed.", StringComparison.Ordinal)));
        Directory.Delete(asRun);

        // Act
        using HttpResponseMessage second = await PostWhenGateFreeAsync(rig);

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
            ExecutorBinding only = new StartMessageExecutor(started).BindExecutor();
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
    /// and starts nothing: the gate stays free, and the next run has the first sequence number.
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
        await WaitForGateFreeAsync(rig);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(Route + query);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(UnknownFeed, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using HttpResponseMessage next = await rig.Host.PostAsync(Route);
        Assert.Equal(Started, await next.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>While the gate is held an unknown show still gives 400, and a configured one gives 409 busy.</summary>
    [Fact]
    public async Task PostPrepare_NamedShowWhileTheGateIsHeld_ChecksTheShowFirstAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(ProgrammeRig.Now, adjust: AddNamedShow);
        await rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken);

        // Act
        using HttpResponseMessage unknown = await rig.Host.PostAsync(Route + "?feed=unknown-show");
        using HttpResponseMessage known = await rig.Host.PostAsync(Route + "?feed=" + NamedShow);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, known.StatusCode);
        Assert.Equal(Busy, await known.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Waits until the run's task has freed the programme gate (it releases it just after its last record or log line), then posts.</summary>
    private static async Task<HttpResponseMessage> PostWhenGateFreeAsync(ProgrammeRig rig)
    {
        await WaitForGateFreeAsync(rig).ConfigureAwait(false);
        return await rig.Host.PostAsync(Route).ConfigureAwait(false);
    }

    /// <summary>Waits until the programme gate is free: a probe takes it and gives it back at once.</summary>
    private static Task WaitForGateFreeAsync(ProgrammeRig rig)
    {
        ProgrammeGate gate = rig.Services.GetRequiredService<ProgrammeGate>();
        return Eventually.HoldsAsync(() =>
        {
            bool free = gate.TryTake();
            if (free)
            {
                gate.Release();
            }

            return free;
        });
    }

    private static FeedDefinition LastingShow() => DirectorTestHost.Show(NamedShow) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Adds the lasting show that a request names after the podcast feed of the test feed list.</summary>
    private static void AddNamedShow(IDictionary<string, string?> values) => DirectorTestHost.AddShow(values, 3, LastingShow());

    /// <summary>Starts a rig with a scripted player on the rig's clock, and the scheduler when asked.</summary>
    private static Task<ProgrammeRig> StartAsync(DateTimeOffset now, bool scheduler = false, Action<WebApplicationBuilder>? configure = null, Action<IDictionary<string, string?>>? adjust = null) =>
        ProgrammeRig.StartAsync(
            adjust,
            configure: b =>
            {
                b.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer((FakeTimeProvider)sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(5)));
                if (scheduler)
                {
                    b.Services.AddPreparationScheduler();
                }

                configure?.Invoke(b);
            },
            now: now);

    /// <summary>Triggers a development run and airs its running order.</summary>
    private static async Task AirDevelopmentRunAsync(ProgrammeRig rig, string programmeId)
    {
        using HttpResponseMessage response = await rig.Host.PostAsync(Route).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await Eventually.HoldsAsync(() => File.Exists(OrderPath(rig, programmeId))).ConfigureAwait(false);
        await AirAsync(rig, programmeId).ConfigureAwait(false);
    }

    /// <summary>
    /// Advances the clock by each entry gap of the programme's running order once playout waits on it (the scripted player moves
    /// the clock through each play), then waits until every entry has played and playout has freed the programme gate, which it
    /// does just after the last as-run record.
    /// </summary>
    private static async Task AirAsync(ProgrammeRig rig, string programmeId)
    {
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;
        foreach (RunningOrderEntry entry in order.Entries.Where(e => e.GapAfter > 0))
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(entry.GapAfter)).ConfigureAwait(false);
        }

        await Eventually.HoldsAsync(() => Played(rig, programmeId) == order.Entries.Count).ConfigureAwait(false);
        await WaitForGateFreeAsync(rig).ConfigureAwait(false);
    }

    private static int Played(ProgrammeRig rig, string programmeId) =>
        rig.Services.GetRequiredService<AsRunReader>().RecordsOf(programmeId).Count(r => r.Outcome == AsRunOutcome.Played);

    private static string OrderPath(ProgrammeRig rig, string programmeId) => Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, programmeId + ".json");

    /// <summary>Keeps the start message of the run and ends the run without a programme.</summary>
    private sealed class StartMessageExecutor(TaskCompletionSource<PrepareProgramme> started) : Executor<PrepareProgramme, ProgrammeOutcome>("start-message")
    {
        public override ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            started.TrySetResult(message);
            return ValueTask.FromResult(ProgrammeOutcome.Skipped(message.ProgrammeId, AsRunReason.ContentOmitted));
        }
    }
}
