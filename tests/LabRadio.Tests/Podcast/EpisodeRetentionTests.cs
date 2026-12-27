// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the retention of episode files: the file that stays is that of the newest episode whose file is stored and that has not
/// aired in a scheduled programme; every other file that a record names goes. At start-up a file that no record names goes as well.
/// </summary>
public sealed class EpisodeRetentionTests : IDisposable
{
    private const string FeedId = "radio-podcast-en";
    private const int Frames = 4;
    private const string EnclosurePath1 = "/episodes/1.mp3";
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_enclosure1 = new("https://podcast.example/episodes/1.mp3");
    private static readonly Uri s_enclosure2 = new("https://podcast.example/episodes/2.mp3");

    /// <summary>A window that holds 10 s after the fit allowance of 180 s: the meter's default 60 s and feed seconds of 60 s do not fit.</summary>
    private static readonly PrepareProgramme s_shortWindow = ProgrammeRig.Window() with { HardOutAt = new DateTimeOffset(2026, 12, 15, 7, 3, 10, TimeSpan.Zero) };
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-retention-").FullName;
    private readonly StateRootPaths _paths;
    private readonly EpisodeStore _store;
    private readonly AsRunReader _asRun;

    /// <summary>Initializes a new instance of the <see cref="EpisodeRetentionTests"/> class.</summary>
    public EpisodeRetentionTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        this._store = new EpisodeStore(this._paths, NullLogger<EpisodeStore>.Instance);
        this._asRun = new AsRunReader(this._paths, NullLogger<AsRunReader>.Instance);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._store.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>The file of an episode that ended <c>played</c> in a scheduled programme is deleted.</summary>
    [Fact]
    public async Task SweepAsync_AiredInScheduledProgramme_DeletesTheFileAsync()
    {
        // Arrange
        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, episode);
        await EpisodeStoreSeed.AsRunAsync(this._stateRoot, "2026-12-15", s_t0, "https://podcast.example/episodes/1");

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(this._paths.EpisodeFile(episode.Sha256!)));
    }

    /// <summary>The file of an episode that a development run played is kept.</summary>
    [Fact]
    public async Task SweepAsync_PlayedInDevelopmentRun_KeepsTheFileAsync()
    {
        // Arrange
        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, episode);
        await EpisodeStoreSeed.AsRunAsync(this._stateRoot, "2026-12-15.1", s_t0, "https://podcast.example/episodes/1");

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(this._paths.EpisodeFile(episode.Sha256!)));
    }

    /// <summary>
    /// The file of an episode that failed once in a scheduled programme and has not aired, or whose id aired under another feed only, is
    /// kept at a candidate start and at start-up.
    /// </summary>
    /// <param name="otherFeed">Whether the log has an airing of another feed; else a failed play of this one.</param>
    /// <param name="startup">Whether the sweep is the start-up sweep.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Sweep_FailedPlayOrAiringOfAnotherFeed_KeepsTheFileAsync(bool otherFeed, bool startup)
    {
        // Arrange
        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, episode);
        await EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, "2026-12-15", s_t0, otherFeed ? "other-feed" : FeedId, episode.EpisodeId, otherFeed ? AsRunOutcome.Played : AsRunOutcome.Failed);
        IReadOnlyList<EpisodeAiring> airings = AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId);

        // Act
        if (startup)
        {
            await EpisodeRetention.SweepAtStartupAsync(this._store, FeedId, airings, TestContext.Current.CancellationToken);
        }
        else
        {
            await EpisodeRetention.SweepAsync(this._store, FeedId, airings, TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.Single(airings);
        Assert.True(File.Exists(this._paths.EpisodeFile(episode.Sha256!)));
    }

    /// <summary>
    /// The file of the newest episode is kept when it has not aired; an older record with no
    /// file does not change that.
    /// </summary>
    [Fact]
    public async Task SweepAsync_NotAiredAndNotSuperseded_KeepsTheFileAsync()
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0) with { RequestedAt = s_t0 };
        EpisodeRecord newest = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1), storedFrames: Frames);
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, newest);

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(this._paths.EpisodeFile(newest.Sha256!)));
    }

    /// <summary>The file of an episode that has not aired is deleted when a newer record has its file stored; the newer file stays.</summary>
    [Fact]
    public async Task SweepAsync_SupersededAndNotAired_DeletesTheFileAsync()
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        EpisodeRecord newer = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1), storedFrames: Frames, tag: "newer");
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, newer);

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(this._paths.EpisodeFile(older.Sha256!)));
        Assert.True(File.Exists(this._paths.EpisodeFile(newer.Sha256!)));
    }

    /// <summary>
    /// A newer record with no file, requested with its download spent or never requested, does not supersede an older stored file
    /// that has not aired: the file stays.
    /// </summary>
    /// <param name="requested">Whether the newer record was requested.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SweepAsync_NewerRecordHasNoFile_KeepsTheOlderFileAsync(bool requested)
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        EpisodeRecord newer = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1)) with { RequestedAt = requested ? s_t0.AddHours(1) : null };
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, newer);

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(this._paths.EpisodeFile(older.Sha256!)));
    }

    /// <summary>At start-up a spent newer record does not supersede an older stored file that has not aired: the file stays.</summary>
    [Fact]
    public async Task SweepAtStartupAsync_NewerRecordSpent_KeepsTheOlderFileAsync()
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        EpisodeRecord spent = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1)) with { RequestedAt = s_t0.AddHours(1) };
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, spent);

        // Act
        await EpisodeRetention.SweepAtStartupAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(this._paths.EpisodeFile(older.Sha256!)));
    }

    /// <summary>
    /// A newer stored record that aired in a scheduled programme does not supersede an older stored file that has not aired: at a
    /// candidate start and at start-up the aired file goes and the older file stays.
    /// </summary>
    /// <param name="startup">Whether the sweep is the start-up sweep.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sweep_NewerStoredRecordAired_KeepsTheOlderFileAsync(bool startup)
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        EpisodeRecord aired = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1), storedFrames: Frames, tag: "aired");
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, aired);
        await EpisodeStoreSeed.AsRunAsync(this._stateRoot, "2026-12-15", s_t0, aired.EpisodeId);

        // Act
        if (startup)
        {
            await EpisodeRetention.SweepAtStartupAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);
        }
        else
        {
            await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.True(File.Exists(this._paths.EpisodeFile(older.Sha256!)));
        Assert.False(File.Exists(this._paths.EpisodeFile(aired.Sha256!)));
    }

    /// <summary>
    /// With the newest stored record aired in a scheduled programme, the candidate keeps the older stored file through its sweep and
    /// chooses it: ready with its SHA-256 and 0 enclosure requests.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestStoredAired_ChoosesTheOlderStoredFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord older = rig.Episode(1, storedFrames: Frames);
        EpisodeRecord aired = rig.Episode(2, storedFrames: Frames, tag: "aired") with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30) };
        await rig.SeedEpisodesAsync(older, aired);
        await EpisodeStoreSeed.AsRunAsync(rig.Host.StateRoot, "2026-12-14", ProgrammeRig.Now.AddDays(-1), aired.EpisodeId);

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, older.Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// With the newest record spent, the candidate keeps the older stored file through its sweep and chooses it: ready with its
    /// SHA-256 and 0 enclosure requests.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestSpent_ChoosesTheOlderStoredFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord older = rig.Episode(1, storedFrames: Frames);
        EpisodeRecord spent = rig.Episode(2) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30), RequestedAt = ProgrammeRig.Now.AddMinutes(-30) };
        await rig.SeedEpisodesAsync(older, spent);

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, older.Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Empty(rig.Enclosures.Requests);
    }

    /// <summary>
    /// A downloaded file kept after <c>episode_too_long</c> stays at the next candidate start when a newer record with no file has
    /// arrived; that newer episode is too long on its feed seconds and gets no request.
    /// </summary>
    [Fact]
    public async Task HandleAsync_TooLongFileAndNewerRecordWithNoFile_KeepsTheFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, feedSeconds: null));
        rig.Enclosures.Script(EnclosurePath1, ClipAnswer.Bytes(GeneratedMp3.Build(Frames)));
        SegmentResult first = await rig.CandidateAsync(s_shortWindow);
        EpisodeRecord tooLong = Assert.Single(await rig.StoredEpisodesAsync());
        await rig.SeedEpisodesAsync(tooLong, rig.Episode(2) with { PublishedAt = ProgrammeRig.Now.AddMinutes(-30) });

        // Act
        SegmentResult next = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((SegmentReason?)SegmentReason.EpisodeTooLong, first.Reason);
        Assert.Equal((SegmentReason?)SegmentReason.EpisodeTooLong, next.Reason);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", tooLong.Sha256 + ".mp3")));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath1));
        Assert.Empty(rig.Enclosures.RequestsTo("/episodes/2.mp3"));
    }

    /// <summary>At a candidate start a file that no record names is kept: a download of the same process may not have written its record yet.</summary>
    [Fact]
    public async Task SweepAsync_FileNoRecordNames_KeepsItAsync()
    {
        // Arrange
        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames);
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, episode);
        string unnamed = await this.WriteUnnamedFileAsync();

        // Act
        await EpisodeRetention.SweepAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(unnamed));
        Assert.True(File.Exists(this._paths.EpisodeFile(episode.Sha256!)));
    }

    /// <summary>
    /// At start-up a file that no record names is deleted, as is the file of a superseded episode; the file of the newest episode that
    /// has not aired is kept.
    /// </summary>
    [Fact]
    public async Task SweepAtStartupAsync_FileNoRecordNames_DeletesItAndKeepsTheNewestAsync()
    {
        // Arrange
        EpisodeRecord older = EpisodeStoreSeed.Episode(this._stateRoot, 1, s_enclosure1, s_t0, storedFrames: Frames, tag: "older");
        EpisodeRecord newest = EpisodeStoreSeed.Episode(this._stateRoot, 2, s_enclosure2, s_t0.AddHours(1), storedFrames: Frames, tag: "newest");
        await EpisodeStoreSeed.WriteAsync(this._stateRoot, older, newest);
        string unnamed = await this.WriteUnnamedFileAsync();

        // Act
        await EpisodeRetention.SweepAtStartupAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(unnamed));
        Assert.False(File.Exists(this._paths.EpisodeFile(older.Sha256!)));
        Assert.True(File.Exists(this._paths.EpisodeFile(newest.Sha256!)));
    }

    /// <summary>At start-up an unreadable store deletes nothing: which files its records name is unknown.</summary>
    [Fact]
    public async Task SweepAtStartupAsync_UnreadableStore_DeletesNothingAsync()
    {
        // Arrange
        string store = this._paths.EpisodeStore(FeedId);
        Directory.CreateDirectory(Path.GetDirectoryName(store)!);
        await File.WriteAllTextAsync(store, "{", TestContext.Current.CancellationToken);
        string unnamed = await this.WriteUnnamedFileAsync();

        // Act
        await EpisodeRetention.SweepAtStartupAsync(this._store, FeedId, AsRunReader.EpisodeAirings(this._asRun.Records(), FeedId), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(unnamed));
    }

    /// <summary>Writes an episode file that no record names, as a download leaves it when its record write fails.</summary>
    private async Task<string> WriteUnnamedFileAsync()
    {
        byte[] bytes = GeneratedMp3.Build(Frames, "unnamed");
        string path = this._paths.EpisodeFile(GeneratedMp3.Sha256(bytes));
        Directory.CreateDirectory(this._paths.Episodes);
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return path;
    }
}
