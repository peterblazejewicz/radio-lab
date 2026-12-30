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
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the episode choice: an episode is eligible when its age is within the age limit, it has not aired in a scheduled
/// programme (a development run skips this check), and its file is stored or its enclosure was never requested and may be; the newest eligible
/// episode wins, by publication time, else by the time of the first read, then by episode id in ordinal order. Over several shows:
/// the turn of the lasting shows, the dated shows after them, a named show, and the reason for each show passed over. With the podcast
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
    private const string NoEpisode = "no_episode";
    private const string NotPlayed = "not_played";
    private const string TooLong = "too_long";
    private const string TooLarge = "too_large";
    private const string StoreUnreadable = "store_unreadable";
    private const long MaxBytes = 1000;
    private static readonly TimeSpan s_fitAllowance = TimeSpan.FromMinutes(3);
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
        Kind = ShowKind.Dated,
        MaxItemAge = s_maxItemAge,
        EnclosureHosts = ["podcast.example"],
    };

    private static readonly FeedDefinition s_showA = Lasting("show-a");
    private static readonly FeedDefinition s_showB = Lasting("show-b");
    private static readonly FeedDefinition s_showC = Lasting("show-c");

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
        EpisodeRecord? chosen = Choose(episodes, ScheduledId, aired, s_now, s_feed, IsStored);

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
        EpisodeRecord? chosen = Choose(episodes, ScheduledId, [airing], s_now, s_feed, IsStored);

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
        EpisodeRecord? scheduled = Choose(episodes, ScheduledId, AsRunReader.EpisodeAirings(reader.Records(), s_feed.Id), s_now, s_feed, IsStored);
        EpisodeRecord? development = Choose(episodes, DevelopmentId, airedInScheduled, s_now, s_feed, IsStored);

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
        EpisodeRecord? chosen = Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);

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
        EpisodeRecord? published = Choose([stalePublished], ScheduledId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? read = Choose([staleRead], DevelopmentId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? atLimit = Choose([edge], ScheduledId, s_noneAired, s_now, s_feed, IsStored);

        // Assert
        Assert.Null(published);
        Assert.Null(read);
        Assert.Equal("edge", atLimit?.EpisodeId);
    }

    /// <summary>An episode of any age of a show with no age limit is chosen.</summary>
    [Fact]
    public void Choose_ShowWithNoAgeLimit_TakesAnOldEpisode()
    {
        // Arrange
        FeedDefinition lasting = s_feed with { Kind = ShowKind.Lasting, MaxItemAge = null };
        EpisodeRecord old = Episode("old", s_now.AddYears(-8), s_now);

        // Act
        EpisodeRecord? chosen = Choose([old], ScheduledId, s_noneAired, s_now, lasting, IsStored);

        // Assert
        Assert.Equal("old", chosen?.EpisodeId);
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
        EpisodeRecord? scheduled = Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);
        EpisodeRecord? development = Choose(episodes, DevelopmentId, s_noneAired, s_now, s_feed, IsStored);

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
    /// <c>no_episode</c>, because the episode was not tried, with 0 requests to the enclosure host; 420 s, an equal sum, fits and the episode is downloaded.
    /// </summary>
    /// <param name="feedSeconds">The feed seconds of the episode.</param>
    /// <param name="status">The expected status.</param>
    /// <param name="reason">The expected reason.</param>
    /// <param name="requests">The expected requests to the enclosure host, robots.txt included.</param>
    [Theory]
    [InlineData(421, SegmentStatus.Omitted, SegmentReason.NoEpisode, 0)]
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
    /// A stored file whose measured 421 s do not fit the 420 s of the window gives <c>omitted</c>, <c>no_episode</c> with 0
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
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "episodes", episode.Sha256 + ".mp3")));
    }

    /// <summary>Three lasting shows with a new episode every day play in turn over six days: each twice, none on two days in a row.</summary>
    [Fact]
    public void Choose_ThreeShowsOverSixDays_EachPlaysTwiceAndNeverTwoDaysInARow()
    {
        // Arrange
        ShowEpisodes[] shows = [.. new[] { s_showA, s_showB, s_showC }.Select(show => new ShowEpisodes(show, [.. Enumerable.Range(1, 6).Select(day => Episode("day-" + day, s_t0.AddDays(day), s_t0.AddDays(day)))]))];
        List<EpisodeAiring> airings = [];

        // Act
        for (int day = 0; day < 6; day++)
        {
            EpisodeCandidate chosen = ChooseFrom(shows, airings).Candidates[0];
            airings.Add(new EpisodeAiring(chosen.Show.Id, chosen.Episode.EpisodeId, s_t0.AddDays(day), 0, null));
        }

        // Assert
        Assert.Equal(
            ["show-a/day-6", "show-b/day-6", "show-c/day-6", "show-a/day-5", "show-b/day-5", "show-c/day-5"],
            airings.Select(a => a.FeedId + "/" + a.EpisodeId));
    }

    /// <summary>A show that never aired comes before one that aired, whatever the order of the feed list.</summary>
    [Fact]
    public void Choose_ShowThatNeverAired_ComesFirst()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), One(s_showB)];
        EpisodeAiring[] airings = [new(s_showA.Id, "earlier", s_t0.AddYears(-1), 0, null)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-b/one", "show-a/one"], Names(candidates));
    }

    /// <summary>Shows with the same last airing, or with none, go by the order of the feed list.</summary>
    /// <param name="aired">Whether both shows aired at the same time; else neither did.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_EqualTurns_GoByListOrder(bool aired)
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showC), One(s_showA), One(s_showB)];
        EpisodeAiring[] airings = aired ? [.. shows.Reverse().Select(s => new EpisodeAiring(s.Show.Id, "earlier", s_t0, 0, null))] : [];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-c/one", "show-a/one", "show-b/one"], Names(candidates));
    }

    /// <summary>
    /// The show whose turn it is has no episode: the next one plays. The day after, with an episode, the show that was passed over is
    /// still first.
    /// </summary>
    [Fact]
    public void Choose_ShowWithoutAnEpisode_IsPassedOverAndKeepsItsTurn()
    {
        // Arrange
        EpisodeAiring[] before = [new(s_showA.Id, "earlier", s_t0.AddDays(-3), 0, null), new(s_showB.Id, "earlier", s_t0.AddDays(-2), 0, null)];
        EpisodeAiring[] after = [.. before, new(s_showB.Id, "one", s_t0, 0, null)];
        ShowEpisodes showB = new(s_showB, [Episode("one", s_t0, s_t0), Episode("two", s_t0.AddDays(-1), s_t0)]);

        // Act
        (IReadOnlyList<EpisodeCandidate> today, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, []), showB], before);
        (IReadOnlyList<EpisodeCandidate> tomorrow, _) = ChooseFrom([One(s_showA), showB], after);

        // Assert
        Assert.Equal("show-b/one", Names(today)[0]);
        Assert.Equal([(s_showA.Id, NoEpisode)], passedOver);
        Assert.Equal(["show-a/one", "show-b/two"], Names(tomorrow));
    }

    /// <summary>
    /// The plays of development runs, one that played and two that failed, change no turn and do not count against the episode: the show
    /// that aired longest ago in a scheduled programme is first, with that episode.
    /// </summary>
    [Fact]
    public async Task Choose_PlaysOfDevelopmentRuns_ChangeNoTurnAsync()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), One(s_showB)];
        await this.LogAsync("2026-12-13", s_showB, "earlier", dayOffset: -2);
        await this.LogAsync("2026-12-12", s_showA, "earlier", dayOffset: -3);
        await this.LogAsync("2026-12-14.1", s_showA, "one", dayOffset: -1);
        await this.LogAsync("2026-12-14.2", s_showA, "one", dayOffset: -1, AsRunOutcome.Failed);
        await this.LogAsync("2026-12-14.3", s_showA, "one", dayOffset: -1, AsRunOutcome.Failed);

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = this.ChooseFromLog(shows);

        // Assert
        Assert.Equal(["show-a/one", "show-b/one"], Names(candidates));
    }

    /// <summary>With no episode of a lasting show the dated show plays.</summary>
    [Fact]
    public void Choose_NoLastingShowCanPlay_TakesTheDatedShow()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_feed), new(s_showA, []), new(s_showB, [])];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows);

        // Assert
        Assert.Equal(["podcast/one"], Names(candidates));
        Assert.Equal([(s_showA.Id, NoEpisode), (s_showB.Id, NoEpisode)], passedOver);
    }

    /// <summary>
    /// The dated shows come after every lasting show, in list order and not by their airings, although they never aired or stand first in
    /// the list.
    /// </summary>
    [Fact]
    public void Choose_LastingShowCanPlay_PutsTheDatedShowsLast()
    {
        // Arrange
        FeedDefinition secondDated = s_feed with { Id = "second-dated" };
        ShowEpisodes[] shows = [One(s_feed), One(s_showA), One(secondDated)];
        EpisodeAiring[] airings = [new(s_showA.Id, "earlier", s_t0, 0, null), new(s_feed.Id, "earlier", s_t0, 0, null)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-a/one", "podcast/one", "second-dated/one"], Names(candidates));
    }

    /// <summary>A failed play in a scheduled programme uses the turn of its show; the episode itself can still be chosen.</summary>
    [Fact]
    public void Choose_FailedPlay_UsesTheTurnOfItsShow()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), One(s_showB)];
        EpisodeAiring[] airings =
        [
            new(s_showA.Id, "earlier", s_t0.AddDays(-3), 0, null),
            new(s_showB.Id, "earlier", s_t0.AddDays(-2), 0, null),
            new(s_showA.Id, "one", null, 1, s_t0.AddDays(-1)),
        ];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-b/one", "show-a/one"], Names(candidates));
    }

    /// <summary>
    /// An episode whose play failed in two scheduled programmes is passed over for an older one, also in a development run that names its
    /// show; a show with no other episode has none.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="named">The show that the run names; null for none.</param>
    [Theory]
    [InlineData(ScheduledId, null)]
    [InlineData(DevelopmentId, null)]
    [InlineData(DevelopmentId, "show-a")]
    public void Choose_FailedInTwoScheduledProgrammes_PassesItOver(string programmeId, string? named)
    {
        // Arrange
        EpisodeRecord failed = Episode("failed", s_t0.AddHours(1), s_t0.AddHours(1), requestedAt: s_t0, sha256: s_storedSha);
        EpisodeAiring[] airings = [new(s_showA.Id, failed.EpisodeId, null, 2, s_t0)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([new(s_showA, [failed, Episode("older", s_t0, s_t0)])], airings, programmeId, named);
        (IReadOnlyList<EpisodeCandidate> none, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [failed])], airings, programmeId, named);

        // Assert
        Assert.Equal(["show-a/older"], Names(candidates));
        Assert.Empty(none);
        Assert.Equal([(s_showA.Id, NoEpisode)], passedOver);
    }

    /// <summary>
    /// A lasting show with no played episode in the log is passed over; after a development run played one, the show takes its turn, which
    /// is the first, because it never aired.
    /// </summary>
    [Fact]
    public async Task Choose_LastingShowWithNoPlayedEpisode_WaitsForADevelopmentRunAsync()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), One(s_showB)];
        await this.LogAsync("2026-12-13", s_showA, "earlier", dayOffset: -2);

        // Act
        (IReadOnlyList<EpisodeCandidate> before, IReadOnlyList<(string FeedId, string Reason)> passedOver) = this.ChooseFromLog(shows);
        await this.LogAsync("2026-12-14.1", s_showB, "one", dayOffset: -1);
        (IReadOnlyList<EpisodeCandidate> after, IReadOnlyList<(string FeedId, string Reason)> noneLeft) = this.ChooseFromLog(shows);

        // Assert
        Assert.Equal(["show-a/one"], Names(before));
        Assert.Equal([(s_showB.Id, NotPlayed)], passedOver);
        Assert.Equal(["show-b/one", "show-a/one"], Names(after));
        Assert.Empty(noneLeft);
    }

    /// <summary>A dated show with no played episode in the log may play.</summary>
    [Fact]
    public void Choose_DatedShowWithNoPlayedEpisode_TakesIt()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_feed)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, played: new HashSet<string>());

        // Assert
        Assert.Equal(["podcast/one"], Names(candidates));
    }

    /// <summary>
    /// A development run that names a lasting show considers no other show, plays it with no played episode in the log, and takes its
    /// newest episode although it aired; a development run with no name leaves such a show out.
    /// </summary>
    [Fact]
    public void Choose_NamedShow_IsTheOnlyOneAndNeedsNoPlayedEpisode()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), new(s_showB, [Episode("aired", s_t0.AddHours(1), s_t0.AddHours(1)), Episode("older", s_t0, s_t0)]), One(s_feed)];
        EpisodeAiring[] airings = [new(s_showB.Id, "aired", s_t0, 0, null)];

        // Act
        (IReadOnlyList<EpisodeCandidate> named, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows, airings, DevelopmentId, s_showB.Id, played: new HashSet<string>());
        (IReadOnlyList<EpisodeCandidate> unnamed, IReadOnlyList<(string FeedId, string Reason)> leftOut) = ChooseFrom(shows, airings, DevelopmentId, played: new HashSet<string>());

        // Assert
        Assert.Equal(["show-b/aired", "show-b/older"], Names(named));
        Assert.Empty(passedOver);
        Assert.Equal(["podcast/one"], Names(unnamed));
        Assert.Equal([(s_showA.Id, NotPlayed), (s_showB.Id, NotPlayed)], leftOut);
    }

    /// <summary>
    /// An episode one second longer than the time from the start to the hard out less the allowance, by the feed or by the measured
    /// seconds of its stored file, is passed over for the next one; an episode of exactly that time, and one with no length, may play.
    /// </summary>
    /// <param name="stored">Whether the newest episode is stored; its feed seconds then fit.</param>
    [Theory]
    [Skill("choose_episode", typeof(EpisodeChoice))]
    [InlineData(false)]
    [InlineData(true)]
    public void Choose_TooLongEpisode_TakesTheNext(bool stored)
    {
        // Arrange
        EpisodeRecord tooLong = stored
            ? Episode("long", s_t0.AddHours(3), s_t0.AddHours(3), requestedAt: s_t0, sha256: s_storedSha) with { Seconds = 421 }
            : Episode("long", s_t0.AddHours(3), s_t0.AddHours(3)) with { FeedSeconds = 421 };
        EpisodeRecord exact = Episode("exact", s_t0.AddHours(2), s_t0.AddHours(2)) with { FeedSeconds = 420 };
        EpisodeRecord unknown = Episode("unknown", s_t0.AddHours(1), s_t0.AddHours(1)) with { FeedSeconds = null };

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [unknown, tooLong, exact])], hardOut: s_shortWindow.HardOutAt);

        // Assert
        Assert.Equal(["show-a/exact", "show-a/unknown"], Names(candidates));
        Assert.Empty(passedOver);
    }

    /// <summary>
    /// An episode whose stated size is one byte over the limit is passed over for the next one; a stated size at the limit, no stated
    /// size, and a stored file whatever its stated size may play.
    /// </summary>
    [Fact]
    public void Choose_StatedSizeOverTheLimit_TakesTheNext()
    {
        // Arrange
        EpisodeRecord[] episodes =
        [
            Episode("over", s_t0.AddHours(4), s_t0.AddHours(4)) with { FeedBytes = 1001 },
            Episode("stored", s_t0.AddHours(3), s_t0.AddHours(3), requestedAt: s_t0, sha256: s_storedSha) with { FeedBytes = 1001 },
            Episode("at-limit", s_t0.AddHours(2), s_t0.AddHours(2)) with { FeedBytes = 1000 },
            Episode("not-stated", s_t0.AddHours(1), s_t0.AddHours(1)),
        ];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([new(s_showA, episodes)]);

        // Assert
        Assert.Equal(["show-a/stored", "show-a/at-limit", "show-a/not-stated"], Names(candidates));
        Assert.Equal([true, false, false], candidates.Select(c => c.IsStored));
    }

    /// <summary>Two shows whose feeds use the same episode id: the airing of the one leaves the other not aired.</summary>
    [Fact]
    public void Choose_EqualEpisodeIdsOfTwoFeeds_AiringCountsForItsOwnFeed()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showA), One(s_showB)];
        EpisodeAiring[] airings = [new(s_showA.Id, "one", s_t0, 0, null)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-b/one"], Names(candidates));
        Assert.Equal([(s_showA.Id, NoEpisode)], passedOver);
    }

    /// <summary>The store of one show cannot be read: this show is passed over and the others play.</summary>
    [Fact]
    public void Choose_UnreadableStoreOfOneShow_TheOthersPlay()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, null), One(s_showB)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows);

        // Assert
        Assert.Equal(["show-b/one"], Names(candidates));
        Assert.Equal([(s_showA.Id, StoreUnreadable)], passedOver);
    }

    /// <summary>
    /// A show whose only episodes do not fit, are too large or cannot be played gives one reason: that of the newest episode that only its
    /// length or its size keeps off the air, else that it has no episode.
    /// </summary>
    /// <param name="newestSeconds">The feed seconds of the newest episode.</param>
    /// <param name="newestBytes">The stated size of the newest episode.</param>
    /// <param name="olderSeconds">The feed seconds of the older episode.</param>
    /// <param name="requested">Whether both episodes were requested and lost.</param>
    /// <param name="reason">The expected reason.</param>
    [Theory]
    [InlineData(421, 10, 60, false, TooLong)]
    [InlineData(60, 1001, 421, false, TooLarge)]
    [InlineData(421, 1001, 60, true, NoEpisode)]
    public void Choose_NoEpisodeThatMayPlay_GivesTheReasonOfTheNewest(int newestSeconds, long newestBytes, int olderSeconds, bool requested, string reason)
    {
        // Arrange
        DateTimeOffset? requestedAt = requested ? s_t0 : null;
        EpisodeRecord newest = Episode("newest", s_t0.AddHours(1), s_t0.AddHours(1), requestedAt) with { FeedSeconds = newestSeconds, FeedBytes = newestBytes };
        EpisodeRecord older = Episode("older", s_t0, s_t0, requestedAt) with { FeedSeconds = olderSeconds, FeedBytes = 1001 };

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [older, newest])], hardOut: s_shortWindow.HardOutAt);

        // Assert
        Assert.Empty(candidates);
        Assert.Equal([(s_showA.Id, reason)], passedOver);
    }

    /// <summary>
    /// With no new episode the stored episodes of the lasting shows that aired play again, whatever their age: the one that aired longest
    /// ago first, over all shows. Each is a replay, and each show is still named as one without a new episode.
    /// </summary>
    [Fact]
    public void Choose_NoNewEpisode_ReplaysTheOneThatAiredLongestAgo()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("a1"), Stored("a2")]), new(s_showB, [Stored("b1"), Stored("b2")])];
        EpisodeAiring[] airings = [Aired(s_showA, "a1", daysAgo: 1), Aired(s_showA, "a2", daysAgo: 5), Aired(s_showB, "b1", daysAgo: 8), Aired(s_showB, "b2", daysAgo: 3)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-b/b1", "show-a/a2", "show-b/b2", "show-a/a1"], Names(candidates));
        Assert.All(candidates, c => Assert.Equal((true, true), (c.IsStored, c.IsReplay)));
        Assert.Equal([(s_showB.Id, NoEpisode), (s_showA.Id, NoEpisode)], passedOver);
    }

    /// <summary>A replay one second longer than the window holds is passed over for the one that aired next; one of exactly that length may play.</summary>
    [Fact]
    public void Choose_ReplayTooLong_TakesTheNext()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("long") with { Seconds = 421 }, Stored("exact") with { Seconds = 420 }])];
        EpisodeAiring[] airings = [Aired(s_showA, "long", daysAgo: 8), Aired(s_showA, "exact", daysAgo: 5)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings, hardOut: s_shortWindow.HardOutAt);

        // Assert
        Assert.Equal(["show-a/exact"], Names(candidates));
    }

    /// <summary>A dated episode that has not aired, although it is not stored, comes before a replay, and only the latter is one.</summary>
    [Fact]
    public void Choose_DatedEpisodeThatHasNotAired_ComesBeforeAReplay()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("aired")]), One(s_feed)];
        EpisodeAiring[] airings = [Aired(s_showA, "aired", daysAgo: 8)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["podcast/one", "show-a/aired"], Names(candidates));
        Assert.Equal([false, true], candidates.Select(c => c.IsReplay));
    }

    /// <summary>
    /// A replay counts as an airing of its episode and of its show: the day after, another episode is the one that aired longest ago, and
    /// with a new episode of each show the other show is first.
    /// </summary>
    [Fact]
    public async Task Choose_AfterAReplayAired_CountsItAsAnAiringAsync()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("a1")]), new(s_showB, [Stored("b1")])];
        ShowEpisodes[] withNew = [new(s_showA, [Stored("a1"), Episode("new", s_t0, s_t0)]), new(s_showB, [Stored("b1"), Episode("new", s_t0, s_t0)])];
        await this.LogAsync("2026-12-10", s_showA, "a1", dayOffset: -5);
        await this.LogAsync("2026-12-11", s_showB, "b1", dayOffset: -4);

        // Act
        (IReadOnlyList<EpisodeCandidate> before, _) = this.ChooseFromLog(shows);
        await this.LogAsync("2026-12-15", s_showA, "a1", dayOffset: 0);
        (IReadOnlyList<EpisodeCandidate> after, _) = this.ChooseFromLog(shows);
        (IReadOnlyList<EpisodeCandidate> newOnes, _) = this.ChooseFromLog(withNew);

        // Assert
        Assert.Equal(["show-a/a1", "show-b/b1"], Names(before));
        Assert.Equal(["show-b/b1", "show-a/a1"], Names(after));
        Assert.Equal(["show-b/new", "show-a/new", "show-b/b1", "show-a/a1"], Names(newOnes));
    }

    /// <summary>A stored episode of a dated show that aired never plays again in a scheduled programme, although it is within the age limit.</summary>
    [Fact]
    public void Choose_AiredDatedEpisode_IsNoReplay()
    {
        // Arrange
        EpisodeAiring[] airings = [Aired(s_feed, "aired", daysAgo: 1)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_feed, [Stored("aired")])], airings);

        // Assert
        Assert.Empty(candidates);
        Assert.Equal([(s_feed.Id, NoEpisode)], passedOver);
    }

    /// <summary>
    /// An episode that aired and then failed in two scheduled programmes is no replay, nor is one whose file is gone; one that failed once
    /// is. A show whose store cannot be read has none.
    /// </summary>
    [Fact]
    public void Choose_FailedTwiceOrNotStored_IsNoReplay()
    {
        // Arrange
        EpisodeRecord gone = Stored("gone") with { Sha256 = s_missingSha };
        ShowEpisodes[] shows = [new(s_showA, [Stored("failed-twice"), Stored("failed-once"), gone]), new(s_showB, null)];
        EpisodeAiring[] airings =
        [
            Aired(s_showA, "failed-twice", daysAgo: 9) with { FailedProgrammes = 2, LastFailedAt = s_t0 },
            Aired(s_showA, "gone", daysAgo: 8),
            Aired(s_showA, "failed-once", daysAgo: 7) with { FailedProgrammes = 1, LastFailedAt = s_t0 },
            Aired(s_showB, "aired", daysAgo: 6),
        ];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-a/failed-once"], Names(candidates));
    }

    /// <summary>A development run takes an aired episode in its place by age, once, and it is a replay; the older one that has not aired is none.</summary>
    /// <param name="named">The show that the run names; null for none.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("show-a")]
    public void Choose_AiredEpisodeInADevelopmentRun_IsAReplayInItsPlace(string? named)
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Episode("older", s_t0.AddDays(-1), s_t0), Stored("aired")])];
        EpisodeAiring[] airings = [Aired(s_showA, "aired", daysAgo: 1)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings, DevelopmentId, named);

        // Assert
        Assert.Equal(["show-a/aired", "show-a/older"], Names(candidates));
        Assert.Equal([true, false], candidates.Select(c => c.IsReplay));
    }

    private static bool IsStored(string sha256) => sha256 == s_storedSha;

    private static FeedDefinition Lasting(string id) => s_feed with { Id = id, Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>A show with one episode, <c>one</c>, that was never requested.</summary>
    private static ShowEpisodes One(FeedDefinition show) => new(show, [Episode("one", s_t0, s_t0)]);

    /// <summary>An episode of one minute with a stored file.</summary>
    private static EpisodeRecord Stored(string id) => Episode(id, s_t0, s_t0, requestedAt: s_t0, sha256: s_storedSha) with { Seconds = 60 };

    /// <summary>The airing of an episode in a scheduled programme some days ago.</summary>
    private static EpisodeAiring Aired(FeedDefinition show, string episodeId, int daysAgo) => new(show.Id, episodeId, s_t0.AddDays(-daysAgo), 0, null);

    private static List<string> Names(IReadOnlyList<EpisodeCandidate> candidates) => [.. candidates.Select(c => c.Show.Id + "/" + c.Episode.EpisodeId)];

    /// <summary>Appends an as-run line of an episode, some days before now.</summary>
    private Task LogAsync(string programmeId, FeedDefinition show, string episodeId, int dayOffset, AsRunOutcome outcome = AsRunOutcome.Played) =>
        EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, programmeId, s_t0.AddDays(dayOffset), show.Id, episodeId, outcome);

    /// <summary>The choice of a scheduled programme over several shows from the as-run lines on disk.</summary>
    private (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) ChooseFromLog(ShowEpisodes[] shows)
    {
        IReadOnlyList<AsRunEntry> records = new AsRunReader(new StateRootPaths(this._stateRoot), NullLogger<AsRunReader>.Instance).Records();
        return ChooseFrom(shows, AsRunReader.EpisodeAirings(records, s_feed.Id), played: AsRunReader.PlayedFeedIds(records, s_feed.Id));
    }

    /// <summary>The choice over several shows, by default of a scheduled programme with room for every episode, when every show has played.</summary>
    private static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) ChooseFrom(
        ShowEpisodes[] shows,
        IReadOnlyList<EpisodeAiring>? airings = null,
        string programmeId = ScheduledId,
        string? named = null,
        IReadOnlySet<string>? played = null,
        DateTimeOffset? hardOut = null)
    {
        PrepareProgramme window = ProgrammeRig.Window(programmeId: programmeId) with { FeedId = named };
        return EpisodeChoice.Choose(
            window with { HardOutAt = hardOut ?? window.HardOutAt },
            shows,
            airings ?? s_noneAired,
            played ?? shows.Select(s => s.Show.Id).ToHashSet(StringComparer.Ordinal),
            s_now,
            s_fitAllowance,
            MaxBytes,
            IsStored);
    }

    /// <summary>The first episode that the choice gives for one show, which has played.</summary>
    private static EpisodeRecord? Choose(
        IEnumerable<EpisodeRecord> episodes,
        string programmeId,
        IReadOnlyList<EpisodeAiring> airings,
        DateTimeOffset now,
        FeedDefinition feed,
        Func<string, bool> isStored) =>
        EpisodeChoice.Choose(ProgrammeRig.Window(programmeId: programmeId), [new(feed, [.. episodes])], airings, new HashSet<string>([feed.Id]), now, s_fitAllowance, MaxBytes, isStored)
            .Candidates.Select(c => c.Episode).FirstOrDefault();

    private static EpisodeRecord? ChooseScheduled(IEnumerable<EpisodeRecord> episodes) =>
        Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);

    /// <summary>The part file name of an enclosure: the lower-case hexadecimal SHA-256 of its URL with <c>.part.mp3</c>.</summary>
    private static string PartName(string enclosureUrl) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))) + ".part.mp3";

    private static List<string> ResultLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(ResultLinePrefix, StringComparison.Ordinal))];

    private static EpisodeRecord Episode(string id, DateTimeOffset? publishedAt, DateTimeOffset fetchedAt, DateTimeOffset? requestedAt = null, string? sha256 = null) =>
        new(id, "Example Show", "Placeholder episode", "https://podcast.example/" + id + ".mp3", 60, publishedAt, fetchedAt, "Example credit line", "https://publisher.example/show", new DateOnly(2000, 1, 1), requestedAt, sha256);
}
