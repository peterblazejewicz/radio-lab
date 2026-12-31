// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the podcast candidate executor: the ready path with a download from the fake enclosure server, the reuse of a stored
/// file, the retention sweep and the aired check at the start, the triggers, and one result on every failure; only a cancelled run
/// token ends it without a result. Over several shows: the walk over the episodes after a failed, refused or too long download, the
/// two downloads of one preparation, the reason of an omitted podcast, and the log lines of the choice. For a block with time for several
/// episodes: when the step ends, what it claims and frees, a restart, two preparations at once, and the repeat of an earlier block.
/// </summary>
public sealed class PodcastCandidateExecutorTests
{
    /// <summary>The size limit of an episode on the day with three blocks.</summary>
    private const int MaxEpisodeBytes = 1048576;

    private const string PodcastExecutorId = "podcast";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string ResultLinePrefix = "Podcast segment ";
    private const string PassedOverPrefix = "Show passed over: ";
    private const string ToAirPrefix = "Episode to air: ";
    private const string LostPrefix = "Episode lost: ";
    private const string DatedFeedId = "radio-podcast-en";
    private const string EpisodeIdPrefix = "https://podcast.example/episodes/";
    private const string TooLongText = "too_long";
    private const string FirstId = "2026-12-15T0600";
    private const string SecondId = "2026-12-15T1000";
    private const string RepeatId = "2026-12-15T1400";

    private static readonly DateTimeOffset s_requestedAt = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(10);
    private static readonly SegmentResult s_newsOmitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);
    private static readonly SegmentResult s_newsReady = new(SegmentKind.News, SegmentStatus.Ready, null, []);

    /// <summary>The time limit of one download: a third of the podcast budget of 1 min.</summary>
    private static readonly TimeSpan s_downloadLimit = TimeSpan.FromSeconds(20);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");
    private static readonly FeedDefinition s_showC = Lasting("show-c");

    /// <summary>The end of a block of 10 min: with the fit allowance of 180 s it holds an episode of at most 420 s.</summary>
    private static readonly DateTimeOffset s_shortEnd = new(2026, 12, 15, 7, 10, 0, TimeSpan.Zero);

    /// <summary>The end of a block of 30 min: with the fit allowance of 180 s it has 1620 s for episodes.</summary>
    private static readonly DateTimeOffset s_halfHourEnd = new(2026, 12, 15, 7, 30, 0, TimeSpan.Zero);

    /// <summary>A time at which the first block of the day is on air and the second one is prepared.</summary>
    private static readonly DateTimeOffset s_beforeSecondBlock = new(2026, 12, 15, 9, 45, 0, TimeSpan.Zero);

    /// <summary>
    /// Ready path: a store with one fresh, unrequested episode gives one ready podcast result with one <c>episode</c> entry: the SHA-256
    /// of the served bytes, the meter's seconds, "&lt;show&gt;: &lt;title&gt;", the credit and publisher link of the record and the
    /// episode id; the file is stored under its SHA-256 and the record holds the SHA-256 and the seconds; one enclosure request,
    /// no part file left, and no <c>speak</c> or writer call.
    /// </summary>
    [Fact]
    [Skill("download_episode", typeof(EnclosureDownload))]
    public async Task HandleAsync_FreshUnrequestedEpisode_DownloadsAndIsReadyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        byte[] served = GeneratedMp3.Build(25, "served");
        string sha256 = GeneratedMp3.Sha256(served);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(served));
        rig.Meter.Script(PartName(episode.EnclosureUrl), 14.4);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentKind.Podcast, SegmentStatus.Ready, null), (result.Kind, result.Status, result.Reason));
        SegmentEntry entry = Assert.Single(result.Entries);
        Assert.Equal(
            (EntryKind.Episode, sha256, 14.4, "Example Show: Placeholder episode 1", "Example credit line", "https://publisher.example/show"),
            (entry.Kind, entry.AudioKey, entry.Seconds, entry.DisplayText, entry.Credit, entry.PublisherLink));
        Assert.Equal(["https://podcast.example/episodes/1"], entry.RefIds);
        Assert.Equal(DatedFeedId, entry.FeedId);
        string file = Path.Combine(rig.Host.StateRoot, "episodes", sha256 + ".mp3");
        Assert.Equal(served, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal((sha256, 14.4), (stored.Sha256, stored.Seconds));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes"), "*.part*"));
        Assert.Empty(rig.Speech.Calls);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>The request time of the episode is in the store file when the fake enclosure server sees the request after robots.txt.</summary>
    [Fact]
    public async Task HandleAsync_EnclosureRequestArrives_RequestedAtIsAlreadyStoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        TaskCompletionSource reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(25), Hold: reply.Task));
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);

        // Act
        await rig.Enclosures.WaitForRequestsAsync(2);
        EpisodeRecord atRequest = Assert.Single(await rig.StoredEpisodesAsync());
        reply.SetResult();
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(s_requestedAt, atRequest.RequestedAt);
        Assert.Equal(SegmentStatus.Ready, result.Status);
    }

    /// <summary>A stored file is reused: ready with the SHA-256 and seconds of the record, 0 enclosure requests and 0 meter calls.</summary>
    [Fact]
    public async Task HandleAsync_StoredFile_IsReadyWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1, storedFrames: 25);
        await rig.SeedEpisodesAsync(episode);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        SegmentEntry entry = Assert.Single(result.Entries);
        Assert.Equal((episode.Sha256, episode.Seconds), (entry.AudioKey, (double?)entry.Seconds));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Empty(rig.Meter.Calls);
    }

    /// <summary>
    /// A show whose store is malformed or cannot be opened is passed over and logged; the other show plays, from its stored file or after a
    /// download.
    /// </summary>
    /// <param name="isLocked">Whether the store is held open; else it is malformed.</param>
    /// <param name="isStored">Whether the episode of the other show is stored; else it was never requested.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task HandleAsync_StoreOfOneShowUnreadable_TheOtherShowPlaysAsync(bool isLocked, bool isStored)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        EpisodeRecord other = rig.Episode(2, storedFrames: isStored ? 25 : null, show: s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(1, storedFrames: 25, show: s_showA));
        await SeedAsync(rig, s_showB, other);
        string store = new StateRootPaths(rig.Host.StateRoot).EpisodeStore(s_showA.Id);
        if (!isLocked)
        {
            await File.WriteAllTextAsync(store, "{", TestContext.Current.CancellationToken);
        }

        using FileStream? held = isLocked ? new(store, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        SegmentEntry entry = Assert.Single(result.Entries);
        Assert.Equal((s_showB.Id, other.EpisodeId, other.Sha256 ?? entry.AudioKey), (entry.FeedId, entry.RefIds[0], entry.AudioKey));
        Assert.Equal(isStored ? 0 : 1, rig.Enclosures.RequestsTo("/episodes/2.mp3").Count);
        Assert.Contains("Show passed over: feed show-a, store_unreadable.", Lines(rig, PassedOverPrefix));
        Assert.Equal(isLocked ? ["Episode store of show-a not read (IOException)."] : Array.Empty<string>(), Lines(rig, "Episode store of ").Distinct());
    }

    /// <summary>
    /// A stored file with other bytes than its name says, or that cannot be opened, is passed over and logged, and the next stored episode
    /// plays; alone it leaves the podcast out.
    /// </summary>
    /// <param name="isLocked">Whether the file is held open; else one byte is changed.</param>
    /// <param name="hasOther">Whether another show has a stored episode.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task HandleAsync_StoredFileDamaged_IsPassedOverAsync(bool isLocked, bool hasOther)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        EpisodeRecord damaged = rig.Episode(1, storedFrames: 25, show: s_showA);
        EpisodeRecord other = rig.Episode(2, storedFrames: 30, show: s_showB);
        await SeedAsync(rig, s_showA, damaged);
        await SeedAsync(rig, s_showB, hasOther ? [other] : []);
        string file = new StateRootPaths(rig.Host.StateRoot).EpisodeFile(damaged.Sha256!);
        if (!isLocked)
        {
            byte[] bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
            bytes[^1] ^= 1;
            await File.WriteAllBytesAsync(file, bytes, TestContext.Current.CancellationToken);
        }

        using FileStream? held = isLocked ? new(file, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(hasOther ? (SegmentStatus.Ready, null) : (SegmentStatus.Omitted, SegmentReason.EpisodeUnreadable), (result.Status, result.Reason));
        Assert.Equal(hasOther ? [other.Sha256!] : Array.Empty<string>(), result.Entries.Select(e => e.AudioKey));
        Assert.Equal([$"Episode file damaged: feed show-a, episode {damaged.EpisodeId}."], Lines(rig, "Episode file damaged: "));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>A download with the bytes that a damaged stored file should have takes the place of that file and plays.</summary>
    [Fact]
    public async Task HandleAsync_DownloadEqualsTheDamagedFile_ReplacesItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        EpisodeRecord damaged = rig.Episode(1, storedFrames: 25, show: s_showA);
        await SeedAsync(rig, s_showA, damaged);
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        string file = new StateRootPaths(rig.Host.StateRoot).EpisodeFile(damaged.Sha256!);
        byte[] bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(file, bytes[..^1], TestContext.Current.CancellationToken);
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Bytes(bytes));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((s_showB.Id, damaged.Sha256), (Assert.Single(result.Entries).FeedId, result.Entries[0].AudioKey));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>A damaged file after a failed download is the last episode tried, so it gives the reason.</summary>
    [Fact]
    public async Task HandleAsync_DamagedFileAfterAFailedDownload_IsOmittedEpisodeUnreadableAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        EpisodeRecord damaged = Older(rig.Episode(1, storedFrames: 25, show: s_showA));
        await SeedAsync(rig, s_showA, rig.Episode(2, show: s_showA), damaged);
        await File.WriteAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeFile(damaged.Sha256!), [1], TestContext.Current.CancellationToken);
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Status(404));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.EpisodeUnreadable), (result.Status, result.Reason));
        Assert.Equal(["/episodes/2.mp3"], EnclosurePaths(rig));
    }

    /// <summary>A news result of each status and a pairs result each start the run, which ends ready.</summary>
    /// <param name="kind">The kind of the trigger.</param>
    /// <param name="status">The status of the trigger.</param>
    [Theory]
    [InlineData(SegmentKind.News, SegmentStatus.Ready)]
    [InlineData(SegmentKind.News, SegmentStatus.Fallback)]
    [InlineData(SegmentKind.News, SegmentStatus.Omitted)]
    [InlineData(SegmentKind.Pairs, SegmentStatus.Ready)]
    public async Task HandleAsync_AnyTrigger_IsReadyAsync(SegmentKind kind, SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25));
        SegmentResult trigger = new(kind, status, status == SegmentStatus.Ready ? null : SegmentReason.NoItems, []);

        // Act
        SegmentResult result = await RunAsync(rig, trigger);

        // Assert
        Assert.Equal((SegmentKind.Podcast, SegmentStatus.Ready), (result.Kind, result.Status));
    }

    /// <summary>
    /// The window is read from the scope <c>programme</c>: there the run is ready; a window only in the default scope is no window,
    /// so the run gives <c>omitted</c>, <c>executor_failed</c> with no request.
    /// </summary>
    /// <param name="scope">The scope that holds the window.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="reason">The expected reason.</param>
    [Theory]
    [InlineData("programme", SegmentStatus.Ready, null)]
    [InlineData("", SegmentStatus.Omitted, SegmentReason.ExecutorFailed)]
    public async Task HandleAsync_WindowScope_IsReadOnlyFromProgrammeScopeAsync(string scope, SegmentStatus status, SegmentReason? reason)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        FakeWorkflowContext context = new();
        await context.QueueStateUpdateAsync("window", ProgrammeRig.Window(), scope, TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await Create(rig).HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((status, reason), (result.Status, result.Reason));
        Assert.Equal(reason is null ? 1 : 0, rig.Enclosures.RequestsTo(EnclosurePath).Count);
    }

    /// <summary>
    /// A failure of the state read gives <c>omitted</c>, <c>executor_failed</c>, also when it is an
    /// <see cref="OperationCanceledException"/> while the run token is not cancelled; one result line.
    /// </summary>
    /// <param name="cancelled">Whether the failure is a cancellation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_StateReadFails_IsOmittedExecutorFailedAsync(bool cancelled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        FakeWorkflowContext context = new(ProgrammeRig.Window())
        {
            ReadFailure = cancelled ? new OperationCanceledException() : new InvalidOperationException("state store failed"),
        };

        // Act
        SegmentResult result = await Create(rig).HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentKind.Podcast, SegmentStatus.Omitted, (SegmentReason?)SegmentReason.ExecutorFailed, 0), (result.Kind, result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(["Podcast segment Omitted (ExecutorFailed)."], ResultLines(rig));
    }

    /// <summary>A failure that is not a cancellation, raised after the run token is cancelled, propagates; no result and no result line.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { ReadFailure = new IOException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<SegmentResult> run = Create(rig).HandleAsync(s_newsOmitted, context, runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAsync<IOException>(() => run);
        Assert.Empty(ResultLines(rig));
    }

    /// <summary>
    /// At the start of a scheduled programme the file of the newest episode, which a scheduled programme aired, is deleted before the
    /// store is read, and the aired episode is passed over: the older, unrequested episode is downloaded and ready.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestAiredInScheduledProgramme_DeletesItsFileAndChoosesTheOlderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord aired = rig.Episode(2, storedFrames: 25, tag: "aired") with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30) };
        await rig.SeedEpisodesAsync(aired, rig.Episode(1));
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), aired.EpisodeId);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["https://podcast.example/episodes/1"], Assert.Single(result.Entries).RefIds);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", aired.Sha256 + ".mp3")));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
    }

    /// <summary>
    /// A body that stalls after its first bytes past a third of <c>Programme:PodcastBudget</c> (20 s here) on the fake clock is a failed
    /// download: with no other episode it gives <c>omitted</c>, <c>download_failed</c>; the part file held some of the first bytes while the body stalled and is gone after; one result line.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BodyStallsPastTheDownloadLimit_IsOmittedDownloadFailedAndPartIsGoneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        const int FirstBytes = 64 * GeneratedMp3.FrameBytes;
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(128), HoldBody: body.Task, BodyBeforeHold: FirstBytes));
        string episodes = Path.Combine(rig.Host.StateRoot, "episodes");
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);
        long partWhileStalled = await PartBytesAsync(Path.Combine(episodes, PartName(episode.EnclosureUrl)));

        // Act
        rig.Time.Advance(s_downloadLimit);
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.InRange(partWhileStalled, 1, FirstBytes);
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.DownloadFailed, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(Directory.EnumerateFiles(episodes, "*.part*"));
        Assert.Equal(["Podcast segment Omitted (DownloadFailed)."], ResultLines(rig));
    }

    /// <summary>A cancelled run token propagates out of the executor while the body stalls; no result and no result line.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledDuringDownload_ThrowsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: body.Task));
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<SegmentResult> run = Create(rig).HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask();
        await rig.Enclosures.WaitForRequestsAsync(2);

        // Act
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(ResultLines(rig));
    }

    /// <summary>
    /// A 404 and a 200 of type <c>text/html</c> each give <c>omitted</c>, <c>download_failed</c> with the held body never read: no
    /// stored file, no part file, no meter call, the request time in the record and no SHA-256; one result line.
    /// </summary>
    /// <param name="code">The status of the answer.</param>
    /// <param name="contentType">The <c>Content-Type</c> of the answer.</param>
    [Theory]
    [InlineData(404, "audio/mpeg")]
    [InlineData(200, "text/html")]
    public async Task HandleAsync_EnclosureNotMpegOk_IsOmittedDownloadFailedAsync(int code, string contentType)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        TaskCompletionSource neverSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(code, GeneratedMp3.Build(25), contentType, HoldBody: neverSent.Task));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.DownloadFailed, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes")));
        Assert.Empty(rig.Meter.Calls);
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal(s_requestedAt, stored.RequestedAt);
        Assert.Null(stored.Sha256);
        Assert.Equal(["Podcast segment Omitted (DownloadFailed)."], ResultLines(rig));
    }

    /// <summary>
    /// A downloaded file that the meter cannot read gives <c>omitted</c>, <c>episode_unreadable</c>: the URL was requested and the
    /// record holds its request time, but there is no stored file and no part file, and the record has no SHA-256 and no seconds; one
    /// result line.
    /// </summary>
    [Fact]
    public async Task HandleAsync_MeterCannotReadDownload_IsOmittedEpisodeUnreadableAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        rig.Meter.ScriptUnreadable(PartName(episode.EnclosureUrl));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.EpisodeUnreadable, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Single(rig.Meter.Calls);
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes")));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal(s_requestedAt, stored.RequestedAt);
        Assert.Null(stored.Sha256);
        Assert.Null(stored.Seconds);
        Assert.Equal(["Podcast segment Omitted (EpisodeUnreadable)."], ResultLines(rig));
    }

    /// <summary>
    /// An <see cref="OperationCanceledException"/> of no known token in the enclosure client's pipeline gives <c>omitted</c>,
    /// <c>executor_failed</c>, not <c>download_failed</c>; no enclosure request reaches the server and no part file is left.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EnclosureClientCancelledByNoToken_IsOmittedExecutorFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
            builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).AddHttpMessageHandler(() => new ProgrammeRig.ThrowingHandler(new OperationCanceledException())));
        await rig.SeedEpisodesAsync(rig.Episode(1));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.ExecutorFailed, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes")));
        Assert.Equal(["Podcast segment Omitted (ExecutorFailed)."], ResultLines(rig));
    }

    /// <summary>
    /// One download on a fresh host counts two requests of the enclosure host, robots.txt and the GET, on today's date in
    /// <c>source/hosts/&lt;host&gt;.json</c>, and the enclosure GET carries the radio's User-Agent and no <c>Accept-Encoding</c>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EpisodeDownloaded_CountsTheRequestAndSendsTheRadioHeadersAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "source", "hosts", "localhost.json")));
        FetchState? state = await rig.Services.GetRequiredService<FetchStateStore>().ReadAsync("localhost", TestContext.Current.CancellationToken);
        Assert.Equal((2, new DateOnly(2026, 12, 15)), (state!.RequestCount, state.RequestDay));
        ClipRequest request = Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+$", request.Header("user-agent"));
        Assert.Null(request.Header("accept-encoding"));
    }

    /// <summary>
    /// The budget expires while the meter measures: the committed file gets its record (SHA-256 and seconds) and the result is
    /// <c>omitted</c>, <c>budget_exhausted</c>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BudgetExpiresWhileMeasuring_RecordsTheCommittedFileAsync()
    {
        // Arrange
        TaskCompletionSource measuring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
        {
            builder.Services.RemoveAll<IEpisodeMeter>();
            builder.Services.AddSingleton<IEpisodeMeter>(new HeldMeter(measuring, release.Task));
        });
        await rig.SeedEpisodesAsync(rig.Episode(1));
        byte[] served = GeneratedMp3.Build(25);
        string sha256 = GeneratedMp3.Sha256(served);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(served));
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);
        await measuring.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        release.SetResult();
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.BudgetExhausted), (result.Status, result.Reason));
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", sha256 + ".mp3")));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal((sha256, 60.0), (stored.Sha256, stored.Seconds));
    }

    /// <summary>
    /// Three lasting shows and a dated one, the lasting ones with hand-written feeds of old episodes, over seven programme days with time
    /// for one episode each and with no news planned: the lasting shows take turns, each with a new episode, and the dated show, which has a
    /// fresh episode, never plays; each entry names its show and has the credit line of it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ThreeShowsOverSevenDays_TakeTurnsAsync()
    {
        // Arrange
        FeedDefinition[] shows = [s_showA, s_showB, s_showC];
        using ProgrammeRig rig = await StartAsync(shows);
        await rig.SeedEpisodesAsync(rig.Episode(1));
        foreach (FeedDefinition show in shows)
        {
            await MergeAsync(rig, show, [.. Enumerable.Range(1, 3).Select(n => rig.Episode(n, show: show) with { PublishedAt = ProgrammeRig.Now.AddYears(-n) })]);
        }

        List<(string? FeedId, string? Credit, string EpisodeId)> played = [];

        // Act
        for (int day = 0; day < 7; day++)
        {
            PrepareProgramme first = rig.ShowsWindow(programmeId: "2026-12-" + (15 + day));
            PrepareProgramme window = first with { Block = first.Block with { News = false, PlannedStart = first.StartAt.AddDays(day), End = first.StartAt.AddDays(day).AddMinutes(4) } };
            SegmentEntry entry = Assert.Single((await rig.CandidateAsync(window)).Entries);
            played.Add((entry.FeedId, entry.Credit, Assert.Single(entry.RefIds)));
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, window.ProgrammeId, window.StartAt, entry.FeedId, entry.RefIds[0]);
            await rig.Services.GetRequiredService<Reservations>().ReleaseAsync(window.ProgrammeId);
        }

        // Assert
        Assert.Equal(
            [
                ("show-a", "Credit line of show-a", EpisodeIdPrefix + "1"),
                ("show-b", "Credit line of show-b", EpisodeIdPrefix + "1"),
                ("show-c", "Credit line of show-c", EpisodeIdPrefix + "1"),
                ("show-a", "Credit line of show-a", EpisodeIdPrefix + "2"),
                ("show-b", "Credit line of show-b", EpisodeIdPrefix + "2"),
                ("show-c", "Credit line of show-c", EpisodeIdPrefix + "2"),
                ("show-a", "Credit line of show-a", EpisodeIdPrefix + "3"),
            ],
            played);
    }

    /// <summary>
    /// A record of the as-run log without a feed id counts for the dated show, although a lasting show stands before it in the list: its
    /// aired episode is not chosen.
    /// </summary>
    [Fact]
    public async Task HandleAsync_AiredRecordWithoutFeedId_CountsForTheDatedShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            DirectorTestHost.AddShow(values, 2, s_showA);
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.PodcastShow);
        });
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25));
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), EpisodeStoreSeed.EpisodeId(1));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window(shows: [s_showA.Id, DatedFeedId]));

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// An episode with no length in the feed is measured after its download; with 421 s it is one second too long, so the next episode of
    /// the show plays. The file of the first one is kept for a later programme.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TooLongAfterTheDownload_TakesTheNextAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        EpisodeRecord tooLong = rig.Episode(2, feedSeconds: null, show: s_showA);
        await SeedAsync(rig, s_showA, tooLong, Older(rig.Episode(1, show: s_showA)));
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25, "too-long")));
        rig.Meter.Script(PartName(tooLong.EnclosureUrl), 421);

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_shortEnd));

        // Assert
        AssertPlays(result, s_showA, 1);
        EpisodeRecord kept = (await rig.StoredEpisodesAsync(s_showA.Id)).Single(e => e.EpisodeId == tooLong.EpisodeId);
        Assert.Equal(421, kept.Seconds);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", kept.Sha256 + ".mp3")));
        Assert.Equal(["/episodes/2.mp3", "/episodes/1.mp3"], EnclosurePaths(rig));
    }

    /// <summary>After a failed download the next episode of the same show is tried before the next show; here it is on another host.</summary>
    [Fact]
    public async Task HandleAsync_DownloadFails_TakesTheNextEpisodeOfTheShowAsync()
    {
        // Arrange
        FeedDefinition twoHosts = s_showA with { EnclosureHosts = ["media.show-a.example", "media2.show-a.example"] };
        using ProgrammeRig rig = await StartAsync(twoHosts, s_showB);
        EpisodeRecord older = Older(rig.Episode(1, show: twoHosts)) with { EnclosureUrl = "https://media2.show-a.example/episodes/1.mp3" };
        await SeedAsync(rig, twoHosts, rig.Episode(2, show: twoHosts), older);
        await SeedAsync(rig, s_showB, rig.Episode(3, show: s_showB));
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Status(404));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, twoHosts, 1);
        Assert.Equal(["/episodes/2.mp3", "/episodes/1.mp3"], EnclosurePaths(rig));
    }

    /// <summary>
    /// A failed download holds its host, so the other two episodes of the show on that host get no request and no request time and are no
    /// download, and the held host is asked for once only; the next show plays with the second download.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FailedDownloadHoldsTheHost_TakesTheNextShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(3, show: s_showA), Older(rig.Episode(2, show: s_showA)), Older(rig.Episode(1, show: s_showA), days: 2));
        await SeedAsync(rig, s_showB, rig.Episode(4, show: s_showB));
        rig.Enclosures.Script("/episodes/3.mp3", ClipAnswer.Status(404));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showB, 4);
        Assert.Equal(["/episodes/3.mp3", "/episodes/4.mp3"], EnclosurePaths(rig));
        Assert.Equal([s_requestedAt, null, null], (await rig.StoredEpisodesAsync(s_showA.Id)).Select(e => e.RequestedAt));
        Assert.Single(Lines(rig, "Enclosure host held until "));
    }

    /// <summary>
    /// A host that is held before the run refuses its show with no request; the shows after it still have two downloads: one that fails
    /// and one that plays.
    /// </summary>
    [Fact]
    public async Task HandleAsync_RefusedHost_IsNoDownloadAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        await WriteHostAsync(rig, HostState(s_showA) with { BackoffUntil = ProgrammeRig.Now.AddHours(1) });
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        await SeedAsync(rig, s_showC, rig.Episode(3, show: s_showC));
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Status(500));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showC, 3);
        Assert.Equal(["/episodes/2.mp3", "/episodes/3.mp3"], EnclosurePaths(rig));
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync(s_showA.Id)).RequestedAt);
    }

    /// <summary>
    /// After two failed downloads only stored episodes count: the newest episode of the third show, never requested, gets no request, and
    /// the older stored one plays.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TwoFailedDownloads_TakesAStoredEpisodeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        await SeedTwoFailingShowsAsync(rig);
        await SeedAsync(rig, s_showC, rig.Episode(3, show: s_showC), Older(rig.Episode(4, storedFrames: 25, show: s_showC)) with { RequestedAt = ProgrammeRig.Now.AddDays(-1) });

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showC, 4);
        Assert.Equal(["/episodes/1.mp3", "/episodes/2.mp3"], EnclosurePaths(rig));
    }

    /// <summary>
    /// Two downloads whose bodies hang each end at the time limit of one download, on the fake clock, and hold their hosts; then the
    /// stored episode of the third show plays, inside the podcast budget.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BothDownloadsHang_TakesAStoredEpisodeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        await SeedAsync(rig, s_showC, rig.Episode(3, storedFrames: 25, show: s_showC) with { RequestedAt = ProgrammeRig.Now.AddDays(-1) });
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ClipAnswer hangs = new(Body: GeneratedMp3.Build(25), HoldBody: never.Task);
        rig.Enclosures.Script("/episodes/1.mp3", hangs);
        rig.Enclosures.Script("/episodes/2.mp3", hangs);
        FetchStateStore hosts = rig.Services.GetRequiredService<FetchStateStore>();

        // Act
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);
        await rig.Enclosures.WaitForRequestsAsync(2);
        rig.Time.Advance(s_downloadLimit);
        await rig.Enclosures.WaitForRequestsAsync(4);
        rig.Time.Advance(s_downloadLimit);
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        AssertPlays(result, s_showC, 3);
        Assert.Equal(["/episodes/1.mp3", "/episodes/2.mp3"], EnclosurePaths(rig));
        FetchState? first = await hosts.ReadAsync(s_showA.EnclosureHosts[0], TestContext.Current.CancellationToken);
        FetchState? second = await hosts.ReadAsync(s_showB.EnclosureHosts[0], TestContext.Current.CancellationToken);
        Assert.True(first!.BackoffUntil > rig.Time.GetUtcNow());
        Assert.True(second!.BackoffUntil > rig.Time.GetUtcNow());
    }

    /// <summary>
    /// A second run of the same scheduled programme after two failed downloads sends no request, also not for a show that was not tried;
    /// a development run counts its own downloads and plays that show.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SecondRunAfterTwoFailedDownloads_SendsNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        await SeedTwoFailingShowsAsync(rig);
        await SeedAsync(rig, s_showC, rig.Episode(3, show: s_showC));
        SegmentResult first = await RunAsync(rig, s_newsOmitted);

        // Act
        SegmentResult second = await RunAsync(rig, s_newsOmitted);
        List<string> afterSecond = EnclosurePaths(rig);
        SegmentResult development = await rig.CandidateAsync(rig.ShowsWindow(programmeId: "2026-12-15.1"));

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.DownloadFailed, first.Reason);
        Assert.Equal((SegmentReason?)SegmentReason.NoEpisode, second.Reason);
        Assert.Equal(["/episodes/1.mp3", "/episodes/2.mp3"], afterSecond);
        AssertPlays(development, s_showC, 3);
    }

    /// <summary>
    /// The downloads of an earlier start of the preparation count from the choice file, whatever the records say: with none of them there
    /// this start makes two, with one it makes one, and with two it makes none.
    /// </summary>
    /// <param name="earlier">The downloads in the choice file.</param>
    /// <param name="requests">The expected enclosure requests of this run.</param>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task HandleAsync_DownloadsOfAnEarlierStart_CountFromTheChoiceFileAsync(int earlier, int requests)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA) with { RequestedAt = s_requestedAt }, rig.Episode(2, show: s_showA) with { RequestedAt = s_requestedAt });
        await SeedAsync(rig, s_showB, rig.Episode(3, show: s_showB), rig.Episode(4, show: s_showB), rig.Episode(5, show: s_showB));
        PrepareProgramme window = rig.ShowsWindow();
        await rig.Services.GetRequiredService<Reservations>().ChooseAsync(
            window.Block,
            (_, own) => Task.FromResult((own with { Downloads = earlier }, true)),
            TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await rig.CandidateAsync(window);

        // Assert
        Assert.Equal(requests == 0 ? SegmentReason.NoEpisode : null, result.Reason);
        Assert.Equal(requests, result.Entries.Count);
        Assert.Equal(requests, EnclosurePaths(rig).Count);
        Assert.Equal(2, (await ChoicesAsync(rig, window.ProgrammeId)).Downloads);
    }

    /// <summary>
    /// A second run of the same programme takes the episode that the first run stored, of the second show in turn, with no further
    /// request: the lost episode of the first show is not requested again.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SecondRunOfTheProgramme_TakesTheSameEpisodeWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        rig.Enclosures.Script("/episodes/1.mp3", ClipAnswer.Status(404));
        SegmentResult first = await RunAsync(rig, s_newsOmitted);
        int before = rig.Enclosures.Requests.Count;

        // Act
        SegmentResult second = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(first, s_showB, 2);
        AssertPlays(second, s_showB, 2);
        Assert.Equal(before, rig.Enclosures.Requests.Count);
    }

    /// <summary>
    /// The newest episode is too long on its measured seconds, so the first run downloads and plays the older one, which its running order
    /// then names. A second preparation of the programme keeps both files and plays the same one with no request.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SecondRunAfterATooLongDownload_PlaysTheSameFileWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        EpisodeRecord tooLong = rig.Episode(3, feedSeconds: null, show: s_showA);
        await SeedAsync(rig, s_showA, tooLong, Older(rig.Episode(2, show: s_showA)));
        rig.Enclosures.Script("/episodes/3.mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25, "too-long")));
        rig.Meter.Script(PartName(tooLong.EnclosureUrl), 421);
        SegmentResult first = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_shortEnd));
        int before = rig.Enclosures.Requests.Count;

        // Act
        SegmentResult second = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_shortEnd));

        // Assert
        AssertPlays(first, s_showA, 2);
        AssertPlays(second, s_showA, 2);
        Assert.Equal(first.Entries[0].AudioKey, second.Entries[0].AudioKey);
        Assert.Equal(before, rig.Enclosures.Requests.Count);
        Assert.All(await rig.StoredEpisodesAsync(s_showA.Id), e => Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", e.Sha256 + ".mp3"))));
    }

    /// <summary>A path that robots.txt disallows leaves out that episode only: the older one on the same host is requested and plays.</summary>
    [Fact]
    public async Task HandleAsync_RobotsDisallowsOnePath_TakesTheNextEpisodeOfTheHostAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        rig.Enclosures.Robots = "User-agent: *\nDisallow: /episodes/2.mp3\n";
        await SeedAsync(rig, s_showA, rig.Episode(2, show: s_showA), Older(rig.Episode(1, show: s_showA)));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showA, 1);
        Assert.Equal(["/episodes/1.mp3"], EnclosurePaths(rig));
    }

    /// <summary>A robots.txt that gives a server error allows no request to the host, so it is read once for the two episodes on it.</summary>
    [Fact]
    public async Task HandleAsync_RobotsNotReadable_AsksTheHostOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        ClipAnswer error = ClipAnswer.Status(503);
        rig.Enclosures.Script(FakeClipServer.RobotsPath, error, error);
        await SeedAsync(rig, s_showA, rig.Episode(2, show: s_showA), Older(rig.Episode(1, show: s_showA)));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.DownloadFailed, result.Reason);
        Assert.Equal([FakeClipServer.RobotsPath], rig.Enclosures.Requests.Select(r => r.Path));
    }

    /// <summary>A complete download that the meter cannot read is a lost episode: one line names it.</summary>
    [Fact]
    public async Task HandleAsync_MeterCannotReadDownload_LogsOneLossAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        EpisodeRecord episode = rig.Episode(1, show: s_showA);
        await SeedAsync(rig, s_showA, episode);
        rig.Meter.ScriptUnreadable(PartName(episode.EnclosureUrl));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.EpisodeUnreadable, result.Reason);
        Assert.Equal(["Episode lost: feed show-a, episode https://podcast.example/episodes/1, unreadable."], Lines(rig, LostPrefix));
    }

    /// <summary>
    /// A complete download whose measuring the podcast budget or a stop of the run ends is a lost episode: one line names it, and its part
    /// file is gone.
    /// </summary>
    /// <param name="stop">Whether the run is stopped; else the budget ends.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_MeasuringEnds_LogsOneLossAsync(bool stop)
    {
        // Arrange
        TaskCompletionSource measuring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
        {
            builder.Services.RemoveAll<IEpisodeMeter>();
            builder.Services.AddSingleton<IEpisodeMeter>(new HeldMeter(measuring, release.Task));
        });
        await rig.SeedEpisodesAsync(rig.Episode(1));
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<SegmentResult> run = Create(rig).HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask();
        await measuring.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        if (stop)
        {
            await runToken.CancelAsync();
        }
        else
        {
            rig.Time.Advance(TimeSpan.FromMinutes(1));
        }

        release.SetCanceled(TestContext.Current.CancellationToken);
        Exception? thrown = await Record.ExceptionAsync(() => run);

        // Assert
        Assert.Equal(stop, thrown is OperationCanceledException);
        Assert.Equal(["Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1, interrupted."], Lines(rig, LostPrefix));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes")));
    }

    /// <summary>
    /// With no episode left the reason is that of the last episode that was tried: a failed download after one that was too long, one that
    /// was too long after a failed download, or a stopped host although it got no request. An episode of a third show that is too long by
    /// its feed was not tried.
    /// </summary>
    /// <param name="last">What happens to the episode of the second show.</param>
    /// <param name="reason">The expected reason.</param>
    [Theory]
    [InlineData("failed", SegmentReason.DownloadFailed)]
    [InlineData(TooLongText, SegmentReason.EpisodeTooLong)]
    [InlineData("stopped", SegmentReason.SourceStopped)]
    public async Task HandleAsync_NoEpisodeLeft_GivesTheReasonOfTheLastTriedAsync(string last, SegmentReason reason)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        EpisodeRecord first = rig.Episode(1, feedSeconds: null, show: s_showA);
        EpisodeRecord second = rig.Episode(2, feedSeconds: null, show: s_showB);
        await SeedAsync(rig, s_showA, first);
        await SeedAsync(rig, s_showB, second);
        await SeedAsync(rig, s_showC, rig.Episode(3, feedSeconds: 421, show: s_showC));
        rig.Meter.Script(PartName(first.EnclosureUrl), 421);
        rig.Meter.Script(PartName(second.EnclosureUrl), 421);
        rig.Enclosures.Script(last == TooLongText ? "/episodes/1.mp3" : "/episodes/2.mp3", ClipAnswer.Status(404));
        if (last == "stopped")
        {
            await WriteHostAsync(rig, HostState(s_showB) with { StopReason = StopReasons.Http403 });
        }

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_shortEnd));

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)reason), (result.Status, result.Reason));
    }

    /// <summary>With no meter an episode that was never requested gets no request, and the stored episode of the next show plays.</summary>
    [Fact]
    public async Task HandleAsync_MeterUnavailable_TakesAStoredEpisodeOfTheNextShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(new FakeEpisodeMeter(isAvailable: false), s_showA, s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 25, show: s_showB));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showB, 2);
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A feed read that gives the episode a new URL while its download waits for the crawl delay of the host: the new URL is requested,
    /// once, and the old one is not.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UrlChangesBeforeTheRequest_RequestsTheNewUrlAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        rig.Enclosures.Robots = FakeClipServer.DefaultRobots;
        EpisodeRecord old = rig.Episode(1, show: s_showA);
        await SeedAsync(rig, s_showA, old);
        EpisodeRecord moved = old with { EnclosureUrl = "https://media.show-a.example/episodes/moved.mp3" };

        // Act
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
        await MergeAsync(rig, s_showA, moved);
        rig.Time.Advance(TimeSpan.FromSeconds(8));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        AssertPlays(result, s_showA, 1);
        Assert.Equal(["/episodes/moved.mp3"], EnclosurePaths(rig));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync(s_showA.Id));
        Assert.Equal((moved.EnclosureUrl, true), (stored.EnclosureUrl, stored.RequestedAt is not null));
    }

    /// <summary>
    /// A feed read that drops the episode from the store while its download waits for the crawl delay of the host: the episode gets no
    /// request and is no download, so the shows after it still have two, one that fails and one that plays. The episode that the read
    /// brings is too long.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EpisodeDroppedBeforeTheRequest_IsNoDownloadAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[PodcastSettings.MaxEpisodesPerShowKey] = "1", s_showA, s_showB, s_showC);
        rig.Enclosures.Script(s_showA.EnclosureHosts[0] + FakeClipServer.RobotsPath, ClipAnswer.Text(FakeClipServer.DefaultRobots));
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        await SeedAsync(rig, s_showC, rig.Episode(3, show: s_showC));
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Status(404));

        // Act
        Task<SegmentResult> run = RunAsync(rig, s_newsOmitted);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
        await MergeAsync(rig, s_showA, rig.Episode(4, feedSeconds: 60 * 60 * 24, show: s_showA) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-1) });
        rig.Time.Advance(TimeSpan.FromSeconds(8));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        AssertPlays(result, s_showC, 3);
        Assert.Equal(["/episodes/2.mp3", "/episodes/3.mp3"], EnclosurePaths(rig));
        Assert.Equal([EpisodeIdPrefix + "4"], (await rig.StoredEpisodesAsync(s_showA.Id)).Select(e => e.EpisodeId));
    }

    /// <summary>The text of the entry has the show title of the feed list, not an older one that the episode record holds.</summary>
    [Fact]
    public async Task HandleAsync_RecordWithAnOldShowTitle_TakesTheConfiguredTitleAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        EpisodeRecord episode = rig.Episode(1, storedFrames: 25, show: s_showA) with { Show = "Old title", Title = "Placeholder episode" };
        await SeedAsync(rig, s_showA, episode);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal("Title of show-a: Placeholder episode", Assert.Single(result.Entries).DisplayText);
    }

    /// <summary>
    /// The log names each show passed over with its reason, one whose download failed included, and the episode that plays with its feed
    /// id, its id, its kind and whether it was stored; no line holds a title.
    /// </summary>
    /// <param name="stored">Whether the episode that plays is stored.</param>
    /// <param name="text">The expected end of the line.</param>
    [Theory]
    [InlineData(true, "new, stored.")]
    [InlineData(false, "new, not stored.")]
    public async Task HandleAsync_EpisodeChosen_LogsTheChoiceAndEachShowPassedOverAsync(bool stored, string text)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB, s_showC);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, feedSeconds: 60 * 60 * 24, show: s_showB));
        await SeedAsync(rig, s_showC, rig.Episode(3, storedFrames: stored ? 25 : null, show: s_showC));
        rig.Enclosures.Script("/episodes/1.mp3", ClipAnswer.Status(404));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window(shows: [s_showA.Id, s_showB.Id, s_showC.Id, DatedFeedId]));

        // Assert
        AssertPlays(result, s_showC, 3);
        Assert.Equal(
            ["Show passed over: feed show-b, too_long.", "Show passed over: feed radio-podcast-en, no_episode.", "Show passed over: feed show-a, no_episode."],
            Lines(rig, PassedOverPrefix));
        Assert.Equal(["Episode to air: feed show-c, episode https://podcast.example/episodes/3, " + text], Lines(rig, ToAirPrefix));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("Placeholder episode", StringComparison.Ordinal));
    }

    /// <summary>
    /// With no new episode the stored one that aired longest ago, of all lasting shows, plays first and the other one after it, with no
    /// request; their entries say that they are replays, and so does the log.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NoNewEpisode_ReplaysTheOneThatAiredLongestAgoAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, rig.Episode(1, storedFrames: 25, tag: "one", show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 25, tag: "two", show: s_showB));
        await AiredAsync(rig, s_showA, 1, daysAgo: 1);
        await AiredAsync(rig, s_showB, 2, daysAgo: 2);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal(["show-b/2", "show-a/1"], Names(result));
        Assert.All(result.Entries, e => Assert.True(e.Replay));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(
            [
                "Episode to air: feed show-b, episode https://podcast.example/episodes/2, replay, stored.",
                "Episode to air: feed show-a, episode https://podcast.example/episodes/1, replay, stored.",
            ],
            Lines(rig, ToAirPrefix));
    }

    /// <summary>
    /// After two failed downloads a replay plays. The log names the show whose episode did not play, and not the show of the replay, whose
    /// newer episode was one of the two. The dated show has a new episode, but it is no show of the block and there is news, so nobody asks for it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TwoFailedDownloads_ReplaysAndLeavesOutTheDatedShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedTwoFailingShowsAsync(rig);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), Older(rig.Episode(3, storedFrames: 25, show: s_showA)) with { RequestedAt = ProgrammeRig.Now.AddDays(-2) });
        await rig.SeedEpisodesAsync(rig.Episode(4));
        await AiredAsync(rig, s_showA, 3, daysAgo: 1);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsReady);

        // Assert
        AssertPlays(result, s_showA, 3);
        Assert.True(result.Entries[0].Replay);
        Assert.Equal(["/episodes/2.mp3", "/episodes/1.mp3"], EnclosurePaths(rig));
        Assert.Equal(["Show passed over: feed show-b, no_episode."], Lines(rig, PassedOverPrefix));
    }

    /// <summary>A lasting show that no run has played is passed over, and the log says so, although another show plays.</summary>
    [Fact]
    public async Task HandleAsync_ShowThatNoRunHasPlayed_IsLoggedAsPassedOverAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        string log = new StateRootPaths(rig.Host.StateRoot).AsRun;
        string[] lines = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);
        await File.WriteAllLinesAsync(log, lines.Where(l => !l.Contains("\"show-a\"", StringComparison.Ordinal)), TestContext.Current.CancellationToken);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 25, show: s_showB));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showB, 2);
        Assert.Contains("Show passed over: feed show-a, not_played.", Lines(rig, PassedOverPrefix));
    }

    /// <summary>
    /// A block takes episodes one after another until none fits, the shows in turn. Of the 1620 s of a block of 30 min two episodes of
    /// 600 s take 1202 s with a gap of 0.5 s before and after each, and 4 s more when the link of the first show has a recording: a third
    /// one that needs all of the rest is taken, and a longer one is not.
    /// </summary>
    /// <param name="hasLink">Whether the link of the first show has a recording.</param>
    /// <param name="lastSeconds">The length of the third episode.</param>
    /// <param name="isTaken">Whether the block takes it.</param>
    [Theory]
    [InlineData(false, 418, true)]
    [InlineData(false, 418.5, false)]
    [InlineData(true, 414, true)]
    [InlineData(true, 414.5, false)]
    public async Task HandleAsync_BlockWithTimeForSeveral_TakesEpisodesUntilNoneFitsAsync(bool hasLink, double lastSeconds, bool isTaken)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600), Older(Stored(rig, 3, s_showA, lastSeconds)));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        if (hasLink)
        {
            await RunningOrderExecutorTests.SeedPhraseAsync(rig, "And now, Title of show-a, from Publisher of show-a.", new string('a', 64), 4);
        }

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_halfHourEnd));

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal(isTaken ? ["show-a/1", "show-b/2", "show-a/3"] : ["show-a/1", "show-b/2"], Names(result));
        Assert.Equal(result.Entries.Select(e => "Title of " + e.FeedId + ": Placeholder episode " + e.RefIds[0][EpisodeIdPrefix.Length..]), result.Entries.Select(e => e.DisplayText));
        Assert.Equal(result.Entries.Select(e => "Credit line of " + e.FeedId), result.Entries.Select(e => e.Credit));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>The logged fit of an episode counts the time of the episodes before it into the allowance.</summary>
    [Fact]
    public async Task HandleAsync_SecondEpisodeOfABlock_LogsTheFitAfterTheFirstAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 700));

        // Act
        await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_halfHourEnd));

        // Assert
        Assert.Equal(
            [
                "Podcast fit: start 2026-12-15T07:00:00.0000000+00:00 + allowance 00:03:00 + 600 s (measured) against hard out 2026-12-15T07:30:00.0000000+00:00: fits.",
                "Podcast fit: start 2026-12-15T07:00:00.0000000+00:00 + allowance 00:13:01 + 700 s (measured) against hard out 2026-12-15T07:30:00.0000000+00:00: fits.",
            ],
            Lines(rig, "Podcast fit: "));
    }

    /// <summary>
    /// An episode that is too long is passed over with no request: the newest one is one second longer than the time of the whole block,
    /// and the oldest one is one second longer than what the stored one leaves.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EpisodeIsTooLongForWhatIsLeft_IsPassedOverWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedAsync(
            rig,
            s_showA,
            rig.Episode(3, feedSeconds: 1621, show: s_showA),
            Older(Stored(rig, 2, s_showA, 600)),
            Older(rig.Episode(1, feedSeconds: 1020, show: s_showA), days: 2));

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_halfHourEnd));

        // Assert
        AssertPlays(result, s_showA, 2);
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>A block has time for four episodes that are not stored: it downloads two of them, the newest ones, and the step ends.</summary>
    [Fact]
    public async Task HandleAsync_NoEpisodeIsStored_DownloadsTwoAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedFourAsync(rig);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(["show-a/4", "show-a/3"], Names(result));
        Assert.Equal(2, result.Entries.Select(e => e.AudioKey).Distinct().Count());
        Assert.Equal(["/episodes/4.mp3", "/episodes/3.mp3"], EnclosurePaths(rig));
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, "2026-12-15");
        Assert.Equal(["show-a/4", "show-a/3"], episodes);
        Assert.Equal(2, downloads);
    }

    /// <summary>
    /// The choice file names an episode and counts its download when the request arrives, so a restart in the middle of the first download
    /// makes one more, and one in the middle of the second makes none. A cancelled run keeps what it chose.
    /// </summary>
    /// <param name="killedIn">The download that the restart cuts, from 1.</param>
    /// <param name="chosen">The episodes in the choice file at that moment.</param>
    /// <param name="afterRestart">The episodes that the block has after the restart.</param>
    [Theory]
    [InlineData(1, new[] { "show-a/4" }, new[] { "show-a/3" })]
    [InlineData(2, new[] { "show-a/4", "show-a/3" }, new[] { "show-a/4" })]
    public async Task HandleAsync_RestartInADownload_MakesTwoDownloadsInAllAsync(int killedIn, string[] chosen, string[] afterRestart)
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(new DateTimeOffset(2026, 12, 15, 5, 45, 0, TimeSpan.Zero));
        await SeedFourAsync(rig);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string cutPath = killedIn == 1 ? "/episodes/4.mp3" : "/episodes/3.mp3";

        // The answer of the host comes before the one of the path that the rig already has.
        rig.Enclosures.Script("media.show-a.example" + cutPath, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: never.Task));
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<SegmentResult> killed = Create(rig).HandleAsync(s_newsOmitted, new FakeWorkflowContext(BlockWindow(rig, FirstId)), stop.Token).AsTask();
        await Eventually.HoldsAsync(() => rig.Enclosures.RequestsTo(cutPath).Count == 1);
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, FirstId);

        // Act
        using ProgrammeRig restarted = await rig.RestartOnCopyAsync();
        SegmentResult result = await restarted.CandidateAsync(BlockWindow(restarted, FirstId));

        // Assert
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => killed);
        Assert.Equal(chosen, episodes);
        Assert.Equal(killedIn, downloads);
        Assert.Equal(afterRestart, Names(result));
        Assert.Equal(["/episodes/4.mp3", "/episodes/3.mp3"], EnclosurePaths(rig));
        Assert.Equal(chosen, (await ChoicesAsync(rig, FirstId)).Episodes);
    }

    /// <summary>
    /// What an earlier start of the same preparation chose is free for the block itself, also in a block that has a repeat: a restart after
    /// the choice takes the same episodes.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EarlierStartHasChosen_TakesTheSameEpisodesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(new DateTimeOffset(2026, 12, 15, 5, 45, 0, TimeSpan.Zero));
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        PrepareProgramme window = BlockWindow(rig, FirstId);
        SegmentResult first = await rig.CandidateAsync(window);

        // Act
        SegmentResult second = await rig.CandidateAsync(window);

        // Assert
        Assert.Equal(["show-a/1", "show-b/2"], Names(first));
        Assert.Equal(["show-a/1", "show-b/2"], Names(second));
    }

    /// <summary>
    /// An episode that the block cannot get is free again and, without a request, no download: robots.txt disallows the one of the first
    /// show, so the choice file names that of the second one alone and counts nothing.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EpisodeGetsNoRequest_IsFreeAndNoDownloadAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        rig.Enclosures.Robots = "User-agent: *\nDisallow: /episodes/1.mp3\n";
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showB, 2);
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, "2026-12-15");
        Assert.Equal(["show-b/2"], episodes);
        Assert.Equal(0, downloads);
    }

    /// <summary>
    /// What cuts the step after its first episode leaves that one ready: it airs, and the second one, which the block had chosen and did
    /// not get, is free for the next block.
    /// </summary>
    /// <param name="isTimeLimit">Whether the time limit of the step ends; else there is an exception.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_CutAfterTheFirstEpisode_AirsItAndFreesTheSecondAsync(bool isTimeLimit)
    {
        // Arrange
        ProgrammeRig? started = null;
        bool isCut = false;
        using ProgrammeRig rig = await StartDayAsync(
            new DateTimeOffset(2026, 12, 15, 5, 45, 0, TimeSpan.Zero),
            builder => builder.Services.AddSingleton<ILogger<PodcastCandidateExecutor>>(new LineLogger<PodcastCandidateExecutor>("Podcast episode tried: " + EpisodeIdPrefix + "2.", Cut)));
        started = rig;
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));

        // Act
        SegmentResult cut = await rig.CandidateAsync(BlockWindow(rig, FirstId));
        SegmentResult next = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (cut.Status, cut.Reason));
        Assert.Equal(["show-a/1"], Names(cut));
        Assert.Equal(["show-a/1"], (await ChoicesAsync(rig, FirstId)).Episodes);
        Assert.Equal(["show-b/2"], Names(next));

        void Cut()
        {
            if (isCut)
            {
                return;
            }

            isCut = true;
            if (!isTimeLimit)
            {
                throw new InvalidOperationException("after the first episode");
            }

            started!.Time.Advance(TimeSpan.FromMinutes(1));
        }
    }

    /// <summary>A show whose only episode has a damaged file gave the block nothing, so the log names it; the show that plays is not named.</summary>
    [Fact]
    public async Task HandleAsync_OnlyEpisodeOfAShowIsDamaged_LogsTheShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        EpisodeRecord damaged = Stored(rig, 1, s_showA, 600);
        await SeedAsync(rig, s_showA, damaged);
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        await File.WriteAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeFile(damaged.Sha256!), [1], TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsReady);

        // Assert
        AssertPlays(result, s_showB, 2);
        Assert.Equal(["Show passed over: feed show-a, no_episode."], Lines(rig, PassedOverPrefix));
    }

    /// <summary>An exception at a stored episode, the first one: the block has none, holds none and has counted no download.</summary>
    [Fact]
    public async Task HandleAsync_CutAtAStoredEpisode_HoldsNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(configure: builder => builder.Services.AddSingleton<ILogger<PodcastCandidateExecutor>>(
            new LineLogger<PodcastCandidateExecutor>("Podcast episode tried: ", () => throw new InvalidOperationException("at the first episode"))));
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.ExecutorFailed), (result.Status, result.Reason));
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, SecondId);
        Assert.Empty(episodes);
        Assert.Equal(0, downloads);
    }

    /// <summary>When the cut step cannot write its choice file either, what is ready airs all the same, and the log says so.</summary>
    [Fact]
    public async Task HandleAsync_CutStepCannotWriteItsChoices_AirsWhatIsReadyAsync()
    {
        // Arrange
        ProgrammeRig? started = null;
        using ProgrammeRig rig = await StartDayAsync(
            new DateTimeOffset(2026, 12, 15, 5, 45, 0, TimeSpan.Zero),
            builder => builder.Services.AddSingleton<ILogger<EnclosureDownload>>(new LineLogger<EnclosureDownload>("Episode downloaded from ", Cut)));
        started = rig;
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, FirstId));

        // Assert
        AssertPlays(result, s_showA, 1);
        Assert.Single(Lines(rig, "Episodes of " + FirstId + " that are not ready stay chosen ("));

        // A folder in the place of the file, so that no write can replace it.
        void Cut()
        {
            string file = new StateRootPaths(started!.Host.StateRoot).Choices(FirstId);
            File.Delete(file);
            Directory.CreateDirectory(file);
            throw new InvalidOperationException("after the download");
        }
    }

    /// <summary>
    /// While a block is on air, the next one does not take its episode, and that episode counts as an airing now: the other show has the
    /// turn.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BlockOnAirHoldsAnEpisode_TheOtherShowHasTheTurnAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(new DateTimeOffset(2026, 12, 15, 9, 45, 0, TimeSpan.Zero));
        EpisodeRecord onAir = Stored(rig, 1, s_showA, 600);
        await SeedAsync(rig, s_showA, onAir, Older(Stored(rig, 3, s_showA, 600)));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        await WriteFirstBlockAsync(rig, (s_showA, onAir, "on air"));
        await rig.Services.GetRequiredService<Reservations>().OrderWrittenAsync((await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(FirstId, TestContext.Current.CancellationToken))!);

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal(["show-b/2", "show-a/3"], Names(result));
    }

    /// <summary>
    /// The archive has room for a download only without the aired episode that playout has taken as fill for the block on air. While that
    /// episode plays its file stays and the next preparation takes what is stored; once it has ended, long before the end of its block, its
    /// file makes room and the new episode is downloaded. The episode that the running order on air names stays in both cases.
    /// </summary>
    /// <param name="hasEnded">Whether the fill has ended; else it is on air.</param>
    /// <param name="expected">The episodes of the next block.</param>
    /// <param name="files">The numbers of the episodes whose files are left, besides the downloaded one.</param>
    [Theory]
    [InlineData(false, new[] { "show-b/4" }, new[] { 1, 3, 4 })]
    [InlineData(true, new[] { "show-b/2", "show-b/4" }, new[] { 1, 4 })]
    public async Task HandleAsync_FillOfTheBlockOnAirFillsTheArchive_DownloadsOnceItHasEndedAsync(bool hasEnded, string[] expected, int[] files)
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock);
        EpisodeRecord planned = rig.Episode(1, storedFrames: 3000, tag: "episode 1", show: s_showA);
        EpisodeRecord fill = rig.Episode(3, storedFrames: 3000, tag: "episode 3", show: s_showC);
        EpisodeRecord stored = Older(Stored(rig, 4, s_showB, 600));
        await SeedAsync(rig, s_showA, planned);
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB), stored);
        await SeedAsync(rig, s_showC, fill);
        await AiredAsync(rig, s_showC, 3, daysAgo: 3);
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        await WriteFirstBlockAsync(rig, (s_showA, planned, "played"));
        await AirFillAsync(rig, s_showC, fill, hasEnded);

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal(expected, Names(result));
        Assert.Equal(hasEnded ? ["/episodes/2.mp3"] : [], EnclosurePaths(rig));
        StateRootPaths paths = new(rig.Host.StateRoot);
        Assert.Equal(files, new[] { (1, planned), (3, fill), (4, stored) }.Where(e => File.Exists(paths.EpisodeFile(e.Item2.Sha256!))).Select(e => e.Item1));
    }

    /// <summary>
    /// A second preparation chooses while the first one downloads or measures an episode: it does not wait, and the two share nothing.
    /// </summary>
    /// <param name="isMeasured">Whether the first one measures the downloaded file; else its download goes on.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_AnotherPreparationDownloads_ChoosesMeanwhileAsync(bool isMeasured)
    {
        // Arrange
        TaskCompletionSource measuring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock, HoldFirstMeasuring(measuring, isMeasured ? release.Task : Task.CompletedTask));
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), Older(Stored(rig, 3, s_showA, 600)));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        rig.Enclosures.Script(EnclosurePath, new ClipAnswer(Body: GeneratedMp3.Build(30), HoldBody: isMeasured ? Task.CompletedTask : release.Task));
        Task<SegmentResult> first = rig.CandidateAsync(BlockWindow(rig, FirstId));
        await (isMeasured ? measuring.Task.WaitAsync(TestContext.Current.CancellationToken) : rig.Enclosures.WaitForRequestsAsync(2)).ConfigureAwait(true);

        // Act
        SegmentResult second = await rig.CandidateAsync(BlockWindow(rig, SecondId));
        bool isFirstDone = first.IsCompleted;
        release.SetResult();

        // Assert
        Assert.False(isFirstDone);
        Assert.Equal(["show-b/2", "show-a/3"], Names(second));
        Assert.Equal(["show-a/1"], Names(await first.ConfigureAwait(true)));
    }

    /// <summary>
    /// Two preparations download one after the other: the second one makes room and sends its request after the first one has stored its
    /// file. The limit has room for two files, so the older aired file goes, and all files together stay within it.
    /// </summary>
    /// <param name="isMeasured">Whether the first one measures the downloaded file; else its download goes on.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_AnotherPreparationDownloads_SendsItsRequestAfterwardsAsync(bool isMeasured)
    {
        // Arrange
        TaskCompletionSource measuring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock, HoldFirstMeasuring(measuring, isMeasured ? release.Task : Task.CompletedTask));
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        await SeedAsync(rig, s_showC, rig.Episode(3, storedFrames: 1300, show: s_showC));
        await AiredAsync(rig, s_showC, 3, daysAgo: 3);
        rig.Enclosures.Script("/episodes/1.mp3", new ClipAnswer(Body: GeneratedMp3.RandomBytes(MaxEpisodeBytes), HoldBody: isMeasured ? Task.CompletedTask : release.Task));
        byte[] otherBody = GeneratedMp3.RandomBytes(MaxEpisodeBytes);
        otherBody[^1] ^= 1;
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Bytes(otherBody));
        SemaphoreSlim turn = rig.Services.GetRequiredService<CallLocks>().Enclosures;
        Task<SegmentResult> first = rig.CandidateAsync(BlockWindow(rig, FirstId));
        await (isMeasured ? measuring.Task.WaitAsync(TestContext.Current.CancellationToken) : rig.Enclosures.WaitForRequestsAsync(2)).ConfigureAwait(true);
        while (rig.Time.HasTimer(s_downloadLimit))
        {
            await rig.Time.WaitForTimerAsync(s_downloadLimit, TestContext.Current.CancellationToken);
        }

        // Act
        int freeTurns = turn.CurrentCount;
        Task<SegmentResult> second = rig.CandidateAsync(BlockWindow(rig, SecondId));
        await rig.Time.WaitForTimerAsync(s_downloadLimit, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        DateTimeOffset released = rig.Time.GetUtcNow();
        release.SetResult();
        SegmentResult[] results = await Task.WhenAll(first, second).ConfigureAwait(true);

        // Assert
        Assert.Equal((0, 1), (freeTurns, turn.CurrentCount));
        Assert.Equal(["show-a/1"], Names(results[0]));
        Assert.Equal(["show-b/2"], Names(results[1]));
        Assert.Equal(["/episodes/1.mp3", "/episodes/2.mp3"], EnclosurePaths(rig));
        Assert.Equal(released, Assert.Single(rig.Enclosures.RequestsTo("/episodes/2.mp3")).Start);
        Assert.Equal(1, rig.Enclosures.MaxInFlight);
        Assert.Equal(2 * MaxEpisodeBytes, Directory.EnumerateFiles(new StateRootPaths(rig.Host.StateRoot).Episodes).Sum(f => new FileInfo(f).Length));
    }

    /// <summary>
    /// A preparation that waits for the download of another one as long as a download may take sends no request any more and takes what is
    /// stored, inside its own budget. The wait counts as no download, and the episode that it gave up is free for the other preparation.
    /// </summary>
    [Fact]
    public async Task HandleAsync_AnotherPreparationDownloadsTooLong_TakesAStoredEpisodeAsync()
    {
        // Arrange
        TaskCompletionSource measuring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock, HoldFirstMeasuring(measuring, release.Task));
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB), Older(rig.Episode(3, show: s_showB)), Older(Stored(rig, 4, s_showB, 600)));
        Task<SegmentResult> first = rig.CandidateAsync(BlockWindow(rig, FirstId));
        await measuring.Task.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        while (rig.Time.HasTimer(s_downloadLimit))
        {
            await rig.Time.WaitForTimerAsync(s_downloadLimit, TestContext.Current.CancellationToken);
        }

        // Act
        Task<SegmentResult> second = rig.CandidateAsync(BlockWindow(rig, SecondId));
        await rig.Time.WaitForTimerAsync(s_downloadLimit, TestContext.Current.CancellationToken);
        rig.Time.Advance(s_downloadLimit);
        SegmentResult waited = await second.ConfigureAwait(true);
        (List<string> chosen, int downloads) = await ChoicesAsync(rig, SecondId);
        List<string> requests = EnclosurePaths(rig);
        release.SetResult();

        // Assert
        Assert.Equal(["show-b/4"], Names(waited));
        Assert.Equal(["show-b/4"], chosen);
        Assert.Equal(0, downloads);
        Assert.Equal(["/episodes/1.mp3"], requests);
        Assert.Equal(["show-a/1", "show-b/2"], Names(await first.ConfigureAwait(true)));
    }

    /// <summary>
    /// A repeat takes the episodes that the running order of the earlier block names, in that order and with no request, although the turn of
    /// the shows gives another order and the shows have newer episodes. The fill of that block and an episode of a dated show stay out.
    /// </summary>
    [Fact]
    public async Task HandleAsync_Repeat_TakesTheEpisodesOfTheEarlierBlockInItsOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        EpisodeRecord[] a = [Stored(rig, 1, s_showA, 600), Older(Stored(rig, 3, s_showA, 700)), rig.Episode(9, show: s_showA)];
        EpisodeRecord[] b = [Stored(rig, 2, s_showB, 800), Older(Stored(rig, 8, s_showB, 600)), Older(Stored(rig, 7, s_showB, 600), days: 2)];
        EpisodeRecord dated = rig.Episode(5, storedFrames: 25, tag: "dated");
        await SeedAsync(rig, s_showA, a);
        await SeedAsync(rig, s_showB, b);
        await rig.SeedEpisodesAsync(dated);
        await WriteFirstBlockAsync(rig, (DirectorTestHost.PodcastShow, dated, "played"), (s_showB, b[0], "played"), (s_showA, a[1], "played"), (s_showB, b[2], "fill"), (s_showA, a[0], "played"));

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, RepeatId));

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal(["show-b/2", "show-a/3", "show-a/1"], Names(result));
        Assert.Equal([b[0].Sha256!, a[1].Sha256!, a[0].Sha256!], result.Entries.Select(e => e.AudioKey));
        Assert.Equal([800, 700, 600], result.Entries.Select(e => e.Seconds));
        Assert.All(result.Entries, e => Assert.True(e.Replay));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A repeat has also an episode that was cut in the earlier block, by a crash or by a stop of the host, and one that was left out there
    /// because of the end of the block. Such an episode is no replay, because it has not aired whole.
    /// </summary>
    /// <param name="end">What ended the episode.</param>
    [Theory]
    [InlineData("crash")]
    [InlineData("stop")]
    [InlineData("left out")]
    public async Task HandleAsync_RepeatOfAnEpisodeThatWasCutOrLeftOut_HasItAsync(string end)
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        EpisodeRecord cut = Stored(rig, 1, s_showA, 600);
        EpisodeRecord played = Stored(rig, 2, s_showB, 600);
        await SeedAsync(rig, s_showA, cut);
        await SeedAsync(rig, s_showB, played);
        await WriteFirstBlockAsync(rig, (s_showA, cut, end), (s_showB, played, "played"));

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, RepeatId));

        // Assert
        Assert.Equal(["show-a/1", "show-b/2"], Names(result));
        Assert.Equal([false, true], result.Entries.Select(e => e.Replay));
    }

    /// <summary>A repeat leaves out an episode that failed to play in the earlier block, and takes no other one in its place.</summary>
    [Fact]
    public async Task HandleAsync_RepeatOfAnEpisodeThatFailedToPlay_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        EpisodeRecord failed = Stored(rig, 1, s_showA, 600);
        EpisodeRecord played = Stored(rig, 2, s_showB, 600);
        await SeedAsync(rig, s_showA, failed, Older(Stored(rig, 3, s_showA, 600)));
        await SeedAsync(rig, s_showB, played);
        await WriteFirstBlockAsync(rig, (s_showA, failed, "failed"), (s_showB, played, "played"));

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, RepeatId));

        // Assert
        AssertPlays(result, s_showB, 2);
    }

    /// <summary>
    /// The repeat of a block without a running order, and one of a block of which no episode can play, chooses from the shows of that block,
    /// with a download, and from no other show. An episode that failed to play in that block does not come back this way.
    /// </summary>
    /// <param name="earlier">What is wrong with the earlier block or with its one episode.</param>
    /// <param name="expected">The episodes of the repeat.</param>
    [Theory]
    [InlineData("no running order", new[] { "show-a/1", "show-b/2" })]
    [InlineData("failed", new[] { "show-b/2" })]
    [InlineData("file gone", new[] { "show-b/2" })]
    [InlineData("file damaged", new[] { "show-b/2" })]
    public async Task HandleAsync_RepeatWithNothingToRepeat_ChoosesFromTheShowsOfTheBlockAsync(string earlier, string[] expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        EpisodeRecord named = Stored(rig, 1, s_showA, 600);
        await SeedAsync(rig, s_showA, named);
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        await SeedAsync(rig, s_showC, Stored(rig, 3, s_showC, 600));
        string file = new StateRootPaths(rig.Host.StateRoot).EpisodeFile(named.Sha256!);
        switch (earlier)
        {
            case "no running order":
                await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(FirstId, s_requestedAt, AsRunReason.PreparationFailed, TestContext.Current.CancellationToken);
                break;
            case "failed":
                await WriteFirstBlockAsync(rig, (s_showA, named, "failed"));
                break;
            case "file gone":
                await WriteFirstBlockAsync(rig, (s_showA, named, "played"));
                File.Delete(file);
                break;
            default:
                await WriteFirstBlockAsync(rig, (s_showA, named, "played"));
                await File.WriteAllBytesAsync(file, [1], TestContext.Current.CancellationToken);
                break;
        }

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, RepeatId));

        // Assert
        Assert.Equal(expected, Names(result));
        Assert.Equal(["/episodes/2.mp3"], EnclosurePaths(rig));
    }

    /// <summary>
    /// On a day on which the earlier block has no time, because the clocks change, its shows are not known: the repeat has no episode, and
    /// nothing fails.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EarlierBlockIsNotInTheDay_HasNoEpisodeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        await SeedAsync(rig, s_showA, Stored(rig, 1, s_showA, 600));
        PrepareProgramme window = BlockWindow(rig, RepeatId);

        // Act
        SegmentResult result = await rig.CandidateAsync(window with { Block = window.Block with { Repeats = "2026-12-15T0230" } });

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(["Podcast segment Omitted (NoEpisode)."], ResultLines(rig));
    }

    /// <summary>
    /// With no news the newest bulletin of the dated show comes first, although a show of the block is waiting for its turn; the block takes
    /// no second bulletin. A second run of the step takes the same ones, because what the block holds itself does not keep them from it.
    /// </summary>
    [Fact]
    [Skill("choose_episode", typeof(EpisodeChoice))]
    public async Task HandleAsync_NoNews_TakesTheNewestBulletinFirstAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, Bulletin(rig, 1, hoursOld: 2), Bulletin(rig, 2, hoursOld: 1));
        await SeedAsync(rig, s_showA, Stored(rig, 3, s_showA, 600));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal(["radio-podcast-en/2", "show-a/3"], Names(result));
        Assert.Equal(("Example Show: Placeholder episode 2", 300, false), (result.Entries[0].DisplayText, result.Entries[0].Seconds, result.Entries[0].Replay));
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, "2026-12-15");
        Assert.Equal(["radio-podcast-en/2", "show-a/3"], episodes);
        Assert.Equal(0, downloads);
    }

    /// <summary>
    /// A block takes no bulletin beside news that has stories, of the present day or of the last good bulletin, and none when it has no news
    /// at all: its shows alone give the episodes, and no request goes out.
    /// </summary>
    /// <param name="hasNews">Whether the block has news.</param>
    /// <param name="status">The status of the news result.</param>
    /// <param name="reason">Its reason.</param>
    [Theory]
    [InlineData(true, SegmentStatus.Ready, null)]
    [InlineData(true, SegmentStatus.Fallback, SegmentReason.NoItems)]
    [InlineData(false, SegmentStatus.Omitted, SegmentReason.NotPlanned)]
    public async Task HandleAsync_NewsHasStoriesOrIsNotPlanned_TakesNoBulletinAsync(bool hasNews, SegmentStatus status, SegmentReason? reason)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await rig.SeedEpisodesAsync(rig.Episode(1));
        await SeedAsync(rig, s_showA, Stored(rig, 2, s_showA, 600));
        PrepareProgramme window = rig.ShowsWindow();
        window = window with { Block = window.Block with { News = hasNews } };

        // Act
        SegmentResult result = await Create(rig).HandleAsync(new SegmentResult(SegmentKind.News, status, reason, []), new FakeWorkflowContext(window), TestContext.Current.CancellationToken);

        // Assert
        AssertPlays(result, s_showA, 2);
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Empty(Lines(rig, PassedOverPrefix));
    }

    /// <summary>
    /// A bulletin that has aired does not come again. An older one that has not aired and is not stored takes its place while it is within
    /// the age limit of 6 h; else the block has the episodes of its shows alone, with no request, and the log names the dated show.
    /// </summary>
    /// <param name="hoursOld">The age of the older bulletin.</param>
    /// <param name="expected">The episodes of the block.</param>
    /// <param name="passedOver">The lines about shows without an episode.</param>
    [Theory]
    [InlineData(6, new[] { "radio-podcast-en/1", "show-a/3" }, new string[0])]
    [InlineData(7, new[] { "show-a/3" }, new[] { "Show passed over: feed radio-podcast-en, no_episode." })]
    public async Task HandleAsync_NewestBulletinHasAired_DoesNotTakeItAsync(int hoursOld, string[] expected, string[] passedOver)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, rig.Episode(1) with { PublishedAt = ProgrammeRig.Now.AddHours(-hoursOld) }, Bulletin(rig, 2, hoursOld: 1));
        await SeedAsync(rig, s_showA, Stored(rig, 3, s_showA, 600));
        await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddMinutes(-30), DatedFeedId, EpisodeStoreSeed.EpisodeId(2));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(expected, Names(result));
        Assert.Equal(passedOver, Lines(rig, PassedOverPrefix));
        Assert.Equal(hoursOld == 6 ? [EnclosurePath] : [], EnclosurePaths(rig));
    }

    /// <summary>While the block on air holds a bulletin that it has not started, the next block has the episodes of its shows alone.</summary>
    [Fact]
    public async Task HandleAsync_BlockOnAirHoldsTheBulletin_DoesNotTakeItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock);
        await SeedBulletinOfTheFirstBlockAsync(rig);
        await rig.Services.GetRequiredService<Reservations>().OrderWrittenAsync((await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(FirstId, TestContext.Current.CancellationToken))!);

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        AssertPlays(result, s_showB, 2);
    }

    /// <summary>
    /// A second run of a preparation, as after a restart, takes the bulletin that the first one chose, not an older one: what the block
    /// itself holds does not keep the bulletin from it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SecondRunOfABlockWithABulletin_TakesTheSameOneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(s_beforeSecondBlock);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, Bulletin(rig, 5, hoursOld: 1), Bulletin(rig, 6, hoursOld: 2));
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        SegmentResult first = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Act
        SegmentResult second = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal(["radio-podcast-en/5", "show-b/2"], Names(first));
        Assert.Equal(["radio-podcast-en/5", "show-b/2"], Names(second));
    }

    /// <summary>
    /// A bulletin that the first block had and did not start is free after the end of that block: the next one takes it, although the
    /// repeat of the first block is still to come, because a repeat takes no bulletin over.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EndedBlockDidNotStartTheBulletin_TakesItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync(new DateTimeOffset(2026, 12, 15, 10, 1, 0, TimeSpan.Zero));
        await SeedBulletinOfTheFirstBlockAsync(rig);

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, SecondId));

        // Assert
        Assert.Equal(["radio-podcast-en/5", "show-b/2"], Names(result));
    }

    /// <summary>
    /// The download of a bulletin is one of the two of a preparation, whether it brings a file or not: one download is left for the show of
    /// the block.
    /// </summary>
    /// <param name="fails">Whether the request for the bulletin gets the answer 404.</param>
    /// <param name="expected">The episodes of the block.</param>
    [Theory]
    [InlineData(false, new[] { "radio-podcast-en/9", "show-a/4" })]
    [InlineData(true, new[] { "show-a/4" })]
    public async Task HandleAsync_BulletinIsNotStored_LeavesOneDownloadAsync(bool fails, string[] expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await rig.SeedEpisodesAsync(rig.Episode(9));
        await SeedFourAsync(rig);
        rig.Enclosures.Script("/episodes/9.mp3", fails ? ClipAnswer.Status(404) : ClipAnswer.Bytes(GeneratedMp3.Build(25, "bulletin")));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(expected, Names(result));
        Assert.Equal(["/episodes/9.mp3", "/episodes/4.mp3"], EnclosurePaths(rig));
        (List<string> episodes, int downloads) = await ChoicesAsync(rig, "2026-12-15");
        Assert.Equal(expected, episodes);
        Assert.Equal(2, downloads);
    }

    /// <summary>
    /// The bulletin takes its time from the 1620 s of a block of 30 min: one of 600 s with a link of 4 s and two gaps of 0.5 s leaves 1015 s
    /// for an episode.
    /// </summary>
    /// <param name="seconds">The length of the episode.</param>
    /// <param name="expected">The episodes of the block.</param>
    [Theory]
    [InlineData(1015, new[] { "radio-podcast-en/1", "show-a/2" })]
    [InlineData(1015.5, new[] { "radio-podcast-en/1" })]
    public async Task HandleAsync_EpisodeAfterABulletin_HasTheTimeThatItLeavesAsync(double seconds, string[] expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, Bulletin(rig, 1, hoursOld: 1) with { Seconds = 600 });
        await SeedAsync(rig, s_showA, Stored(rig, 2, s_showA, seconds));
        await RunningOrderExecutorTests.SeedPhraseAsync(rig, "And now, Example Show, from Example Publisher.", new string('a', 64), 4);

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_halfHourEnd));

        // Assert
        Assert.Equal(expected, Names(result));
    }

    /// <summary>
    /// A bulletin that needs more than the 1620 s of a block of 30 min, or whose file is larger than an episode may be, does not come, and
    /// it gets no request.
    /// </summary>
    /// <param name="seconds">The length that the feed states.</param>
    /// <param name="bytes">The size that the feed states; the largest one allowed is 1 MiB.</param>
    /// <param name="expected">The episodes of the block.</param>
    /// <param name="passedOver">The lines about shows without an episode.</param>
    [Theory]
    [InlineData(1620, 1048576, new[] { "radio-podcast-en/1" }, new[] { "Show passed over: feed show-a, too_long." })]
    [InlineData(1621, 1048576, new[] { "show-a/2" }, new[] { "Show passed over: feed radio-podcast-en, too_long." })]
    [InlineData(1620, 1048577, new[] { "show-a/2" }, new[] { "Show passed over: feed radio-podcast-en, too_large." })]
    public async Task HandleAsync_BulletinTooLongOrTooLarge_IsPassedOverAsync(int seconds, long bytes, string[] expected, string[] passedOver)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values => values[PodcastSettings.MaxEnclosureBytesKey] = MaxEpisodeBytes.ToString(CultureInfo.InvariantCulture), s_showA);
        await rig.SeedEpisodesAsync(rig.Episode(1, feedSeconds: seconds) with { FeedBytes = bytes });
        await SeedAsync(rig, s_showA, Stored(rig, 2, s_showA, 600));
        rig.Meter.Script(PartName(rig.Episode(1).EnclosureUrl), seconds);

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow(hardOutAt: s_halfHourEnd));

        // Assert
        Assert.Equal(expected, Names(result));
        Assert.Equal(expected[0] == "show-a/2" ? [] : [EnclosurePath], EnclosurePaths(rig));
        Assert.Equal(passedOver, Lines(rig, PassedOverPrefix));
    }

    /// <summary>
    /// A repeat has a bulletin of its own before the episodes that it takes over. When the file of the one episode of the earlier block is
    /// damaged, the repeat chooses from the shows of that block, although it has the bulletin already.
    /// </summary>
    /// <param name="isDamaged">Whether the file of the repeated episode is damaged.</param>
    /// <param name="expected">The episodes of the repeat.</param>
    [Theory]
    [InlineData(false, new[] { "radio-podcast-en/5", "show-a/1" })]
    [InlineData(true, new[] { "radio-podcast-en/5", "show-b/2" })]
    public async Task HandleAsync_RepeatWithoutNews_TakesABulletinFirstAsync(bool isDamaged, string[] expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartDayAsync();
        EpisodeRecord repeated = Stored(rig, 1, s_showA, 600);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, Bulletin(rig, 5, hoursOld: 1));
        await SeedAsync(rig, s_showA, repeated);
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600));
        await WriteFirstBlockAsync(rig, (s_showA, repeated, "played"));
        if (isDamaged)
        {
            await File.WriteAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeFile(repeated.Sha256!), [1], TestContext.Current.CancellationToken);
        }

        // Act
        SegmentResult result = await rig.CandidateAsync(BlockWindow(rig, RepeatId));

        // Assert
        Assert.Equal(expected, Names(result));
    }

    /// <summary>A development run that names a lasting show takes no bulletin, although it has no news.</summary>
    [Fact]
    public async Task HandleAsync_RunNamesALastingShow_TakesNoBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, Bulletin(rig, 1, hoursOld: 1));
        await SeedAsync(rig, s_showA, Stored(rig, 2, s_showA, 600));

        // Act
        SegmentResult result = await rig.CandidateAsync(rig.ShowsWindow("2026-12-15.1") with { FeedId = s_showA.Id });

        // Assert
        AssertPlays(result, s_showA, 2);
    }

    /// <summary>Stores a bulletin, which the running order of the first block names and which has not started, and an episode of the second show.</summary>
    private static async Task SeedBulletinOfTheFirstBlockAsync(ProgrammeRig rig)
    {
        EpisodeRecord bulletin = Bulletin(rig, 5, hoursOld: 1);
        await SeedAsync(rig, DirectorTestHost.PodcastShow, bulletin).ConfigureAwait(false);
        await SeedAsync(rig, s_showB, Stored(rig, 2, s_showB, 600)).ConfigureAwait(false);
        await WriteFirstBlockAsync(rig, (DirectorTestHost.PodcastShow, bulletin, "to come")).ConfigureAwait(false);
    }

    /// <summary>A bulletin of 300 s with a stored file of its own, published some hours before now.</summary>
    private static EpisodeRecord Bulletin(ProgrammeRig rig, int number, int hoursOld) =>
        Stored(rig, number, DirectorTestHost.PodcastShow, 300) with { PublishedAt = rig.Time.GetUtcNow().AddHours(-hoursOld) };

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>Starts a rig whose feed list has these shows after the dated show of the test feed list.</summary>
    private static Task<ProgrammeRig> StartAsync(params FeedDefinition[] shows) => StartAsync(_ => { }, meter: null, shows);

    private static Task<ProgrammeRig> StartAsync(FakeEpisodeMeter meter, params FeedDefinition[] shows) => StartAsync(_ => { }, meter, shows);

    private static Task<ProgrammeRig> StartAsync(Action<IDictionary<string, string?>> adjust, params FeedDefinition[] shows) => StartAsync(adjust, meter: null, shows);

    private static Task<ProgrammeRig> StartAsync(Action<IDictionary<string, string?>> adjust, FakeEpisodeMeter? meter, FeedDefinition[] shows) =>
        ProgrammeRig.StartAsync(
            values =>
            {
                for (int i = 0; i < shows.Length; i++)
                {
                    DirectorTestHost.AddShow(values, 3 + i, shows[i]);
                }

                adjust(values);
            },
            meter: meter);

    /// <summary>
    /// Starts a rig whose day has three blocks: 06:00 and 10:00 with the first two shows, and 14:00, the repeat of the first one. The third
    /// show is in the feed list only. An episode has at most 1 MiB, and the storage limit is that of two. Playout fills the block of now: it
    /// has looked before there is an episode, so it holds none that a test stores, and it has asked what the blocks hold.
    /// </summary>
    private static async Task<ProgrammeRig> StartDayAsync(DateTimeOffset? now = null, Action<WebApplicationBuilder>? configure = null)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values =>
            {
                DirectorTestHost.AddShow(values, 3, s_showA);
                DirectorTestHost.AddShow(values, 4, s_showB);
                DirectorTestHost.AddShow(values, 5, s_showC);
                values[PodcastSettings.MaxEnclosureBytesKey] = MaxEpisodeBytes.ToString(CultureInfo.InvariantCulture);
                values[ArchiveSettings.MaxBytesKey] = (2 * MaxEpisodeBytes).ToString(CultureInfo.InvariantCulture);
                DirectorTestHost.AddRepeatDay(values, new TimeOnly(10, 0), [s_showA.Id, s_showB.Id], [s_showA.Id, s_showB.Id]);
            },
            configure,
            now ?? new DateTimeOffset(2026, 12, 15, 13, 45, 0, TimeSpan.Zero)).ConfigureAwait(false);
        await StationRig.PlayoutIdleAsync(rig.Host).ConfigureAwait(false);
        return rig;
    }

    /// <summary>Gives the host a meter that signals its first measuring and waits for a release.</summary>
    private static Action<WebApplicationBuilder> HoldFirstMeasuring(TaskCompletionSource measuring, Task release) =>
        builder =>
        {
            builder.Services.RemoveAll<IEpisodeMeter>();
            builder.Services.AddSingleton<IEpisodeMeter>(new HeldMeter(measuring, release));
        };

    /// <summary>The start message of a block of the day.</summary>
    private static PrepareProgramme BlockWindow(ProgrammeRig rig, string blockId) =>
        new(rig.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15)).Single(b => b.Id == blockId), SpeechReady: true);

    /// <summary>Writes the running order of the first block of the day, with an ident and these episodes, and what the log has of each.</summary>
    /// <param name="rig">The rig.</param>
    /// <param name="episodes">The episodes, each with what happened to it.</param>
    private static async Task WriteFirstBlockAsync(ProgrammeRig rig, params (FeedDefinition Show, EpisodeRecord Episode, string End)[] episodes)
    {
        RunningOrder order = new(
            FirstId,
            new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                .. episodes.Select((e, i) => PlayoutRig.Entry(i + 1, i + 1, EntryKind.Episode, 600, 0.5) with
                {
                    AudioKey = e.Episode.Sha256!,
                    RefIds = [e.Episode.EpisodeId],
                    FeedId = e.Show.Id,
                    Fill = e.End == "fill",
                }),
            ]);
        await new RunningOrderStore(new StateRootPaths(rig.Host.StateRoot)).WriteAsync(order, TestContext.Current.CancellationToken).ConfigureAwait(false);
        AsRunLog log = rig.Services.GetRequiredService<AsRunLog>();
        foreach ((string end, int index) in episodes.Select((e, i) => (e.End, i + 1)))
        {
            if (end is not ("left out" or "to come"))
            {
                await log.RecordStartedAsync(order, order.Entries[index], TestContext.Current.CancellationToken).ConfigureAwait(false);
            }

            (AsRunOutcome Outcome, AsRunReason? Reason)? record = end switch
            {
                "on air" or "to come" => null,
                "crash" => (AsRunOutcome.Interrupted, null),
                "stop" => (AsRunOutcome.Failed, AsRunReason.Shutdown),
                "left out" => (AsRunOutcome.Skipped, AsRunReason.HardOut),
                "failed" => (AsRunOutcome.Failed, AsRunReason.PlayerFailed),
                _ => (AsRunOutcome.Played, null),
            };
            if (record is { } ended)
            {
                await log.RecordEntryAsync(order, order.Entries[index], ended.Outcome, ended.Reason, TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Lets playout take an episode as fill for the first block of the day and start it, and end it when it has ended.</summary>
    private static async Task AirFillAsync(ProgrammeRig rig, FeedDefinition show, EpisodeRecord episode, bool hasEnded)
    {
        Block block = BlockWindow(rig, FirstId).Block;
        RunningOrderEntry entry = PlayoutRig.Entry(0, 0, EntryKind.Episode, 600, 0.5) with { AudioKey = episode.Sha256!, RefIds = [episode.EpisodeId], FeedId = show.Id, Fill = true };
        RunningOrder? order = await rig.Services.GetRequiredService<Reservations>().AddFillAsync(
            block,
            async _ => await rig.Services.GetRequiredService<RunningOrderStore>().AddFillAsync(block, [[entry]], TestContext.Current.CancellationToken).ConfigureAwait(false),
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        AsRunLog log = rig.Services.GetRequiredService<AsRunLog>();
        await log.RecordStartedAsync(order!, order!.Entries[0], TestContext.Current.CancellationToken).ConfigureAwait(false);
        if (hasEnded)
        {
            await log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>An episode of a show with a stored file of its own and a stated length.</summary>
    private static EpisodeRecord Stored(ProgrammeRig rig, int number, FeedDefinition show, double seconds) =>
        rig.Episode(number, storedFrames: 25, tag: "episode " + number, show: show) with { Seconds = seconds };

    /// <summary>Gives the first show four episodes that were never requested, number 4 the newest, each with a body of its own.</summary>
    private static async Task SeedFourAsync(ProgrammeRig rig)
    {
        await SeedAsync(rig, s_showA, [.. Enumerable.Range(1, 4).Select(n => Older(rig.Episode(n, show: s_showA), days: 4 - n))]).ConfigureAwait(false);
        foreach (int number in Enumerable.Range(1, 4))
        {
            rig.Enclosures.Script("/episodes/" + number + ".mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25, "body " + number)));
        }
    }

    /// <summary>What the choice file of a block has: its episodes, each as its show and number, and the count of the downloads.</summary>
    private static async Task<(List<string> Episodes, int Downloads)> ChoicesAsync(ProgrammeRig rig, string blockId)
    {
        using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, "checkpoints", blockId, "choices.json"), TestContext.Current.CancellationToken).ConfigureAwait(false));
        return (
            [.. file.RootElement.GetProperty("episodes").EnumerateArray().Select(e => e.GetProperty("feed_id").GetString() + "/" + e.GetProperty("episode_id").GetString()![EpisodeIdPrefix.Length..])],
            file.RootElement.GetProperty("downloads").GetInt32());
    }

    /// <summary>The episodes of a result in the order of air, each as its show and number.</summary>
    private static List<string> Names(SegmentResult result) => [.. result.Entries.Select(e => e.FeedId + "/" + Assert.Single(e.RefIds)[EpisodeIdPrefix.Length..])];

    private static Task SeedAsync(ProgrammeRig rig, FeedDefinition show, params EpisodeRecord[] episodes) =>
        EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, show.Id, episodes);

    /// <summary>Writes the airing of the numbered episode of a show in the scheduled programme of an earlier day.</summary>
    private static Task AiredAsync(ProgrammeRig rig, FeedDefinition show, int number, int daysAgo)
    {
        DateTimeOffset at = ProgrammeRig.Now.AddDays(-daysAgo);
        return EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, ProgrammeIds.Day(DateOnly.FromDateTime(at.UtcDateTime)), at, show.Id, EpisodeStoreSeed.EpisodeId(number));
    }

    /// <summary>Gives the first two shows one episode each, whose download answers 404.</summary>
    private static async Task SeedTwoFailingShowsAsync(ProgrammeRig rig)
    {
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA)).ConfigureAwait(false);
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB)).ConfigureAwait(false);
        rig.Enclosures.Script("/episodes/1.mp3", ClipAnswer.Status(404));
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Status(404));
    }

    /// <summary>Merges a hand-written feed of these episodes into the store of a show.</summary>
    private static async Task MergeAsync(ProgrammeRig rig, FeedDefinition show, params EpisodeRecord[] episodes)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(FeedBodies.Podcast(episodes)));
        FeedDocument document = FeedReader.Read(stream, show.Id, show.SourceName, ProgrammeRig.Now, NullLogger.Instance);
        await rig.Services.GetRequiredService<EpisodeStore>().MergeAsync(show, document, ProgrammeRig.Now, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>The episode, published some days earlier.</summary>
    private static EpisodeRecord Older(EpisodeRecord episode, int days = 1) => episode with { PublishedAt = episode.PublishedAt!.Value.AddDays(-days) };

    /// <summary>A fresh fetch state of the enclosure host of a show.</summary>
    private static FetchState HostState(FeedDefinition show) =>
        new(show.EnclosureHosts[0], null, ProgrammeRig.Now, 30 * 60, 0, new DateOnly(2026, 12, 15), 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));

    private static Task WriteHostAsync(ProgrammeRig rig, FetchState state) =>
        rig.Services.GetRequiredService<FetchStateStore>().WriteAsync(state, TestContext.Current.CancellationToken);

    /// <summary>Checks that the podcast is ready with the numbered episode of a show.</summary>
    private static void AssertPlays(SegmentResult result, FeedDefinition show, int number)
    {
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        SegmentEntry entry = Assert.Single(result.Entries);
        Assert.Equal((show.Id, EpisodeIdPrefix + number), (entry.FeedId, Assert.Single(entry.RefIds)));
    }

    /// <summary>The paths of the enclosure requests in arrival order, without those of robots.txt.</summary>
    private static List<string> EnclosurePaths(ProgrammeRig rig) => [.. rig.Enclosures.Requests.Select(r => r.Path).Where(p => p != FakeClipServer.RobotsPath)];

    /// <summary>The part file name of an enclosure: the lower-case hexadecimal SHA-256 of its URL with <c>.part.mp3</c>.</summary>
    private static string PartName(string enclosureUrl) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))) + ".part.mp3";

    private static PodcastCandidateExecutor Create(ProgrammeRig rig) =>
        ActivatorUtilities.CreateInstance<PodcastCandidateExecutor>(rig.Services, PodcastExecutorId, rig.Services.GetRequiredService<EnclosureDownload>());

    private static Task<SegmentResult> RunAsync(ProgrammeRig rig, SegmentResult trigger) =>
        Create(rig).HandleAsync(trigger, new FakeWorkflowContext(rig.ShowsWindow()), TestContext.Current.CancellationToken).AsTask();

    private static List<string> ResultLines(ProgrammeRig rig) => Lines(rig, ResultLinePrefix);

    /// <summary>The log lines with a prefix, in order.</summary>
    private static List<string> Lines(ProgrammeRig rig, string prefix) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(prefix, StringComparison.Ordinal))];

    /// <summary>Waits until the part file has bytes on disk and returns their count; the download gives no signal per write, so it polls.</summary>
    private static async Task<long> PartBytesAsync(string path)
    {
        while (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            await Task.Delay(s_poll, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return new FileInfo(path).Length;
    }

    /// <summary>A meter that signals when it starts, then waits for a release that ignores the caller's token, and answers one minute.</summary>
    private sealed class HeldMeter(TaskCompletionSource measuring, Task release) : IEpisodeMeter
    {
        public bool IsAvailable => true;

        public async Task<EpisodeMeasurement?> MeasureAsync(string path, CancellationToken cancellationToken)
        {
            measuring.TrySetResult();
            await release.ConfigureAwait(false);
            return FakeEpisodeMeter.DefaultMeasurement;
        }
    }
}
