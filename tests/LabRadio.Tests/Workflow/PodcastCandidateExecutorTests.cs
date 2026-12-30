// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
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
/// two downloads of one preparation, the reason of an omitted podcast, and the log lines of the choice.
/// </summary>
public sealed class PodcastCandidateExecutorTests
{
    private const string PodcastExecutorId = "podcast";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string ResultLinePrefix = "Podcast segment ";
    private const string PassedOverPrefix = "Show passed over: ";
    private const string ToAirPrefix = "Episode to air: ";
    private const string LostPrefix = "Episode lost: ";
    private const string DatedFeedId = "radio-podcast-en";
    private const string EpisodeIdPrefix = "https://podcast.example/episodes/";
    private const string TooLongText = "too_long";

    private static readonly DateTimeOffset s_requestedAt = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(10);
    private static readonly SegmentResult s_newsOmitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    /// <summary>The time limit of one download: a third of the podcast budget of 1 min.</summary>
    private static readonly TimeSpan s_downloadLimit = TimeSpan.FromSeconds(20);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");
    private static readonly FeedDefinition s_showC = Lasting("show-c");

    /// <summary>A window of 10 min: with the fit allowance of 180 s it holds an episode of at most 420 s.</summary>
    private static readonly PrepareProgramme s_shortWindow = ProgrammeRig.Window() with { HardOutAt = new DateTimeOffset(2026, 12, 15, 7, 10, 0, TimeSpan.Zero) };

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
    /// Three lasting shows and a dated one, the lasting ones with hand-written feeds of old episodes, over seven programme days: the
    /// lasting shows take turns, each with a new episode, and the dated show, which has a fresh episode, never plays; each entry names
    /// its show and has the credit line of it.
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
            PrepareProgramme first = ProgrammeRig.Window(programmeId: "2026-12-" + (15 + day));
            PrepareProgramme window = first with { StartAt = first.StartAt.AddDays(day), HardOutAt = first.HardOutAt.AddDays(day) };
            SegmentEntry entry = Assert.Single((await rig.CandidateAsync(window)).Entries);
            played.Add((entry.FeedId, entry.Credit, Assert.Single(entry.RefIds)));
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, window.ProgrammeId, window.StartAt, entry.FeedId, entry.RefIds[0]);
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
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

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
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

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
        SegmentResult development = await rig.CandidateAsync(ProgrammeRig.Window(programmeId: "2026-12-15.1"));

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.DownloadFailed, first.Reason);
        Assert.Equal((SegmentReason?)SegmentReason.NoEpisode, second.Reason);
        Assert.Equal(["/episodes/1.mp3", "/episodes/2.mp3"], afterSecond);
        AssertPlays(development, s_showC, 3);
    }

    /// <summary>
    /// The downloads of a scheduled programme count from its start less the preparation lead of 15 min: two requests at that instant leave
    /// none, two requests one second before it leave both.
    /// </summary>
    /// <param name="secondsBefore">The seconds of the earlier requests before that instant.</param>
    /// <param name="requests">The expected enclosure requests of this run.</param>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public async Task HandleAsync_EarlierRequests_CountFromThePreparationStartAsync(int secondsBefore, int requests)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        DateTimeOffset requestedAt = new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero).AddSeconds(-secondsBefore);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA) with { RequestedAt = requestedAt });
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB) with { RequestedAt = requestedAt }, rig.Episode(3, show: s_showB));

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        Assert.Equal(requests == 0 ? SegmentReason.NoEpisode : null, result.Reason);
        Assert.Equal(requests, EnclosurePaths(rig).Count);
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
        SegmentResult first = await rig.CandidateAsync(s_shortWindow);
        int before = rig.Enclosures.Requests.Count;

        // Act
        SegmentResult second = await rig.CandidateAsync(s_shortWindow);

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
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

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
    /// request and is no download, so the shows after it still have two, one that fails and one that plays.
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
        await MergeAsync(rig, s_showA, rig.Episode(4, show: s_showA) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-1) });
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
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showC, 3);
        Assert.Equal(
            ["Show passed over: feed show-b, too_long.", "Show passed over: feed radio-podcast-en, no_episode.", "Show passed over: feed show-a, no_episode."],
            Lines(rig, PassedOverPrefix));
        Assert.Equal(["Episode to air: feed show-c, episode https://podcast.example/episodes/3, " + text], Lines(rig, ToAirPrefix));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("Placeholder episode", StringComparison.Ordinal));
    }

    /// <summary>
    /// With no new episode the stored one that aired longest ago, of all lasting shows, plays with no request; its entry says that it is a
    /// replay, and so does the log.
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
        AssertPlays(result, s_showB, 2);
        Assert.True(result.Entries[0].Replay);
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(["Episode to air: feed show-b, episode https://podcast.example/episodes/2, replay, stored."], Lines(rig, ToAirPrefix));
    }

    /// <summary>
    /// After two failed downloads a replay plays before a dated episode that is not stored. The log names each show whose episode did not
    /// play, the dated one included, and not the show of the replay, whose newer episode was one of the two.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TwoFailedDownloads_ReplaysBeforeADatedEpisodeThatIsNotStoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(s_showA, s_showB);
        await SeedTwoFailingShowsAsync(rig);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), Older(rig.Episode(3, storedFrames: 25, show: s_showA)) with { RequestedAt = ProgrammeRig.Now.AddDays(-2) });
        await rig.SeedEpisodesAsync(rig.Episode(4));
        await AiredAsync(rig, s_showA, 3, daysAgo: 1);

        // Act
        SegmentResult result = await RunAsync(rig, s_newsOmitted);

        // Assert
        AssertPlays(result, s_showA, 3);
        Assert.True(result.Entries[0].Replay);
        Assert.Equal(["/episodes/2.mp3", "/episodes/1.mp3"], EnclosurePaths(rig));
        Assert.Equal(["Show passed over: feed show-b, no_episode.", "Show passed over: feed radio-podcast-en, no_episode."], Lines(rig, PassedOverPrefix));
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

    private static Task SeedAsync(ProgrammeRig rig, FeedDefinition show, params EpisodeRecord[] episodes) =>
        EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, show.Id, episodes);

    /// <summary>Writes the airing of the numbered episode of a show in the scheduled programme of an earlier day.</summary>
    private static Task AiredAsync(ProgrammeRig rig, FeedDefinition show, int number, int daysAgo)
    {
        DateTimeOffset at = ProgrammeRig.Now.AddDays(-daysAgo);
        return EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, ProgrammeIds.Scheduled(at), at, show.Id, EpisodeStoreSeed.EpisodeId(number));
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
        Create(rig).HandleAsync(trigger, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken).AsTask();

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
            measuring.SetResult();
            await release.ConfigureAwait(false);
            return FakeEpisodeMeter.DefaultMeasurement;
        }
    }
}
