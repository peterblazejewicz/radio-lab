// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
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
/// Tests for the episode choice: an episode is eligible when its age is within the age limit, it has not aired in a scheduled
/// programme (a development run skips this check), and its file is stored or its enclosure was never requested and may be; the newest eligible
/// episode wins, by publication time, else by the time of the first read, then by episode id in ordinal order. With the podcast
/// candidate on <see cref="ProgrammeRig"/>: the fit of the episode seconds between the programme start and its hard out, before a
/// request on the feed's or the stored seconds and after the download on the measured seconds, the reuse of a stored file, the
/// episode store with no fresh episode, and a meter that is not available.
/// </summary>
public sealed class EpisodeChoiceTests : IDisposable
{
    private const string ScheduledId = "2026-12-16";
    private const string DevelopmentId = "2026-12-16.1";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string UserInfo = "guest";
    private const string ResultLinePrefix = "Podcast segment ";
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_maxItemAge = TimeSpan.FromHours(24);
    private static readonly string s_storedSha = new('a', 64);
    private static readonly string s_missingSha = new('b', 64);
    private static readonly EpisodeAiring[] s_noneAired = [];
    private static readonly FeedDefinition s_feed = new()
    {
        Id = "podcast",
        Url = new Uri("https://podcast.example/feed.xml"),
        SourceName = "Example Radio",
        Role = FeedRole.Podcast,
        MaxItemAge = s_maxItemAge,
        EnclosureHosts = ["podcast.example"],
    };

    /// <summary>A window of 10 min: with the fit allowance of 180 s it holds an episode of at most 420 s.</summary>
    private static readonly PrepareProgramme s_shortWindow = ProgrammeRig.Window() with { HardOutAt = new DateTimeOffset(2026, 12, 15, 7, 10, 0, TimeSpan.Zero) };
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-choice-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An episode that aired in a scheduled programme is passed over for an older one in a scheduled programme.</summary>
    [Fact]
    public void Choose_AiredInScheduledProgramme_PassesItOver()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("aired", s_t0.AddHours(2), s_t0.AddHours(2)), Episode("older", s_t0.AddHours(1), s_t0.AddHours(2))];
        EpisodeAiring[] aired = [new(s_feed.Id, "aired", s_t0, 0, null)];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, ScheduledId, aired, s_now, s_feed, IsStored);

        // Assert
        Assert.Equal("older", chosen?.EpisodeId);
    }

    /// <summary>
    /// An episode that failed once in a scheduled programme and has not aired, or whose id aired under another feed only, has not aired:
    /// a scheduled programme chooses it.
    /// </summary>
    /// <param name="otherFeed">Whether the log has an airing of another feed; else a failed play of this one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_FailedPlayOrAiringOfAnotherFeed_StillChoosesIt(bool otherFeed)
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("newest", s_t0.AddHours(2), s_t0.AddHours(2)), Episode("older", s_t0.AddHours(1), s_t0.AddHours(2))];
        EpisodeAiring airing = otherFeed ? new("other-feed", "newest", s_t0, 0, null) : new(s_feed.Id, "newest", null, 1, s_t0);

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, ScheduledId, [airing], s_now, s_feed, IsStored);

        // Assert
        Assert.Equal("newest", chosen?.EpisodeId);
    }

    /// <summary>
    /// A scheduled programme after a development run that aired the newest episode chooses it, and
    /// a development run chooses the newest episode although a scheduled programme aired it.
    /// </summary>
    [Fact]
    public async Task Choose_DevelopmentAiring_DoesNotCountAsync()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("newest", s_t0.AddHours(2), s_t0.AddHours(2)), Episode("older", s_t0.AddHours(1), s_t0.AddHours(2))];
        await EpisodeStoreSeed.AsRunAsync(this._stateRoot, "2026-12-15.1", s_t0, "newest");
        AsRunReader reader = new(new StateRootPaths(this._stateRoot), NullLogger<AsRunReader>.Instance);
        EpisodeAiring[] airedInScheduled = [new(s_feed.Id, "newest", s_t0, 0, null)];

        // Act
        EpisodeRecord? scheduled = EpisodeChoice.Choose(episodes, ScheduledId, AsRunReader.EpisodeAirings(reader.Records(), s_feed.Id), s_now, s_feed, IsStored);
        EpisodeRecord? development = EpisodeChoice.Choose(episodes, DevelopmentId, airedInScheduled, s_now, s_feed, IsStored);

        // Assert
        Assert.Equal("newest", scheduled?.EpisodeId);
        Assert.Equal("newest", development?.EpisodeId);
    }

    /// <summary>
    /// Of fresh episodes the newest is chosen by publication time, else by the time of the first read, then
    /// by episode id in ordinal order: "B" (first read at 08:00, no publication time) ties with "a" (published at 08:00) and wins.
    /// </summary>
    [Fact]
    public void Choose_FreshEpisodes_ChoosesTheNewest()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("older", s_t0, s_t0),
            Episode("a", s_t0.AddHours(2), s_t0.AddHours(2)),
            Episode("B", null, s_t0.AddHours(2)),
            Episode("published", s_t0.AddHours(1), s_t0.AddHours(3)),
        ];

        // Act
        EpisodeRecord? chosen = EpisodeChoice.Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);

        // Assert
        Assert.Equal("B", chosen?.EpisodeId);
    }

    /// <summary>
    /// An episode published, or with no publication time first read, more than 24 h before now is not
    /// chosen; one published exactly 24 h before now is.
    /// </summary>
    [Fact]
    public void Choose_OlderThanMaxItemAge_PassesItOver()
    {
        // Arrange
        EpisodeRecord stalePublished = Episode("stale-published", s_now.AddHours(-24).AddSeconds(-1), s_now);
        EpisodeRecord staleRead = Episode("stale-read", null, s_now.AddHours(-24).AddSeconds(-1));
        EpisodeRecord edge = Episode("edge", s_now.AddHours(-24), s_now);

        // Act
        EpisodeRecord? published = EpisodeChoice.Choose([stalePublished], ScheduledId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? read = EpisodeChoice.Choose([staleRead], DevelopmentId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? atLimit = EpisodeChoice.Choose([edge], ScheduledId, s_noneAired, s_now, s_feed, IsStored);

        // Assert
        Assert.Null(published);
        Assert.Null(read);
        Assert.Equal("edge", atLimit?.EpisodeId);
    }

    /// <summary>
    /// An episode published after its first read is aged from the first read: exactly 24 h after it the episode is chosen, one tick
    /// later it is not.
    /// </summary>
    [Fact]
    public void Choose_PublishedAfterFirstRead_IsAgedFromTheFirstRead()
    {
        // Arrange
        DateTimeOffset atLimit = s_now - s_maxItemAge;
        DateTimeOffset over = atLimit - TimeSpan.FromTicks(1);
        EpisodeRecord edge = Episode("edge", atLimit.AddHours(12), atLimit);
        EpisodeRecord stale = Episode("stale", over.AddHours(12), over);

        // Act
        EpisodeRecord? chosen = ChooseScheduled([edge]);
        EpisodeRecord? passedOver = ChooseScheduled([stale]);

        // Assert
        Assert.Equal("edge", chosen?.EpisodeId);
        Assert.Null(passedOver);
    }

    /// <summary>An episode published after its first read is ordered as of that read, so a newer episode beats it.</summary>
    [Fact]
    public void Choose_PublishedAfterFirstRead_DoesNotBeatANewerEpisode()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("future", s_t0.AddHours(24), s_t0),
            Episode("newer", s_t0.AddHours(1), s_t0.AddHours(1)),
        ];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("newer", chosen?.EpisodeId);
    }

    /// <summary>
    /// An episode whose enclosure was requested and whose file was deleted after it aired is not
    /// chosen, in a scheduled programme and in a development run, so the programme has no episode.
    /// </summary>
    [Fact]
    public void Choose_RequestedWithNoStoredFile_PassesItOverAlsoInDevelopmentRun()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("deleted", s_t0.AddHours(2), s_t0, requestedAt: s_t0, sha256: s_missingSha)];

        // Act
        EpisodeRecord? scheduled = EpisodeChoice.Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? development = EpisodeChoice.Choose(episodes, DevelopmentId, s_noneAired, s_now, s_feed, IsStored);

        // Assert
        Assert.Null(scheduled);
        Assert.Null(development);
    }

    /// <summary>A requested episode whose file is stored is chosen.</summary>
    [Fact]
    public void Choose_RequestedAndStored_ChoosesIt()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("stored", s_t0, s_t0, requestedAt: s_t0, sha256: s_storedSha)];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("stored", chosen?.EpisodeId);
    }

    /// <summary>An episode whose enclosure was never requested is chosen.</summary>
    [Fact]
    public void Choose_Unrequested_ChoosesIt()
    {
        // Arrange
        EpisodeRecord[] episodes = [Episode("fresh", s_t0, s_t0)];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("fresh", chosen?.EpisodeId);
    }

    /// <summary>
    /// A newer episode that was requested and has no stored file, with no SHA-256 or with one whose file is gone, is passed over for
    /// an older eligible one; alone it gives no choice.
    /// </summary>
    /// <param name="withSha">Whether the requested record holds a SHA-256 whose file is gone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_RequestedNotStored_PassesItOver(bool withSha)
    {
        // Arrange
        EpisodeRecord requested = Episode("requested", s_t0.AddHours(1), s_t0.AddHours(1), requestedAt: s_t0, sha256: withSha ? s_missingSha : null);
        EpisodeRecord older = Episode("older", s_t0, s_t0);

        // Act
        EpisodeRecord? chosen = ChooseScheduled([requested, older]);
        EpisodeRecord? alone = ChooseScheduled([requested]);

        // Assert
        Assert.Equal("older", chosen?.EpisodeId);
        Assert.Null(alone);
    }

    /// <summary>
    /// A newer, never requested episode whose enclosure URL is not an absolute <c>https</c> URL, carries user info, names a port other
    /// than the default or is on a host that is not an enclosure host of the feed is passed over for an older eligible one; alone it
    /// gives no choice.
    /// </summary>
    /// <param name="url">The enclosure URL of the newer episode.</param>
    [Theory]
    [InlineData("/newer.mp3")]
    [InlineData("http://podcast.example/newer.mp3")]
    [InlineData("https://" + UserInfo + "@podcast.example/newer.mp3")]
    [InlineData("https://podcast.example:8443/newer.mp3")]
    [InlineData("https://other.example/newer.mp3")]
    public void Choose_UrlMayNotBeRequested_PassesItOver(string url)
    {
        // Arrange
        EpisodeRecord newer = Episode("newer", s_t0.AddHours(1), s_t0.AddHours(1)) with { EnclosureUrl = url };
        EpisodeRecord older = Episode("older", s_t0, s_t0);

        // Act
        EpisodeRecord? chosen = ChooseScheduled([newer, older]);
        EpisodeRecord? alone = ChooseScheduled([newer]);

        // Assert
        Assert.Equal("older", chosen?.EpisodeId);
        Assert.Null(alone);
    }

    /// <summary>An episode whose file is stored is chosen although its host is no longer an enclosure host: it needs no request.</summary>
    [Fact]
    public void Choose_StoredFromAHostNoLongerConfigured_ChoosesIt()
    {
        // Arrange
        EpisodeRecord stored = Episode("stored", s_t0.AddHours(1), s_t0.AddHours(1), requestedAt: s_t0, sha256: s_storedSha) with { EnclosureUrl = "https://other.example/stored.mp3" };

        // Act
        EpisodeRecord? chosen = ChooseScheduled([stored, Episode("older", s_t0, s_t0)]);

        // Assert
        Assert.Equal("stored", chosen?.EpisodeId);
    }

    /// <summary>
    /// With the enclosure host of the newest stored episode no longer configured, the candidate downloads the older episode and is ready;
    /// the newest one gets no request and no request time.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewestOnAHostNoLongerConfigured_AirsTheOlderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord older = rig.Episode(1) with { PublishedAt = ProgrammeRig.Now.AddHours(-2) };
        EpisodeRecord newest = rig.Episode(2) with { EnclosureUrl = "https://other.example/episodes/2.mp3" };
        await rig.SeedEpisodesAsync(older, newest);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal([older.EpisodeId], Assert.Single(result.Entries).RefIds);
        Assert.Null((await rig.StoredEpisodesAsync()).Single(e => e.EpisodeId == newest.EpisodeId).RequestedAt);
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
    }

    /// <summary>The episode with the latest publication time is chosen, whatever the order of the store.</summary>
    [Fact]
    public void Choose_SeveralPublished_ChoosesTheNewest()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("middle", s_t0.AddHours(1), s_t0.AddHours(2)),
            Episode("newest", s_t0.AddHours(2), s_t0.AddHours(2)),
            Episode("oldest", s_t0, s_t0.AddHours(2)),
        ];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("newest", chosen?.EpisodeId);
    }

    /// <summary>
    /// An episode with no publication time is ordered by the time of its first read: read at 08:00 it beats one published at 07:00
    /// and read at 09:00.
    /// </summary>
    [Fact]
    public void Choose_NoPublicationTime_OrdersByFirstRead()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("published", s_t0.AddHours(1), s_t0.AddHours(3)),
            Episode("unpublished", null, s_t0.AddHours(2)),
        ];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("unpublished", chosen?.EpisodeId);
    }

    /// <summary>Equal times are decided by episode id in ordinal order, so an upper-case id goes before a lower-case one.</summary>
    [Fact]
    public void Choose_EqualTimes_OrdersByEpisodeIdOrdinal()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("a", s_t0, s_t0),
            Episode("C", s_t0, s_t0),
            Episode("B", s_t0, s_t0),
        ];

        // Act
        EpisodeRecord? chosen = ChooseScheduled(episodes);

        // Assert
        Assert.Equal("B", chosen?.EpisodeId);
    }

    /// <summary>
    /// The feed seconds decide the fit before a request: 421 s over the 420 s that the window holds gives <c>omitted</c>,
    /// <c>episode_too_long</c> with 0 requests to the enclosure host; 420 s, an equal sum, fits and the episode is downloaded.
    /// </summary>
    /// <param name="feedSeconds">The feed seconds of the episode.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="reason">The expected reason.</param>
    /// <param name="requests">The expected requests to the enclosure host, robots.txt included.</param>
    [Theory]
    [InlineData(421, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong, 0)]
    [InlineData(420, SegmentStatus.Ready, null, 2)]
    public async Task HandleAsync_FeedSecondsAgainstHardOut_FitUpToAnEqualSumAsync(int feedSeconds, SegmentStatus status, SegmentReason? reason, int requests)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1, feedSeconds: feedSeconds));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((status, reason), (result.Status, result.Reason));
        Assert.Equal(requests, rig.Enclosures.Requests.Count);
    }

    /// <summary>
    /// An episode with no feed seconds is downloaded and the fit is checked on the measured seconds: 420.5 s gives <c>omitted</c>,
    /// <c>episode_too_long</c>, 420 s gives <c>ready</c>; each after one enclosure request and one meter call.
    /// </summary>
    /// <param name="measured">The measured seconds.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="reason">The expected reason.</param>
    [Theory]
    [InlineData(420.5, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong)]
    [InlineData(420.0, SegmentStatus.Ready, null)]
    public async Task HandleAsync_NoFeedSeconds_ChecksTheFitOnTheMeasuredSecondsAsync(double measured, SegmentStatus status, SegmentReason? reason)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1, feedSeconds: null);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        rig.Meter.Script(PartName(episode.EnclosureUrl), measured);

        // Act
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((status, reason), (result.Status, result.Reason));
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Single(rig.Meter.Calls);
    }

    /// <summary>
    /// The measured seconds replace fitting feed seconds of 60 s: 421 s gives <c>omitted</c>, <c>episode_too_long</c>, 419.5 s gives
    /// <c>ready</c> with an entry of 419.5 s; in both the file is kept under its SHA-256 and the record holds the SHA-256 and the
    /// measured seconds.
    /// </summary>
    /// <param name="measured">The measured seconds.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="reason">The expected reason.</param>
    [Theory]
    [InlineData(421.0, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong)]
    [InlineData(419.5, SegmentStatus.Ready, null)]
    public async Task HandleAsync_MeasuredSecondsUnlikeFeedSeconds_ReplaceThemAsync(double measured, SegmentStatus status, SegmentReason? reason)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1, feedSeconds: 60);
        await rig.SeedEpisodesAsync(episode);
        byte[] served = GeneratedMp3.Build(25);
        string sha256 = GeneratedMp3.Sha256(served);
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(served));
        rig.Meter.Script(PartName(episode.EnclosureUrl), measured);

        // Act
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((status, reason), (result.Status, result.Reason));
        Assert.Equal(status == SegmentStatus.Ready ? [measured] : [], result.Entries.Select(e => e.Seconds));
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", sha256 + ".mp3")));
        EpisodeRecord stored = Assert.Single(await rig.StoredEpisodesAsync());
        Assert.Equal((sha256, measured), (stored.Sha256, stored.Seconds));
    }

    /// <summary>
    /// A second run of the same scheduled programme chooses the same episode and reuses the file of the first run: both are ready
    /// with the same audio key, and there was one enclosure request and one meter call in all.
    /// </summary>
    [Fact]
    public async Task HandleAsync_RestartRunOfSameProgramme_ReusesTheStoredFileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        SegmentResult first = await rig.CandidateAsync(ProgrammeRig.Window());

        // Act
        SegmentResult restart = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, SegmentStatus.Ready), (first.Status, restart.Status));
        Assert.Equal(Assert.Single(first.Entries).AudioKey, Assert.Single(restart.Entries).AudioKey);
        Assert.Single(rig.Enclosures.RequestsTo(EnclosurePath));
        Assert.Single(rig.Meter.Calls);
    }

    /// <summary>
    /// An empty episode store, a store whose one episode was published more than the podcast feed's 6 h before now, and an unreadable
    /// store each give <c>omitted</c>, <c>no_episode</c> with no request; one result line.
    /// </summary>
    /// <param name="store">The kind of store.</param>
    [Theory]
    [InlineData("empty")]
    [InlineData("stale")]
    [InlineData("unreadable")]
    public async Task HandleAsync_NoFreshEpisode_IsOmittedNoEpisodeAsync(string store)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));
        switch (store)
        {
            case "empty":
                await rig.SeedEpisodesAsync();
                break;
            case "stale":
                await rig.SeedEpisodesAsync(rig.Episode(1) with { PublishedAt = ProgrammeRig.Now.AddHours(-6).AddSeconds(-1) });
                break;
            default:
                string file = Path.Combine(rig.Host.StateRoot, "source", EpisodeStoreSeed.FeedId, "episodes.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, "{\"episodes\":[{", TestContext.Current.CancellationToken);
                break;
        }

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Equal(["Podcast segment Omitted (NoEpisode)."], ResultLines(rig));
    }

    /// <summary>
    /// A meter that is not available gives <c>omitted</c>, <c>episode_unreadable</c> before any request: 0 requests to the enclosure
    /// host, no request time in the record and no meter call.
    /// </summary>
    [Fact]
    public async Task HandleAsync_MeterUnavailable_IsOmittedEpisodeUnreadableWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(meter: new FakeEpisodeMeter(isAvailable: false));
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(EnclosurePath, ClipAnswer.Bytes(GeneratedMp3.Build(25)));

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.EpisodeUnreadable), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        Assert.Empty(rig.Meter.Calls);
    }

    /// <summary>
    /// A stored file is ready although the meter is not available: the stored file is checked before the meter, so there is no
    /// request and no meter call.
    /// </summary>
    [Fact]
    public async Task HandleAsync_StoredFileAndMeterUnavailable_IsReadyWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(meter: new FakeEpisodeMeter(isAvailable: false));
        EpisodeRecord episode = rig.Episode(1, storedFrames: 25);
        await rig.SeedEpisodesAsync(episode);

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Ready, episode.Sha256), (result.Status, Assert.Single(result.Entries).AudioKey));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Empty(rig.Meter.Calls);
    }

    /// <summary>
    /// A stored file whose measured 421 s do not fit the 420 s of the window gives <c>omitted</c>, <c>episode_too_long</c> with 0
    /// requests to the enclosure host, although its feed seconds of 60 s fit; the file stays.
    /// </summary>
    [Fact]
    public async Task HandleAsync_StoredFileTooLongOnMeasuredSeconds_IsOmittedWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1, storedFrames: 25, feedSeconds: 60) with { Seconds = 421 };
        await rig.SeedEpisodesAsync(episode);

        // Act
        SegmentResult result = await rig.CandidateAsync(s_shortWindow);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.EpisodeTooLong), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", episode.Sha256 + ".mp3")));
    }

    private static bool IsStored(string sha256) => sha256 == s_storedSha;

    private static EpisodeRecord? ChooseScheduled(IEnumerable<EpisodeRecord> episodes) =>
        EpisodeChoice.Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);

    /// <summary>The part file name of an enclosure: the lower-case hexadecimal SHA-256 of its URL with <c>.part</c>.</summary>
    private static string PartName(string enclosureUrl) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))) + ".part";

    private static List<string> ResultLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(ResultLinePrefix, StringComparison.Ordinal))];

    private static EpisodeRecord Episode(string id, DateTimeOffset? publishedAt, DateTimeOffset fetchedAt, DateTimeOffset? requestedAt = null, string? sha256 = null) =>
        new(id, "Example Show", "Placeholder episode", "https://podcast.example/" + id + ".mp3", 60, publishedAt, fetchedAt, "Example credit line", "https://publisher.example/show", new DateOnly(2000, 1, 1), requestedAt, sha256);
}
