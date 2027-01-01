// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using static LabRadio.Tests.Support.NewsroomChanges;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// What the work with recordings and the choice of the episode report: the choice of the pairs, the check of the stored files, a download,
/// its measuring and a removal are pieces of the one persona, in a preparation and for the stock; the way from the order of the shows to the
/// episode is the one piece of the other. The time of a preparation is 06:45, that of the stock 05:00.
/// </summary>
public sealed class RecordingReportTests
{
    private const string EnclosurePath1 = "/episodes/1.mp3";
    private const string ProgrammeId = "2026-12-15";
    private const string TriedLine = "Podcast episode tried: ";
    private const string MeasuredLine = "Podcast episode measured: ";
    private const int MiB = 1024 * 1024;

    private static readonly DateTimeOffset s_stockTime = new(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);
    private static readonly SegmentResult s_newsOmitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);
    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");
    private static readonly (long PairId, int JaLength)[] s_sixPairs = [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5), (9000006, 1)];

    /// <summary>
    /// The choice of the pairs passes on the chosen ones, and none without a pool or without a pair for the level. It fails when the pool or
    /// the record of the airings cannot be read, and when there are pairs for the level but no clip of them is valid; one bad clip among good
    /// ones is no failure.
    /// </summary>
    /// <param name="pool">What the choice finds.</param>
    /// <param name="end">The states after the start of the work.</param>
    [Theory]
    [InlineData("six pairs", new[] { "working 06:45 5", "done 06:45 5" })]
    [InlineData("no pool", new[] { "done 06:45 0" })]
    [InlineData("no pair for the level", new[] { "done 06:45 0" })]
    [InlineData("no valid clip", new[] { "failed 06:45 0" })]
    [InlineData("one damaged clip", new[] { "working 06:45 5", "done 06:45 5" })]
    [InlineData("pool locked", new[] { "failed 06:45 0" })]
    [InlineData("no readable line", new[] { "failed 06:45 0" })]
    [InlineData("airings locked", new[] { "failed 06:45 0" })]
    public async Task Pairs_OneChoice_PassesOnTheChosenPairsAsync(string pool, string[] end)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        StateRootPaths paths = new(rig.Host.StateRoot);
        if (pool == "no readable line")
        {
            await PairPoolSeed.WritePoolAsync(rig.Host.StateRoot, ["{"]);
        }
        else if (pool != "no pool")
        {
            await PairPoolSeed.WriteAsync(
                rig.Host.StateRoot,
                pool switch
                {
                    "no pair for the level" => [(9000001, 21)],
                    "no valid clip" => [(9000001, 4), (9000002, 2)],
                    _ => s_sixPairs,
                },
                withoutClip: pool == "no valid clip" ? 9000001 : null,
                wrongRiffSize: pool is "no valid clip" or "one damaged clip" ? 9000002 : null);
        }

        using FileStream? locked = pool switch
        {
            "pool locked" => Lock(paths.PairPool),
            "airings locked" => Lock(paths.AsRun),
            _ => null,
        };

        // Act
        await PairsAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["waiting - 0", "working 06:45 0", .. end], changes.Of(PersonaId.Recordings));
        changes.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>The time limit of the pairs ends before the choice, while the pool is read: the choice fails.</summary>
    [Fact]
    public async Task Pairs_TimeLimitEndsBeforeTheChoice_FailsAsync()
    {
        // Arrange
        ProgrammeRig? started = null;
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<PairPool>>(
            new LineLogger<PairPool>(string.Empty, () => started!.Time.Advance(TimeSpan.FromMinutes(1)))));
        started = rig;
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_sixPairs);
        File.Delete(new StateRootPaths(rig.Host.StateRoot).AudioFile(pairs[0].AudioKey));

        // Act
        SegmentResult result = await PairsAsync(rig);

        // Assert
        Assert.Equal(SegmentReason.BudgetExhausted, result.Reason);
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>A failure after the choice of the pairs takes nothing back: the segment has the chosen pairs.</summary>
    [Fact]
    public async Task Pairs_FailureAfterTheChoice_StaysDoneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<PairsExecutor>>(
            new LineLogger<PairsExecutor>(PairsExecutor.ChosenLogPrefix, () => throw new InvalidOperationException("after the choice"))));
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_sixPairs);

        // Act
        SegmentResult result = await PairsAsync(rig);

        // Assert
        Assert.Equal((SegmentReason.ExecutorFailed, 5), (result.Reason, result.Entries.Count));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 5", "done 06:45 5"], rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>
    /// An episode that is downloaded and one that is taken from the archive are each one more recording: a download and its measuring, or the
    /// check of the stored file and its use, are two pieces with one count. The choice is open all the time.
    /// </summary>
    /// <param name="isStored">Whether the file of the episode is stored.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Candidate_EpisodeIsMadeReady_CountsItOnceAsync(bool isStored)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, rig.Episode(1, storedFrames: isStored ? 25 : null, show: s_showA));

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(isStored, rig.Enclosures.Requests.Count == 0);
        Assert.Equal(
            ["waiting - 0", "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 1", "done 06:45 1"],
            changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 1", "done 06:45 1"], changes.Of(PersonaId.PodcastChoice));
        Assert.All(
            changes.Kept.Where(states => states.Single(s => s.Id == PersonaId.Recordings).State == WorkState.Working),
            states => Assert.Equal("working 06:45 0", Text(states.Single(s => s.Id == PersonaId.PodcastChoice))));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// Each episode of a block is one more recording and one more choice: the check of its file and its use are two pieces, and the choice is
    /// one piece that stays open until the last episode.
    /// </summary>
    [Fact]
    public async Task Candidate_SeveralStoredEpisodes_CountsEachAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedAsync(rig, s_showA, rig.Episode(1, storedFrames: 25, tag: "1", show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 25, tag: "2", show: s_showB));

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal(
            [
                "waiting - 0",
                "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 1", "done 06:45 1",
                "working 06:45 1", "done 06:45 1", "working 06:45 1", "working 06:45 2", "done 06:45 2",
            ],
            changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 1", "working 06:45 2", "done 06:45 2"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// A time limit that cuts the second episode of a block fails the choice and the download that it cuts; both keep the count of the first
    /// episode, which airs.
    /// </summary>
    [Fact]
    public async Task Candidate_CutAfterAnEpisode_BothFailWithItsCountAsync()
    {
        // Arrange
        ProgrammeRig? started = null;
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<PodcastCandidateExecutor>>(

            // The download begins after 45 s of the minute, so the time limit of the podcast ends before that of the download.
            new LineLogger<PodcastCandidateExecutor>(TriedLine + EpisodeStoreSeed.EpisodeId(2), () => started!.Time.Advance(TimeSpan.FromSeconds(45)))));
        started = rig;
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, rig.Episode(1, storedFrames: 25, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        rig.Enclosures.Script("/episodes/2.mp3", new ClipAnswer(Body: GeneratedMp3.Build(30), HoldBody: never.Task));

        // Act
        Task<SegmentResult> run = PodcastAsync(rig);
        await rig.Enclosures.WaitForRequestsAsync(2);
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(s_showA.Id, Assert.Single(result.Entries).FeedId);
        Assert.Equal(
            ["waiting - 0", "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 1", "done 06:45 1", "working 06:45 1", "failed 06:45 1"],
            changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 1", "failed 06:45 1"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// A download that gives no episode is the failure of the recordings alone: the choice goes on to the next show, whose stored episode it
    /// takes, and is done. The recordings stay failed after that. Without the library that measures an episode no download starts, which is
    /// the same failure.
    /// </summary>
    /// <param name="fault">What ends the first download.</param>
    /// <param name="download">The states of the download and its measuring.</param>
    [Theory]
    [InlineData("not found", new[] { "working 06:45 0", "failed 06:45 0" })]
    [InlineData("host refuses", new[] { "working 06:45 0", "failed 06:45 0" })]
    [InlineData("path disallowed", new[] { "working 06:45 0", "failed 06:45 0" })]
    [InlineData("time limit of the download", new[] { "working 06:45 0", "failed 06:45 0" })]
    [InlineData("unreadable", new[] { "working 06:45 0", "done 06:45 0", "working 06:45 0", "failed 06:45 0" })]
    [InlineData("no measuring library", new[] { "failed 06:45 0" })]
    public async Task Candidate_DownloadGivesNoEpisode_OnlyRecordingsFailAsync(string fault, string[] download)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(meter: new FakeEpisodeMeter(isAvailable: fault != "no measuring library"));
        byte[] body = GeneratedMp3.Build(30);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        EpisodeRecord episode = rig.Episode(1, show: s_showA);
        await SeedAsync(rig, s_showA, episode);
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 25, show: s_showB));
        switch (fault)
        {
            case "not found":
                rig.Enclosures.Script(EnclosurePath1, ClipAnswer.Status(404));
                break;
            case "host refuses":
                rig.Enclosures.Script(FakeClipServer.RobotsPath, ClipAnswer.Status(451));
                break;
            case "path disallowed":
                rig.Enclosures.Robots = "User-agent: *\nDisallow: " + EnclosurePath1 + "\n";
                break;
            case "unreadable":
                rig.Meter.ScriptUnreadable(Path.GetFileName(PartPath(rig, episode)));
                break;
            default:
                rig.Enclosures.Script(EnclosurePath1, new ClipAnswer(Body: body, HoldBody: never.Task));
                break;
        }

        // Act
        Task<SegmentResult> run = PodcastAsync(rig);
        if (fault == "time limit of the download")
        {
            await rig.Enclosures.WaitForRequestsAsync(2);
            rig.Time.Advance(TimeSpan.FromSeconds(20));
        }

        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(s_showB.Id, Assert.Single(result.Entries).FeedId);
        Assert.Equal(fault == "no measuring library", rig.Enclosures.Requests.Count == 0);
        Assert.Equal(
            ["waiting - 0", "working 06:45 0", "done 06:45 0", .. download, "working 06:45 0", "working 06:45 1", "failed 06:45 1"],
            changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 1", "done 06:45 1"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// Without the library that measures an episode the recordings fail once for all episodes of a run, however many there are: a report
    /// for each would send every client a change for each, because the clock moves on between them.
    /// </summary>
    [Fact]
    public async Task Candidate_NoMeasuringLibrary_FailsOnceForAllEpisodesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(meter: new FakeEpisodeMeter(isAvailable: false));
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), rig.Episode(3, show: s_showA));
        await SeedAsync(rig, s_showB, rig.Episode(2, show: s_showB));
        rig.Time.AutoAdvanceAmount = TimeSpan.FromTicks(1);

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(SegmentReason.EpisodeUnreadable, result.Reason);
        Assert.Equal(["waiting - 0", "failed 06:45 0"], changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// A feed read that changes the address of the episode, or drops it, before the request makes the download as if it had never begun. With
    /// a new address the choice goes on with that one. The episode that takes the place of a dropped one is too long.
    /// </summary>
    /// <param name="isDropped">Whether the episode is dropped.</param>
    /// <param name="recordings">The recordings after the first download.</param>
    /// <param name="choice">The last state of the choice.</param>
    [Theory]
    [InlineData(false, new[] { "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 1", "done 06:45 1" }, "done 06:45 1")]
    [InlineData(true, new string[0], "done 06:45 0")]
    public async Task Candidate_FeedReadComesBeforeTheRequest_UndoesTheDownloadAsync(bool isDropped, string[] recordings, string choice)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(adjust: values => values[PodcastSettings.MaxEpisodesPerShowKey] = "1");
        rig.Enclosures.Robots = FakeClipServer.DefaultRobots;
        EpisodeRecord episode = rig.Episode(1, show: s_showA);
        await SeedAsync(rig, s_showA, episode);
        EpisodeRecord read = isDropped
            ? rig.Episode(3, feedSeconds: 60 * 60 * 24, show: s_showA) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-1) }
            : episode with { EnclosureUrl = ProgrammeRig.EnclosureUrl(s_showA.EnclosureHosts[0], "moved.mp3").ToString() };

        // Act
        Task<SegmentResult> run = PodcastAsync(rig);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
        await MergeAsync(rig, s_showA, read);
        rig.Time.Advance(TimeSpan.FromSeconds(8));
        await run.ConfigureAwait(true);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["waiting - 0", "working 06:45 0", "waiting - 0", .. recordings], changes.Of(PersonaId.Recordings));
        Assert.Equal(choice, changes.Of(PersonaId.PodcastChoice)[^1]);
        Assert.Empty(changes.Failed);
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// A download that finds no room in the archive does not start and is no work: the check and the use of the stored episode that fits are
    /// the only pieces.
    /// </summary>
    [Fact]
    public async Task Candidate_NoRoomForADownload_IsNoPieceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(adjust: Small);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        await SeedAsync(rig, s_showB, await LargeAsync(rig, 7), await LargeAsync(rig, 8) with { Seconds = 60 * 60 * 24 });

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("No room for a download: ", StringComparison.Ordinal));
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 1", "done 06:45 1"], changes.Of(PersonaId.Recordings));
        Assert.Empty(changes.Failed);
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// A time limit or a cancel that cuts the choice during a download fails both: the download that it cuts and the choice that waits for it.
    /// </summary>
    /// <param name="isCancelled">Whether the run is cancelled; else the time limit of the podcast ends.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Candidate_CutDuringADownload_BothFailAsync(bool isCancelled)
    {
        // Arrange
        ProgrammeRig? started = null;
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<PodcastCandidateExecutor>>(

            // The download begins after 45 s of the minute, so the time limit of the podcast ends before that of the download.
            new LineLogger<PodcastCandidateExecutor>(TriedLine, () => started!.Time.Advance(TimeSpan.FromSeconds(45)))));
        started = rig;
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        rig.Enclosures.Script(EnclosurePath1, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: never.Task));
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SegmentResult> run = PodcastAsync(rig, stop.Token);
        await rig.Enclosures.WaitForRequestsAsync(2);
        if (isCancelled)
        {
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        }
        else
        {
            rig.Time.Advance(TimeSpan.FromSeconds(15));
            Assert.Equal(SegmentReason.BudgetExhausted, (await run.ConfigureAwait(true)).Reason);
        }

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// What ends the choice while the file is measured fails the recordings only when it leaves no stored episode: an exception before the
    /// file is stored does, and a time limit after which the file is stored does not.
    /// </summary>
    /// <param name="isStored">Whether the file is stored, after the time limit; else an exception comes before that.</param>
    /// <param name="measuring">The recordings from the start of the measuring.</param>
    [Theory]
    [InlineData(true, new[] { "working 06:45 0", "working 06:45 1", "done 06:45 1" })]
    [InlineData(false, new[] { "working 06:45 0", "failed 06:45 0" })]
    public async Task Candidate_CutWhileMeasuring_StoredEpisodeIsNoFailureAsync(bool isStored, string[] measuring)
    {
        // Arrange
        ProgrammeRig? started = null;
        Action end = isStored ? () => started!.Time.Advance(TimeSpan.FromMinutes(1)) : () => throw new InvalidOperationException("before the file is stored");
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<EnclosureDownload>>(new LineLogger<EnclosureDownload>(MeasuredLine, end)));
        started = rig;
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(isStored ? SegmentReason.BudgetExhausted : SegmentReason.ExecutorFailed, result.Reason);
        Assert.Equal(isStored, Assert.Single(await rig.StoredEpisodesAsync(s_showA.Id)).Sha256 is not null);
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0", .. measuring], changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// The file of a dated show whose episode has aired goes before the shows are ordered, while the choice is open already. The removal is
    /// the work of the recordings, and a file that cannot be removed is a failure of the recordings alone.
    /// </summary>
    /// <param name="isLocked">Whether the file is held open.</param>
    /// <param name="end">The recordings after the removal.</param>
    [Theory]
    [InlineData(false, "done 06:45 0")]
    [InlineData(true, "failed 06:45 0")]
    public async Task Candidate_DatedEpisodeHasAired_RemovalIsAPieceOfItsOwnAsync(bool isLocked, string end)
    {
        // Arrange
        Assert.SkipUnless(!isLocked || OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        using ProgrammeRig rig = await StartAsync();
        EpisodeRecord aired = rig.Episode(1, storedFrames: 25);
        await rig.SeedEpisodesAsync(aired);
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), aired.EpisodeId);
        string file = new StateRootPaths(rig.Host.StateRoot).EpisodeFile(aired.Sha256!);
        using FileStream? locked = isLocked ? Lock(file) : null;

        // Act
        await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(isLocked, File.Exists(file));
        Assert.Equal(["waiting - 0", "working 06:45 0", end], changes.Of(PersonaId.Recordings));
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        Assert.All(
            changes.Kept.Where(states => states.Single(s => s.Id == PersonaId.Recordings).State == WorkState.Working),
            states => Assert.Equal("working 06:45 0", Text(states.Single(s => s.Id == PersonaId.PodcastChoice))));
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// What ends the segment while the archive is tidied, before the shows are ordered, fails the choice: there is no podcast, so a persona
    /// says why. No file was to be removed yet, so the recordings still wait.
    /// </summary>
    /// <param name="isTimeLimit">Whether the time limit of the podcast ends; else there is an exception that the archive does not catch.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Candidate_CutWhileTheArchiveIsTidied_PodcastChoiceFailsAsync(bool isTimeLimit)
    {
        // Arrange
        ProgrammeRig? started = null;
        Action end = isTimeLimit ? () => started!.Time.Advance(TimeSpan.FromMinutes(1)) : () => throw new InvalidOperationException("in the archive");

        // The archive reads the as-run log first, and a damaged line in it is logged.
        using ProgrammeRig rig = await StartAsync(builder => builder.Services.AddSingleton<ILogger<AsRunIndex>>(new LineLogger<AsRunIndex>(string.Empty, end)));
        started = rig;
        EpisodeRecord aired = rig.Episode(1, storedFrames: 25);
        await rig.SeedEpisodesAsync(aired);
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), aired.EpisodeId);
        StateRootPaths paths = new(rig.Host.StateRoot);
        await File.AppendAllTextAsync(paths.AsRun, "{\n", TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(isTimeLimit ? SegmentReason.BudgetExhausted : SegmentReason.ExecutorFailed, result.Reason);
        Assert.True(File.Exists(paths.EpisodeFile(aired.Sha256!)));
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.PodcastChoice);
    }

    /// <summary>While the archive cannot read what it needs to know, no file goes and no download starts: a failure of the recordings.</summary>
    /// <param name="isLocked">Whether the as-run log is held open; else a running order is damaged.</param>
    /// <param name="isRemoval">Whether files of dated shows are to go; else room is to be made for a download.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Archive_FilesUnreadable_FailsAsync(bool isLocked, bool isRemoval)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        StateRootPaths paths = new(rig.Host.StateRoot);
        if (!isLocked)
        {
            await DamageOrderAsync(paths);
        }

        using FileStream? locked = isLocked ? Lock(paths.AsRun) : null;
        EpisodeArchive archive = rig.Services.GetRequiredService<EpisodeArchive>();
        NewsroomStatus status = rig.Services.GetRequiredService<NewsroomStatus>();

        // Act
        await (isRemoval
            ? archive.RemoveDatedAsync(status.NoBlock, TestContext.Current.CancellationToken)
            : archive.MakeRoomAsync(1, keptSha256: null, status.NoBlock, TestContext.Current.CancellationToken)).ConfigureAwait(true);

        // Assert
        Assert.Equal(["waiting - 0", "failed 06:45 0"], rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>
    /// A stored file that is damaged is a failure of the recordings, also when the next one is intact and is taken. The check of all of them is
    /// one piece, so they are failed only when it is over.
    /// </summary>
    [Fact]
    public async Task Candidate_StoredFilesDamaged_OnlyRecordingsFailAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        EpisodeRecord[] damaged = [rig.Episode(1, storedFrames: 25, tag: "1", show: s_showA), rig.Episode(3, storedFrames: 25, tag: "3", show: s_showA)];
        await SeedAsync(rig, s_showA, damaged);
        await SeedAsync(rig, s_showB, rig.Episode(2, storedFrames: 30, show: s_showB));
        foreach (EpisodeRecord episode in damaged)
        {
            await DamageAsync(rig, episode);
        }

        // Act
        SegmentResult result = await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(s_showB.Id, Assert.Single(result.Entries).FeedId);
        Assert.Equal(
            ["waiting - 0", "working 06:45 0", "failed 06:45 0", "working 06:45 0", "working 06:45 1", "failed 06:45 1"],
            changes.Of(PersonaId.Recordings));
        Assert.Equal("done 06:45 1", changes.Of(PersonaId.PodcastChoice)[^1]);
        changes.AssertOthersWaited(PersonaId.Recordings, PersonaId.PodcastChoice);
    }

    /// <summary>
    /// The planned fill of a running order counts as the pairs and the episodes of a block do, piece after piece. A damaged file of an episode
    /// makes the recordings fail, and the next episode is taken. The build of the running order is done in both cases.
    /// </summary>
    /// <param name="isDamaged">Whether the file of the first of the two episodes is damaged.</param>
    /// <param name="end">The last states of the recordings.</param>
    [Theory]
    [InlineData(false, "done 06:45 4")]
    [InlineData(true, "failed 06:45 3")]
    public async Task Fill_PlannedPieces_CountAsRecordingsAsync(bool isDamaged, string end)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        EpisodeRecord[] episodes = [rig.Episode(1, storedFrames: 25, tag: "1"), rig.Episode(2, storedFrames: 25, tag: "2")];
        await rig.SeedEpisodesAsync(episodes);
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2)]);
        if (isDamaged)
        {
            await DamageAsync(rig, episodes[1]);
        }

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(
            s_newsOmitted,
            new SegmentResult(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []),
            new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []));

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        Assert.Equal(end, changes.Of(PersonaId.Recordings)[^1]);
        changes.AssertBlock(ProgrammeId);
        Assert.StartsWith("done", changes.Of(PersonaId.Continuity)[^1], StringComparison.Ordinal);
        Assert.Equal(isDamaged ? [PersonaId.Recordings] : [], changes.Failed);
    }

    /// <summary>A piece of fill counts for each of its pairs, by the Japanese half, for its episode and for its story, not for a link or a phrase.</summary>
    /// <param name="kind">The kind of the entry after the link.</param>
    /// <param name="count">What the recordings passed on.</param>
    [Theory]
    [InlineData(EntryKind.PairJapanese, 1)]
    [InlineData(EntryKind.PairEnglish, 0)]
    [InlineData(EntryKind.Episode, 1)]
    [InlineData(EntryKind.Story, 1)]
    [InlineData(EntryKind.Ident, 0)]
    public void Fill_PieceIsTaken_CountsItsRecordings(EntryKind kind, int count)
    {
        // Arrange
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(new FakeTimeProvider(s_stockTime));
        EntryKind[] kinds = [EntryKind.Link, kind];

        // Act
        FillChoice.ReportSupply([.. kinds.Select((k, i) => new RunningOrderEntry(i, 0, k, new string('a', 64), 1, 0, 0, "An invented text.", null, []))], status.For("2026-12-15T0700"));

        // Assert
        PersonaState recordings = Present(status).Single(s => s.Id == PersonaId.Recordings);
        Assert.Equal((WorkState.Done, count, "2026-12-15T0700"), (recordings.State, recordings.Count, recordings.Block));
    }

    /// <summary>A damaged episode store counts as empty: the choice is done without an episode, and no persona fails.</summary>
    [Fact]
    public async Task Candidate_EpisodeStoreDamaged_NoPersonaFailsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await DamageStoreAsync(rig);

        // Act
        await PodcastAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0"], changes.Of(PersonaId.PodcastChoice));
        changes.AssertOthersWaited(PersonaId.PodcastChoice);
    }

    /// <summary>In a whole preparation a download that fails makes only the recordings fail; they keep the pairs, and the choice is done without an episode.</summary>
    [Fact]
    public async Task Preparation_DownloadFails_OnlyRecordingsFailAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        rig.Programme.Enclosures.Script(ProgrammeRig.EnclosurePathPrefix + Marker + ".mp3", ClipAnswer.Status(404));

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Equal([PersonaId.Recordings], rig.Changes.Failed);
        Assert.Equal("failed 06:45 5", rig.Changes.Of(PersonaId.Recordings)[^1]);
        Assert.Equal(["waiting - 0", "working 06:45 0", "done 06:45 0"], rig.Changes.Of(PersonaId.PodcastChoice));
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>In a whole preparation an error in the choice of the episode makes only that persona fail.</summary>
    [Fact]
    public async Task Preparation_ErrorInTheChoice_OnlyPodcastChoiceFailsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Services.AddSingleton<ILogger<PodcastCandidateExecutor>>(
            new LineLogger<PodcastCandidateExecutor>(TriedLine, () => throw new InvalidOperationException("in the choice"))));

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Equal([PersonaId.PodcastChoice], rig.Changes.Failed);
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], rig.Changes.Of(PersonaId.PodcastChoice));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 5", "done 06:45 5"], rig.Changes.Of(PersonaId.Recordings));
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// All work of the stock is that of the recordings, its choice too: one look downloads an episode, and the next one, which finds none,
    /// changes nothing.
    /// </summary>
    [Fact]
    public async Task Stock_LookDownloadsAnEpisode_IsTheWorkOfRecordingsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: s_stockTime);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA));
        EpisodeStock stock = Stock(rig);
        NewsroomChanges changes = rig.Host.Newsroom;

        // Act
        await stock.LookAsync(TestContext.Current.CancellationToken);
        int afterTheDownload = changes.Kept.Count;
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        await stock.LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            ["waiting - 0", "working 05:00 0", "done 05:00 0", "working 05:00 0", "working 05:00 1", "done 05:00 1"],
            changes.Of(PersonaId.Recordings));
        Assert.Equal(afterTheDownload, changes.Kept.Count);
        changes.AssertBlock("");
        changes.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>A look of the stock that downloads and removes nothing is no work, for whatever reason it does nothing.</summary>
    /// <param name="reason">The reason.</param>
    [Theory]
    [InlineData("no episode")]
    [InlineData("stock off")]
    [InlineData("store damaged")]
    [InlineData("store locked")]
    [InlineData("no room")]
    public async Task Stock_LookDoesNothing_ReportsNothingAsync(string reason)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(
            adjust: values =>
            {
                Small(values);
                values[ArchiveSettings.StockHoursKey] = reason == "stock off" ? "0" : "24";
            },
            now: s_stockTime);
        await SeedAsync(rig, s_showA, reason == "no episode" ? [] : [rig.Episode(1, show: s_showA)]);
        if (reason == "no room")
        {
            await SeedAsync(rig, s_showB, await LargeAsync(rig, 7), await LargeAsync(rig, 8));
        }
        else if (reason == "store damaged")
        {
            await DamageStoreAsync(rig);
        }

        using FileStream? locked = reason == "store locked" ? Lock(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(s_showA.Id)) : null;

        // Act
        Exception? failure = await Record.ExceptionAsync(() => Stock(rig).LookAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(reason == "store locked", failure is IOException);
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Single(rig.Host.Newsroom.Kept);
        rig.Host.Newsroom.AssertOthersWaited();
    }

    /// <summary>Each file that the stock removes to keep the storage limit is a piece of its own and counts nothing.</summary>
    [Fact]
    public async Task Stock_TwoFilesOverTheLimit_EachRemovalIsAPieceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(
            adjust: values =>
            {
                Small(values);
                values[ArchiveSettings.StockHoursKey] = "0";
            },
            now: s_stockTime);
        EpisodeRecord[] episodes = [await LargeAsync(rig, 6), await LargeAsync(rig, 7), await LargeAsync(rig, 8), await LargeAsync(rig, 9)];
        await SeedAsync(rig, s_showA, episodes);
        foreach (EpisodeRecord episode in episodes)
        {
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, "2026-12-13", s_stockTime.AddDays(-2), s_showA.Id, episode.EpisodeId);
        }

        // Act
        await Stock(rig).LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, Directory.GetFiles(new StateRootPaths(rig.Host.StateRoot).Episodes).Length);
        Assert.Equal(["waiting - 0", "working 05:00 0", "done 05:00 0", "working 05:00 0", "done 05:00 0"], rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertBlock("");
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>A file that the stock removes to have room for a download is a piece before it, and like the download it belongs to no block.</summary>
    [Fact]
    public async Task Stock_DownloadNeedsRoom_RemovalIsAPieceBeforeItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(adjust: Small, now: s_stockTime);
        EpisodeRecord[] stored = [await LargeAsync(rig, 6), await LargeAsync(rig, 7)];
        await SeedAsync(rig, s_showA, [rig.Episode(1, show: s_showA), .. stored]);
        foreach (EpisodeRecord episode in stored)
        {
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, "2026-12-13", s_stockTime.AddDays(-2), s_showA.Id, episode.EpisodeId);
        }

        // Act
        await Stock(rig).LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath1));
        Assert.Equal(
            ["waiting - 0", "working 05:00 0", "done 05:00 0", "working 05:00 0", "done 05:00 0", "working 05:00 0", "working 05:00 1", "done 05:00 1"],
            rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertBlock("");
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>
    /// A fault of the stock is that of the recordings: a download that fails, and a damaged file that a download with the same bytes replaces,
    /// although the episode is stored then.
    /// </summary>
    /// <param name="isDamaged">Whether the stock finds the damaged file; else the download fails.</param>
    /// <param name="expected">The recordings after the start of the download.</param>
    [Theory]
    [InlineData(false, new[] { "failed 05:00 0" })]
    [InlineData(true, new[] { "done 05:00 0", "working 05:00 0", "working 05:00 1", "failed 05:00 1" })]
    public async Task Stock_FaultInALook_OnlyRecordingsFailAsync(bool isDamaged, string[] expected)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: s_stockTime);
        EpisodeRecord stored = rig.Episode(9, storedFrames: 25, show: s_showA);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), stored);
        await DamageAsync(rig, stored);
        rig.Enclosures.Script(EnclosurePath1, isDamaged ? ClipAnswer.Bytes(GeneratedMp3.Build(25)) : ClipAnswer.Status(404));

        // Act
        await Stock(rig).LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(isDamaged, await rig.Services.GetRequiredService<EpisodeStore>().IsIntactAsync(stored.Sha256!, TestContext.Current.CancellationToken));
        Assert.Equal(["waiting - 0", "working 05:00 0", .. expected], rig.Host.Newsroom.Of(PersonaId.Recordings));
        rig.Host.Newsroom.AssertOthersWaited(PersonaId.Recordings);
    }

    /// <summary>
    /// A reset comes while the stock downloads, and pairs are chosen before the download ends: the recordings work on from their start time
    /// with a new count, which gets the pairs and then the episode, once, because it is stored after the reset.
    /// </summary>
    [Fact]
    public async Task Stock_ResetAndPairsDuringADownload_CountInTheNewRoundAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(now: s_stockTime);
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_sixPairs);
        await SeedAsync(rig, s_showA, rig.Episode(1, show: s_showA), rig.Episode(2, show: s_showA) with { PublishedAt = s_stockTime.AddHours(-2) });
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script("/episodes/2.mp3", ClipAnswer.Bytes(GeneratedMp3.Build(25)) with { HoldBody = body.Task });
        EpisodeStock stock = Stock(rig);
        NewsroomChanges changes = rig.Host.Newsroom;
        await stock.LookAsync(TestContext.Current.CancellationToken);
        int before = changes.Of(PersonaId.Recordings).Count;

        // Act
        Task look = stock.LookAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => rig.Enclosures.RequestsTo("/episodes/2.mp3").Count == 1);
        rig.Services.GetRequiredService<NewsroomStatus>().ResetForPreparation();
        await PairsAsync(rig);
        body.SetResult();
        await look.ConfigureAwait(true);

        // Assert
        Assert.Equal(
            ["working 05:00 1", "working 05:00 0", "working 05:00 5", "done 05:00 5", "working 05:00 5", "working 05:00 6", "done 05:00 6"],
            changes.Of(PersonaId.Recordings).Skip(before));
        changes.AssertOthersWaited(PersonaId.Recordings);
    }

    private static FeedDefinition Lasting(string id) => DirectorTestHost.Show(id) with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>
    /// Starts a director with two lasting shows after the dated one; for a test of the stock, which gives the time, also with one block for
    /// each day, from 07:00, that takes its episodes from them. There is no playout, because it reads the as-run log at a moment that a test
    /// does not know.
    /// </summary>
    private static Task<ProgrammeRig> StartAsync(
        Action<WebApplicationBuilder>? configure = null,
        Action<IDictionary<string, string?>>? adjust = null,
        DateTimeOffset? now = null,
        FakeEpisodeMeter? meter = null) =>
        ProgrammeRig.StartAsync(
            values =>
            {
                DirectorTestHost.AddShow(values, 3, s_showA);
                DirectorTestHost.AddShow(values, 4, s_showB);
                if (now is not null)
                {
                    values[ProgrammeSettings.OnAirStartKey] = "07:00";
                    DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [s_showA.Id, s_showB.Id], Repeats: null));
                }

                adjust?.Invoke(values);
            },
            builder =>
            {
                builder.Services.RemovePlayout();
                configure?.Invoke(builder);
            },
            now,
            meter: meter);

    /// <summary>An episode size limit of 1 MiB and a storage limit of 2 MiB.</summary>
    private static void Small(IDictionary<string, string?> values)
    {
        values[PodcastSettings.MaxEnclosureBytesKey] = "1048576";
        values[ArchiveSettings.MaxBytesKey] = "2097152";
    }

    /// <summary>Chooses the pairs of the programme with a speech host that is not ready, so no call is made.</summary>
    private static Task<SegmentResult> PairsAsync(ProgrammeRig rig) => rig.Create<PairsExecutor>(ProgrammeWorkflow.PairsId)
        .HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)), TestContext.Current.CancellationToken)
        .AsTask();

    private static Task<SegmentResult> PodcastAsync(ProgrammeRig rig, CancellationToken? cancellationToken = null) => rig.Create<PodcastCandidateExecutor>(ProgrammeWorkflow.PodcastId)
        .HandleAsync(s_newsOmitted, new FakeWorkflowContext(rig.ShowsWindow()), cancellationToken ?? TestContext.Current.CancellationToken)
        .AsTask();

    private static EpisodeStock Stock(ProgrammeRig rig) => ActivatorUtilities.CreateInstance<EpisodeStock>(rig.Services);

    private static Task SeedAsync(ProgrammeRig rig, FeedDefinition show, params EpisodeRecord[] episodes) =>
        EpisodeStoreSeed.WriteShowAsync(rig.Host.StateRoot, show.Id, episodes);

    /// <summary>A numbered episode with a stored file of 1 MiB.</summary>
    private static async Task<EpisodeRecord> LargeAsync(ProgrammeRig rig, int number)
    {
        byte[] bytes = new byte[MiB];
        bytes[0] = (byte)number;
        string sha256 = GeneratedMp3.Sha256(bytes);
        StateRootPaths paths = new(rig.Host.StateRoot);
        Directory.CreateDirectory(paths.Episodes);
        await File.WriteAllBytesAsync(paths.EpisodeFile(sha256), bytes, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return rig.Episode(number, show: s_showA) with { RequestedAt = s_stockTime.AddDays(-1), Sha256 = sha256, Seconds = 60 };
    }

    /// <summary>Merges a feed with one episode into the store of a show.</summary>
    private static async Task MergeAsync(ProgrammeRig rig, FeedDefinition show, EpisodeRecord episode)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(FeedBodies.Podcast([episode])));
        FeedDocument document = FeedReader.Read(stream, show.Id, show.SourceName, ProgrammeRig.Now, NullLogger.Instance);
        await rig.Services.GetRequiredService<EpisodeStore>().MergeAsync(show, document, ProgrammeRig.Now, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>The path of the part file of the enclosure of an episode.</summary>
    private static string PartPath(ProgrammeRig rig, EpisodeRecord episode) =>
        new StateRootPaths(rig.Host.StateRoot).EpisodePart(GeneratedMp3.Sha256(Encoding.UTF8.GetBytes(episode.EnclosureUrl)));

    private static Task DamageAsync(ProgrammeRig rig, EpisodeRecord episode) =>
        File.WriteAllBytesAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeFile(episode.Sha256!), [1], TestContext.Current.CancellationToken);

    private static async Task DamageStoreAsync(ProgrammeRig rig)
    {
        await SeedAsync(rig, s_showA).ConfigureAwait(false);
        await File.WriteAllTextAsync(new StateRootPaths(rig.Host.StateRoot).EpisodeStore(s_showA.Id), "{", TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static Task DamageOrderAsync(StateRootPaths paths)
    {
        Directory.CreateDirectory(paths.RunningOrders);
        return File.WriteAllTextAsync(paths.RunningOrder(ProgrammeId), "{", TestContext.Current.CancellationToken);
    }

    private static FileStream Lock(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
}
