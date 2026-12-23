// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the podcast candidate executor: the ready path with a download from the fake enclosure server, the reuse of a stored
/// file, the retention sweep and the aired check at the start, the triggers, and one result on every failure; only a cancelled run
/// token ends it without a result.
/// </summary>
public sealed class PodcastCandidateExecutorTests
{
    private const string PodcastExecutorId = "podcast";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string ResultLinePrefix = "Podcast segment ";

    private static readonly DateTimeOffset s_requestedAt = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(10);
    private static readonly SegmentResult s_newsOmitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    /// <summary>
    /// Ready path: a store with one fresh, unrequested episode gives one ready podcast result with one <c>episode</c> entry: the SHA-256
    /// of the served bytes, the meter's seconds, "&lt;show&gt;: &lt;title&gt;", the credit and publisher link of the record and the
    /// episode id; the file is stored under its SHA-256 and the record holds the SHA-256 and the seconds; one enclosure request,
    /// no part file left, and no <c>speak</c> or writer call.
    /// </summary>
    [Fact]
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
        string file = Path.Combine(rig.Host.StateRoot, "episodes", sha256 + ".mp3");
        Assert.Equal(served, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal((sha256, 14.4), (stored.Sha256, stored.Seconds));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(rig.Host.StateRoot, "episodes"), "*.part"));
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
    /// A body that stalls after its first bytes past <c>Programme:PodcastBudget</c> (1 min here) on the fake clock gives <c>omitted</c>,
    /// <c>budget_exhausted</c>; the part file held some of the first bytes while the body stalled and is gone after; one result line.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BodyStallsPastPodcastBudget_IsOmittedBudgetExhaustedAndPartIsGoneAsync()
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
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.InRange(partWhileStalled, 1, FirstBytes);
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.BudgetExhausted, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(Directory.EnumerateFiles(episodes, "*.part"));
        Assert.Equal(["Podcast segment Omitted (BudgetExhausted)."], ResultLines(rig));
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

    /// <summary>The part file name of an enclosure: the lower-case hexadecimal SHA-256 of its URL with <c>.part</c>.</summary>
    private static string PartName(string enclosureUrl) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))) + ".part";

    private static PodcastCandidateExecutor Create(ProgrammeRig rig) =>
        ActivatorUtilities.CreateInstance<PodcastCandidateExecutor>(rig.Services, PodcastExecutorId, rig.Services.GetRequiredService<EnclosureDownload>());

    private static Task<SegmentResult> RunAsync(ProgrammeRig rig, SegmentResult trigger) =>
        Create(rig).HandleAsync(trigger, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken).AsTask();

    private static List<string> ResultLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(ResultLinePrefix, StringComparison.Ordinal))];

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
