// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the routes <c>POST /control/pause</c> and <c>POST /control/resume</c>. Unless a test says otherwise the timetable has one block
/// for each day, prepared from 06:45, from 07:00 to 22:00, and the time is 06:45.
/// </summary>
public sealed class ControlRoutesTests
{
    private const string PauseRoute = "/control/pause";
    private const string ResumeRoute = "/control/resume";
    private const string TriggerRoute = "/control/prepare";
    private const string DayBlock = "2026-12-15T0700";
    private const string Paused = """{"broadcast":"paused","since":"2026-12-15T06:45:00+00:00","running":[]}""";
    private const string PauseFile = """{"since":"2026-12-15T06:45:00+00:00"}""";
    private const string OnAir = """{"broadcast":"on_air"}""";
    private const string Busy = """{"outcome":"busy"}""";
    private static readonly DateTimeOffset s_end = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A pause is stored and holds until the resume. Another pause changes nothing, also not the time since when, and a resume without a pause
    /// gives the state on the air too.
    /// </summary>
    [Fact]
    public async Task PostPause_NothingRuns_HoldsUntilTheResumeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();

        // Act
        string first = await PostAsync(rig, PauseRoute);
        string file = await File.ReadAllTextAsync(FileOf(rig), TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(10));
        string again = await PostAsync(rig, PauseRoute);
        string fileAgain = await File.ReadAllTextAsync(FileOf(rig), TestContext.Current.CancellationToken);
        string resumed = await PostAsync(rig, ResumeRoute);
        bool kept = File.Exists(FileOf(rig));
        string resumedAgain = await PostAsync(rig, ResumeRoute);

        // Assert
        Assert.Equal([Paused, Paused], [first, again]);
        Assert.Equal([PauseFile, PauseFile], [file, fileAgain]);
        Assert.Equal([OnAir, OnAir], [resumed, resumedAgain]);
        Assert.False(kept);
    }

    /// <summary>With an empty timetable a pause is accepted and kept; the state is paused until the resume, and none after it.</summary>
    [Fact]
    public async Task PostPause_EmptyTimetable_IsKeptUntilTheResumeAsync()
    {
        // Arrange
        const string None = """{"broadcast":"none"}""";
        using ProgrammeRig rig = await StartAsync(adjust: _ => { });

        // Act
        string before = await PostAsync(rig, ResumeRoute);
        string first = await PostAsync(rig, PauseRoute);
        using ProgrammeRig restarted = await rig.RestartOnCopyAsync(ProgrammeRig.Now.AddHours(1));
        string again = await PostAsync(restarted, PauseRoute);
        string resumed = await PostAsync(restarted, ResumeRoute);

        // Assert
        Assert.Equal([None, Paused, Paused, None], [before, first, again, resumed]);
    }

    /// <summary>
    /// A pause during an entry: the reply says that an entry still plays, the entry ends <c>played</c>, a later call says that nothing runs, and
    /// nothing of the broadcast follows. Until then a development run is busy.
    /// </summary>
    [Fact]
    public async Task PostPause_EntryOnAir_LetsItEndAndStartsNoOtherAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(PlayoutRig.StartAt, configure: b => runs.Register(Seed(b).Services), script: [ScriptedResult.Played, ScriptedResult.Held]);
        await Player(rig).WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        string whilePlaying = await PostAsync(rig, PauseRoute);
        string trigger = await PostAsync(rig, TriggerRoute, HttpStatusCode.Conflict);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        string stillPlaying = await PostAsync(rig, PauseRoute);
        Player(rig).ReleaseHeld();
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        string afterIt = await PostAsync(rig, PauseRoute);
        await rig.Time.WaitForTimerAsync(s_end - rig.Time.GetUtcNow(), TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromHours(1));
        string triggerAfterIt = await PostAsync(rig, TriggerRoute, HttpStatusCode.Accepted);

        // Assert
        Assert.Equal(whilePlaying, stillPlaying);
        Assert.StartsWith("""{"broadcast":"pausing","since":"2026-12-15T07:00:0""", whilePlaying, StringComparison.Ordinal);
        Assert.EndsWith("\"running\":[\"entry\"]}", whilePlaying, StringComparison.Ordinal);
        Assert.Equal(Busy, trigger);
        Assert.Equal(whilePlaying.Replace("pausing", "paused", StringComparison.Ordinal).Replace("\"entry\"", string.Empty, StringComparison.Ordinal), afterIt);
        Assert.Contains("\"outcome\":\"started\"", triggerAfterIt, StringComparison.Ordinal);
        Assert.Equal(2, Player(rig).Plays.Count);
        Assert.Equal(
            [(EntryKind.Ident, AsRunEvent.Started, null), (EntryKind.Ident, AsRunEvent.Ended, AsRunOutcome.Played)],
            Records(rig, DayBlock).Select(r => (r.Kind, r.Event, r.Outcome)));
    }

    /// <summary>
    /// A pause during a preparation: it goes on to its end and its running order is written, but it does not air before the resume.
    /// </summary>
    [Fact]
    public async Task PostPause_PreparationRuns_LetsItEndAndAirsNothingAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(PlayoutRig.StartAt, configure: b =>
        {
            runs.Register(b.Services);
            b.Services.AddPreparationScheduler();
        });
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);

        string paused = Paused.Replace("06:45", "07:00", StringComparison.Ordinal);

        // Act
        string whilePreparing = await PostAsync(rig, PauseRoute);
        string trigger = await PostAsync(rig, TriggerRoute, HttpStatusCode.Conflict);
        await StateSeed.RunningOrderAsync(rig.Host.StateRoot, PlayoutRig.Order(s_end));
        runs.End(DayBlock, ProgrammeOutcome.Written(DayBlock));
        await Eventually.HoldsAsync(() => PostAsync(rig, PauseRoute).GetAwaiter().GetResult() == paused);
        rig.Time.Advance(TimeSpan.FromMinutes(20));
        int playsInThePause = Player(rig).Plays.Count;
        string resumed = await PostAsync(rig, ResumeRoute);
        await Eventually.HoldsAsync(() => Player(rig).Plays.Count > 0);

        // Assert
        Assert.Equal("""{"broadcast":"pausing","since":"2026-12-15T07:00:00+00:00","running":["preparation"]}""", whilePreparing);
        Assert.Equal(Busy, trigger);
        Assert.Empty(runs.Cancelled);
        Assert.Equal(0, playsInThePause);
        Assert.Equal(OnAir, resumed);
        Assert.True(Player(rig).Plays[0].StartedAt >= PlayoutRig.StartAt.AddMinutes(20));
    }

    /// <summary>A pause during a download for the stock: it goes on to its end, and no other one starts before the resume.</summary>
    [Fact]
    public async Task PostPause_StockDownloads_LetsItEndAndStartsNoOtherAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_end.AddHours(1));
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string[] paths = ["/episodes/1.mp3", "/episodes/2.mp3"];
        rig.Enclosures.Script(paths[0], ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task });
        rig.Enclosures.Script(paths[1], ClipAnswer.Bytes(GeneratedMp3.Build(25, "another")));
        await rig.SeedEpisodesAsync(
            rig.Episode(1) with { PublishedAt = ProgrammeRig.Now.AddHours(-1) },
            rig.Episode(2) with { PublishedAt = ProgrammeRig.Now.AddHours(-2) });
        EpisodeStock stock = ActivatorUtilities.CreateInstance<EpisodeStock>(rig.Services);
        Task look = stock.LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Enclosures.RequestsTo(paths[0]).Count == 1 || look.IsCompleted);

        // Act
        string whileDownloading = await PostAsync(rig, PauseRoute);
        body.SetResult();
        await look.ConfigureAwait(true);
        string afterIt = await PostAsync(rig, PauseRoute);
        await stock.LookAsync(TestContext.Current.CancellationToken);
        int inThePause = rig.Enclosures.RequestsTo(paths[1]).Count;
        await PostAsync(rig, ResumeRoute);
        await stock.LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("""{"broadcast":"pausing","since":"2026-12-15T23:00:00+00:00","running":["download"]}""", whileDownloading);
        Assert.Equal("""{"broadcast":"paused","since":"2026-12-15T23:00:00+00:00","running":[]}""", afterIt);
        Assert.Contains(await rig.StoredEpisodesAsync(EpisodeStoreSeed.FeedId), e => e.EpisodeId.EndsWith("/1", StringComparison.Ordinal) && e.Sha256 is not null);
        Assert.Equal((0, 1), (inThePause, rig.Enclosures.RequestsTo(paths[1]).Count));
    }

    /// <summary>
    /// In a pause a development run plays, and a resume during it is busy and changes nothing: the broadcast stays paused also after the run,
    /// until the next resume.
    /// </summary>
    [Fact]
    public async Task PostResume_DevelopmentRunIsOn_GivesBusyAndStaysPausedAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(PlayoutRig.StartAt, configure: b => runs.Register(b.Services));
        await PostAsync(rig, PauseRoute);
        await PostAsync(rig, TriggerRoute + "?blocks=1&minutes=10", HttpStatusCode.Accepted);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);

        // Act
        string during = await PostAsync(rig, ResumeRoute, HttpStatusCode.Conflict);
        string pauseDuring = await PostAsync(rig, PauseRoute);
        bool kept = File.Exists(FileOf(rig));
        await StateSeed.RunningOrderAsync(rig.Host.StateRoot, PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(10)) with { ProgrammeId = "2026-12-15.1" });
        runs.End("2026-12-15.1", ProgrammeOutcome.Written("2026-12-15.1"));
        for (int gap = 0; gap < 6; gap++)
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
        }

        await rig.Time.AdvanceToTheLastMinuteAsync(PlayoutRig.StartAt.AddMinutes(10));

        await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<BroadcastControl>().DevelopmentRun is null);
        string after = await PostAsync(rig, PauseRoute);
        string resumed = await PostAsync(rig, ResumeRoute);

        // Assert
        Assert.Equal(Busy, during);
        Assert.True(kept);
        Assert.Equal(["""{"broadcast":"paused","since":"2026-12-15T07:00:00+00:00","running":[]}"""], new[] { pauseDuring, after }.Distinct());
        Assert.Equal(OnAir, resumed);
        Assert.Equal(7, Records(rig, "2026-12-15.1").Count(r => r.Outcome == AsRunOutcome.Played));
        Assert.Empty(Records(rig, DayBlock));
    }

    /// <summary>
    /// The file of a development run cannot be removed when the run ends: the run is over all the same, with one warning, and a resume ends the
    /// pause. The next start of the host finds that the run has ended: it prepares and plays nothing of it again and removes the file.
    /// </summary>
    [Fact]
    public async Task PostResume_FileOfTheEndedRunWasNotRemoved_ResumesAndTheNextStartRemovesItAsync()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        const string Run = "2026-12-15.1";
        HeldRuns runs = new();
        using ProgrammeRig first = await StartAsync(PlayoutRig.StartAt, configure: b => runs.Register(b.Services));
        await PostAsync(first, PauseRoute);
        await PostAsync(first, TriggerRoute + "?blocks=1&minutes=10", HttpStatusCode.Accepted);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        await StateSeed.RunningOrderAsync(first.Host.StateRoot, PlayoutRig.Order(PlayoutRig.StartAt.AddMinutes(10)) with { ProgrammeId = Run });

        // Act
        using (new FileStream(RunFileOf(first), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            runs.End(Run, ProgrammeOutcome.Written(Run));
            for (int gap = 0; gap < 6; gap++)
            {
                await first.Time.AdvanceTimerAsync(TimeSpan.FromMilliseconds(500));
            }

            await first.Time.AdvanceToTheLastMinuteAsync(PlayoutRig.StartAt.AddMinutes(10));

            await Eventually.HoldsAsync(() => first.Services.GetRequiredService<BroadcastControl>().DevelopmentRun is null);
        }

        bool stayed = File.Exists(RunFileOf(first));
        string resumed = await PostAsync(first, ResumeRoute);
        using ProgrammeRig second = await first.RestartOnCopyAsync(PlayoutRig.StartAt.AddMinutes(20));
        await Eventually.HoldsAsync(() => second.Services.GetRequiredService<BroadcastControl>().DevelopmentRun is null);

        // Assert
        Assert.True(stayed);
        Assert.Equal("The file of the development run was not removed (IOException).", Assert.Single(first.Host.Logs.Messages, m => m.StartsWith("The file of the development run ", StringComparison.Ordinal)));
        Assert.Equal(OnAir, resumed);
        Assert.False(File.Exists(RunFileOf(second)));
        Assert.Single(runs.Started);
        Assert.Empty(Player(second).Plays);
    }

    /// <summary>
    /// After a restart in a pause the broadcast is still paused: an unfinished preparation waits with its checkpoints and goes on from them at
    /// the resume.
    /// </summary>
    [Fact]
    public async Task Restart_InThePause_WaitsForTheResumeWithTheUnfinishedPreparationAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig first = await StartAsync(configure: b =>
        {
            runs.Register(b.Services);
            b.Services.AddPreparationScheduler();
        });
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        await PostAsync(first, PauseRoute);

        // Act
        using ProgrammeRig second = await first.RestartOnCopyAsync(ProgrammeRig.Now.AddMinutes(5));
        await Eventually.HoldsAsync(() => second.Host.Logs.Messages.Contains("The broadcast is paused; the preparation of " + DayBlock + " waits for the resume."));
        string paused = await PostAsync(second, PauseRoute);
        int startedInThePause = runs.Started.Count;
        bool kept = Directory.Exists(Path.Combine(second.Host.StateRoot, "checkpoints", DayBlock));
        await PostAsync(second, ResumeRoute);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);

        // Assert
        Assert.Equal(Paused, paused);
        Assert.Equal(1, startedInThePause);
        Assert.True(kept);
        Assert.Single(second.Host.Logs.Messages, m => m.StartsWith("Preparation of " + DayBlock + " resumed after step ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A pause file that cannot be read holds the broadcast from the start of the host until the resume; one error line gives the kind of
    /// fault and nothing of the file.
    /// </summary>
    /// <param name="content">The content of the file.</param>
    [Theory]
    [InlineData("hidden-text")]
    [InlineData("null")]
    [InlineData("""{"other":"hidden-text"}""")]
    [InlineData("""{"since":"hidden-text"}""")]
    public async Task Restart_PauseFileUnreadable_StaysPausedUntilTheResumeAsync(string content)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(PlayoutRig.StartAt, configure: b =>
        {
            Seed(b);
            string file = Path.Combine(b.Configuration[HostSettings.StateRootKey]!, "playout", "pause.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        });

        // Act
        await rig.Time.WaitForTimerAsync(s_end - PlayoutRig.StartAt, TestContext.Current.CancellationToken);
        int playsInThePause = Player(rig).Plays.Count;
        string paused = await PostAsync(rig, PauseRoute);
        string resumed = await PostAsync(rig, ResumeRoute);
        bool kept = File.Exists(FileOf(rig));
        await Eventually.HoldsAsync(() => Player(rig).Plays.Count > 0);

        // Assert
        Assert.Equal(0, playsInThePause);
        Assert.Equal("""{"broadcast":"paused","since":"2026-12-15T07:00:00+00:00","running":[]}""", paused);
        Assert.Equal(OnAir, resumed);
        Assert.False(kept);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("The pause file is not readable (", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("hidden-text", StringComparison.Ordinal));
    }

    /// <summary>A pause that cannot be stored gives 500 with no body and changes nothing: the broadcast is not paused, so a development run is busy.</summary>
    [Fact]
    public async Task PostPause_FileCannotBeWritten_Gives500AndChangesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        Directory.CreateDirectory(FileOf(rig));

        // Act
        string failed = await PostAsync(rig, PauseRoute, HttpStatusCode.InternalServerError);
        string trigger = await PostAsync(rig, TriggerRoute + "?minutes=5", HttpStatusCode.Conflict, at: PlayoutRig.StartAt);
        Directory.Delete(FileOf(rig));
        string next = await PostAsync(rig, PauseRoute);

        // Assert
        Assert.Empty(failed);
        Assert.Equal(Busy, trigger);
        Assert.Equal("""{"broadcast":"paused","since":"2026-12-15T07:00:00+00:00","running":[]}""", next);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Broadcast pause failed.", StringComparison.Ordinal));
    }

    /// <summary>A resume whose file cannot be removed gives 500 with no body and changes nothing: the broadcast stays paused.</summary>
    [Fact]
    public async Task PostResume_FileCannotBeRemoved_Gives500AndStaysPausedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await PostAsync(rig, PauseRoute);
        File.Delete(FileOf(rig));
        Directory.CreateDirectory(FileOf(rig));

        // Act
        string failed = await PostAsync(rig, ResumeRoute, HttpStatusCode.InternalServerError);
        string still = await PostAsync(rig, PauseRoute);

        // Assert
        Assert.Empty(failed);
        Assert.Equal(Paused, still);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("Broadcast resume failed.", StringComparison.Ordinal));
    }

    /// <summary>A caller that goes away while its call waits for another change of the broadcast changes nothing, and no error line tells of it.</summary>
    /// <param name="route">The route.</param>
    [Theory]
    [InlineData(PauseRoute)]
    [InlineData(ResumeRoute)]
    public async Task Post_CallerLeavesWhileItWaits_LogsNoErrorAsync(string route)
    {
        // Arrange
        ListLoggerProvider errors = new(LogLevel.Error);
        using ProgrammeRig rig = await StartAsync(configure: b => b.Logging.AddProvider(errors));
        await PostAsync(rig, PauseRoute);
        TaskCompletionSource<DevelopmentRun> plan = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DevelopmentRun?> other = rig.Services.GetRequiredService<BroadcastControl>().TryStartRunAsync(() => plan.Task, TestContext.Current.CancellationToken);

        // Act
        await rig.Host.PostAndLeaveAsync(route);
        plan.SetResult(PlayoutRig.Run("2026-12-15.1"));
        await other.ConfigureAwait(true);

        // Assert
        Assert.Empty(errors.Messages);
        Assert.Equal(PauseFile, await File.ReadAllTextAsync(FileOf(rig), TestContext.Current.CancellationToken));
    }

    /// <summary>Without the control token both routes give 401 and change nothing.</summary>
    /// <param name="route">The route.</param>
    /// <param name="credential">The bearer token; null for none.</param>
    [Theory]
    [InlineData(PauseRoute, null)]
    [InlineData(PauseRoute, "wrong-token")]
    [InlineData(PauseRoute, DirectorTestHost.ReadOnlyToken)]
    [InlineData(ResumeRoute, null)]
    [InlineData(ResumeRoute, "wrong-token")]
    [InlineData(ResumeRoute, DirectorTestHost.ReadOnlyToken)]
    public async Task Post_NoControlToken_Gives401AndChangesNothingAsync(string route, string? credential)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        bool paused = route == ResumeRoute;
        if (paused)
        {
            await PostAsync(rig, PauseRoute);
        }

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(route, credential);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(paused, File.Exists(FileOf(rig)));
    }

    /// <summary>
    /// From an address that is not loopback, and without one, both routes give 403 with the control token, change nothing and write one line.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="address">The remote address; null for none.</param>
    [Theory]
    [InlineData(PauseRoute, "192.0.2.1")]
    [InlineData(PauseRoute, null)]
    [InlineData(ResumeRoute, "192.0.2.1")]
    [InlineData(ResumeRoute, null)]
    public async Task Post_RemoteAddressNotLoopback_Gives403AndChangesNothingAsync(string route, string? address)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        bool paused = route == ResumeRoute;
        if (paused)
        {
            await PostAsync(rig, PauseRoute);
        }

        rig.Host.RemoteAddress = address is null ? null : IPAddress.Parse(address);

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync(route);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(paused, File.Exists(FileOf(rig)));
        Assert.Equal($"Route {route}: not from this machine; request refused.", Assert.Single(rig.Host.Logs.Messages, m => m.Contains("refused", StringComparison.Ordinal)));
    }

    /// <summary>Each accepted call and each refused one gives one log line, and no line has the token.</summary>
    [Fact]
    public async Task Post_EachCall_GivesOneLogLineWithoutTheTokenAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartAsync(PlayoutRig.StartAt, configure: b => runs.Register(b.Services));

        // Act
        await PostAsync(rig, TriggerRoute, HttpStatusCode.Conflict);
        await PostAsync(rig, PauseRoute);
        await PostAsync(rig, TriggerRoute + "?blocks=7", HttpStatusCode.BadRequest);
        await PostAsync(rig, TriggerRoute + "?blocks=2&minutes=10", HttpStatusCode.Accepted);
        await PostAsync(rig, ResumeRoute, HttpStatusCode.Conflict);
        await Eventually.HoldsAsync(() => runs.Started.Count == 2);
        runs.End("2026-12-15.1");
        runs.End("2026-12-15.2");
        await Eventually.HoldsAsync(() => rig.Services.GetRequiredService<BroadcastControl>().DevelopmentRun is null);
        await PostAsync(rig, ResumeRoute);

        // Assert
        Assert.Equal(
            [
                "Development run refused: busy.",
                "Broadcast pause: paused, running: none.",
                "Development run refused: invalid_run.",
                "Development run 2026-12-15.1 started: 2 blocks of 10 minutes.",
                "Broadcast resume: busy.",
                "Broadcast resume: on_air.",
            ],
            rig.Host.Logs.Messages.Where(m => m.StartsWith("Broadcast ", StringComparison.Ordinal) || m.StartsWith("Development run ", StringComparison.Ordinal)));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains(HostTestConfig.ControlToken, StringComparison.Ordinal));
    }

    /// <summary>The feeds are fetched in a pause as without one.</summary>
    [Fact]
    public async Task PostPause_FeedIsDue_IsFetchedInThePauseAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ProgrammeRig rig = await StartAsync(
            adjust: values =>
            {
                DirectorTestHost.AddDayBlock(values);
                DirectorTestHost.ServeOnlyFirstFeed(values, server.FeedUrl);
                DirectorTestHost.AddShow(values, 1, DirectorTestHost.PodcastShow with { Kind = ShowKind.Lasting, MaxItemAge = null });
            },
            configure: b =>
            {
                server.PinFeedClient(b.Services);
                b.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<FetchEtiquetteRegistry>(services, new FixedRandom(0.5)));
                b.Services.AddFeedSourceService();
            });
        await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(3), TestContext.Current.CancellationToken);
        await PostAsync(rig, PauseRoute);

        // Act
        rig.Time.Advance(TimeSpan.FromHours(3));
        await Eventually.HoldsAsync(() => server.RequestsTo(FakeFeedServer.FeedPath).Count == 2);

        // Assert
        Assert.Equal(Paused, await PostAsync(rig, PauseRoute));
    }

    /// <summary>Starts a rig with a scripted player on the rig's clock, which can play from the start of the host on, and the timetable of one block for each day.</summary>
    private static Task<ProgrammeRig> StartAsync(
        DateTimeOffset? now = null,
        Action<WebApplicationBuilder>? configure = null,
        Action<IDictionary<string, string?>>? adjust = null,
        params ScriptedResult[] script) =>
        ProgrammeRig.StartAsync(
            adjust ?? DirectorTestHost.AddDayBlock,
            configure: b =>
            {
                b.Services.AddSingleton<IAudioPlayer>(sp =>
                {
                    ScriptedAudioPlayer player = new((FakeTimeProvider)sp.GetRequiredService<TimeProvider>(), TimeSpan.FromSeconds(5));
                    player.Script(script);
                    return player;
                });
                configure?.Invoke(b);
            },
            now: now);

    /// <summary>Writes the standard running order of the block of the day into the state root of a host that starts.</summary>
    private static WebApplicationBuilder Seed(WebApplicationBuilder builder)
    {
        StateSeed.RunningOrderAsync(builder.Configuration[HostSettings.StateRootKey]!, PlayoutRig.Order(s_end)).GetAwaiter().GetResult();
        return builder;
    }

    /// <summary>Posts to a control route with the control token, checks the status and gives the body.</summary>
    private static async Task<string> PostAsync(ProgrammeRig rig, string route, HttpStatusCode expected = HttpStatusCode.OK, DateTimeOffset? at = null)
    {
        if (at is { } then)
        {
            rig.Time.Advance(then - rig.Time.GetUtcNow());
        }

        using HttpResponseMessage response = await rig.Host.PostAsync(route).ConfigureAwait(false);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static string FileOf(ProgrammeRig rig) => Path.Combine(rig.Host.StateRoot, "playout", "pause.json");

    private static string RunFileOf(ProgrammeRig rig) => Path.Combine(rig.Host.StateRoot, "playout", "development-run.json");

    private static ScriptedAudioPlayer Player(ProgrammeRig rig) => (ScriptedAudioPlayer)rig.Services.GetRequiredService<IAudioPlayer>();

    private static IReadOnlyList<AsRunEntry> Records(ProgrammeRig rig, string programmeId) => rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId);
}
