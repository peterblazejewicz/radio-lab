// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// Tests for the episode choice: an episode is eligible when its age is within the age limit, it has not aired in a scheduled
/// programme (a development run skips this check), and its file is stored or its enclosure was never requested and may be; the newest eligible
/// episode wins, by publication time, else by the time of the first read, then by episode id in ordinal order. Over several shows:
/// the turn of the shows with their replays, several episodes of one block, a named show, and the reason for each show passed over. What
/// other blocks hold and what started on the day keep an episode out. With the podcast
/// candidate on <see cref="ProgrammeRig"/>: the fit of the episode seconds between the programme start and its hard out, before a
/// request on the feed's or the stored seconds and after the download on the measured seconds, the reuse of a stored file, the
/// episode store with no fresh episode, and a meter that is not available.
/// </summary>
public sealed class EpisodeChoiceTests : IDisposable
{
    private const string ScheduledId = "2026-12-15T0900";
    private const string EarlierId = "2026-12-15T0700";
    private const string OtherId = "2026-12-15T0800";
    private const string DevelopmentId = "2026-12-15.1";
    private const string EnclosurePath = "/episodes/1.mp3";
    private const string UserInfo = "guest";
    private const string ResultLinePrefix = "Podcast segment ";
    private const string NoEpisode = "no_episode";
    private const string NotPlayed = "not_played";
    private const string TooLong = "too_long";
    private const string TooLarge = "too_large";
    private const string StoreUnreadable = "store_unreadable";
    private const long MaxBytes = 1000;
    private static readonly TimeSpan s_longTime = TimeSpan.FromHours(15);
    private static readonly TimeSpan s_shortTime = TimeSpan.FromSeconds(420);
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
    private static readonly PrepareProgramme s_shortWindow = ProgrammeRig.Window(hardOutAt: new DateTimeOffset(2026, 12, 15, 7, 10, 0, TimeSpan.Zero));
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
        AsRunIndex index = this.Index();
        EpisodeAiring[] airedInScheduled = [new(s_feed.Id, "newest", s_t0, 0, null)];

        // Act
        EpisodeRecord? scheduled = Choose(episodes, ScheduledId, index.EpisodeAirings(s_feed.Id), s_now, s_feed, IsStored);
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

    /// <summary>A dated show has no place of its own behind the lasting ones: it takes its turn by its last airing as they do.</summary>
    [Fact]
    public void Choose_DatedShowBesideALastingOne_TakesItsTurnAsAnyShow()
    {
        // Arrange
        FeedDefinition secondDated = s_feed with { Id = "second-dated" };
        ShowEpisodes[] shows = [One(s_feed), One(s_showA), One(secondDated)];
        EpisodeAiring[] airings = [new(s_showA.Id, "earlier", s_t0, 0, null), new(s_feed.Id, "earlier", s_t0, 0, null)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["second-dated/one", "podcast/one", "show-a/one"], Names(candidates));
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
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [unknown, tooLong, exact])], timeLeft: s_shortTime);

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
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [older, newest])], timeLeft: s_shortTime);

        // Assert
        Assert.Empty(candidates);
        Assert.Equal([(s_showA.Id, reason)], passedOver);
    }

    /// <summary>
    /// With no new episode the stored episodes of the lasting shows that aired play again, whatever their age: all of the show in turn
    /// before those of the next one, and of each show the one that aired longest ago first. Each is a replay, and no show is passed over.
    /// </summary>
    [Fact]
    public void Choose_NoNewEpisode_ReplaysTheOneThatAiredLongestAgoOfTheShowInTurn()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("a1"), Stored("a2")]), new(s_showB, [Stored("b1"), Stored("b2")])];
        EpisodeAiring[] airings = [Aired(s_showA, "a1", daysAgo: 1), Aired(s_showA, "a2", daysAgo: 5), Aired(s_showB, "b1", daysAgo: 8), Aired(s_showB, "b2", daysAgo: 3)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-b/b1", "show-b/b2", "show-a/a2", "show-a/a1"], Names(candidates));
        Assert.All(candidates, c => Assert.Equal((true, true), (c.IsStored, c.IsReplay)));
        Assert.Empty(passedOver);
    }

    /// <summary>
    /// A show with nothing new keeps its turn: it gives its stored episode that aired longest ago, before the new episode of the show that
    /// comes after it.
    /// </summary>
    [Fact]
    public void Choose_ShowInTurnHasNothingNew_ReplaysBeforeTheNextShow()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showB), new(s_showA, [Stored("a1"), Stored("a2")])];
        EpisodeAiring[] airings = [Aired(s_showB, "earlier", daysAgo: 1), Aired(s_showA, "a1", daysAgo: 2), Aired(s_showA, "a2", daysAgo: 5)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom(shows, airings);

        // Assert
        Assert.Equal(["show-a/a2", "show-a/a1", "show-b/one"], Names(candidates));
        Assert.Equal([true, true, false], candidates.Select(c => c.IsReplay));
        Assert.Empty(passedOver);
    }

    /// <summary>
    /// A replay one second longer than the time left is passed over for the one that aired next; one of exactly that length may play. A
    /// show that has only the longer one is passed over as too long.
    /// </summary>
    [Fact]
    public void Choose_ReplayTooLong_TakesTheNext()
    {
        // Arrange
        EpisodeRecord tooLong = Stored("long") with { Seconds = 421 };
        EpisodeAiring[] airings = [Aired(s_showA, "long", daysAgo: 8), Aired(s_showA, "exact", daysAgo: 5)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([new(s_showA, [tooLong, Stored("exact") with { Seconds = 420 }])], airings, timeLeft: s_shortTime);
        (IReadOnlyList<EpisodeCandidate> none, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([new(s_showA, [tooLong])], airings, timeLeft: s_shortTime);

        // Assert
        Assert.Equal(["show-a/exact"], Names(candidates));
        Assert.Empty(none);
        Assert.Equal([(s_showA.Id, TooLong)], passedOver);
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
        Assert.Equal(["show-b/new", "show-b/b1", "show-a/new", "show-a/a1"], Names(newOnes));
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

    /// <summary>
    /// Three shows of one block take turns, also when each gives more than one episode: the oldest last airing first, then the show whose
    /// episode the block took first. Of each show the newest episode comes first, and none is taken twice.
    /// </summary>
    [Fact]
    public void Choose_SeveralEpisodesOfOneBlock_TakeTurnsOfTheShows()
    {
        // Arrange
        ShowEpisodes[] shows = [.. new[] { s_showA, s_showB, s_showC }.Select(show => new ShowEpisodes(show, [Episode("older", s_t0.AddDays(-1), s_t0), Episode("newer", s_t0, s_t0)]))];
        EpisodeAiring[] airings = [Aired(s_showA, "earlier", daysAgo: 1), Aired(s_showB, "earlier", daysAgo: 3), Aired(s_showC, "earlier", daysAgo: 2)];
        List<ChosenEpisode> taken = [];

        // Act
        for (int i = 0; i < 6; i++)
        {
            EpisodeCandidate next = ChooseFrom(shows, airings, taken: taken).Candidates[0];
            taken.Add(new ChosenEpisode(next.Show.Id, next.Episode.EpisodeId));
        }

        (IReadOnlyList<EpisodeCandidate> noneLeft, _) = ChooseFrom(shows, airings, taken: taken);

        // Assert
        Assert.Empty(noneLeft);
        Assert.Equal(["show-b/newer", "show-c/newer", "show-a/newer", "show-b/older", "show-c/older", "show-a/older"], taken.Select(t => t.FeedId + "/" + t.EpisodeId));
    }

    /// <summary>
    /// An episode that another block holds is passed over for the next one of its show, also in a development run and in a repeat block, and
    /// counts as an airing now: its show comes after one that aired later than it. An episode with the same id of another feed stays free.
    /// </summary>
    /// <param name="blockId">The block that asks.</param>
    /// <param name="repeats">The block that it repeats; null for none.</param>
    [Theory]
    [InlineData(ScheduledId, null)]
    [InlineData(ScheduledId, EarlierId)]
    [InlineData(DevelopmentId, null)]
    public void Choose_HeldByAnotherBlock_IsPassedOverAndCountsAsAnAiringNow(string blockId, string? repeats)
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Episode("held", s_t0, s_t0), Episode("older", s_t0.AddDays(-1), s_t0)]), new(s_showB, [Episode("held", s_t0, s_t0)])];
        EpisodeAiring[] airings = [Aired(s_showA, "earlier", daysAgo: 9), Aired(s_showB, "earlier", daysAgo: 0)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom(shows, airings, blockId, held: [new(s_showA.Id, "held")], repeats: repeats);

        // Assert
        Assert.Equal(["show-b/held", "show-a/older"], Names(candidates));
    }

    /// <summary>
    /// Shows of which other blocks hold an episode have the same turn, now, so they go by the order of the list and not by their airings; a
    /// show of which this block has taken one comes after them, and of two such shows the one whose last episode it took first.
    /// </summary>
    [Fact]
    public void Choose_ShowsWithHeldAndTakenEpisodes_GoByListOrderThenByTheOrderTaken()
    {
        // Arrange
        ShowEpisodes[] shows = [One(s_showC), One(s_showA), One(s_showB)];
        EpisodeAiring[] airings = [Aired(s_showC, "earlier", daysAgo: 1), Aired(s_showA, "earlier", daysAgo: 5), Aired(s_showB, "earlier", daysAgo: 0)];

        // Act
        (IReadOnlyList<EpisodeCandidate> bothHeld, _) = ChooseFrom(shows, airings, held: [new(s_showA.Id, "held"), new(s_showC.Id, "held")]);
        (IReadOnlyList<EpisodeCandidate> oneTaken, _) = ChooseFrom(shows, airings, held: [new(s_showA.Id, "held")], taken: [new(s_showC.Id, "taken")]);
        (IReadOnlyList<EpisodeCandidate> bothTaken, _) = ChooseFrom(shows, airings, taken: [new(s_showC.Id, "first"), new(s_showA.Id, "taken"), new(s_showC.Id, "second")]);

        // Assert
        Assert.Equal(["show-b/one", "show-c/one", "show-a/one"], Names(bothHeld));
        Assert.Equal(["show-b/one", "show-a/one", "show-c/one"], Names(oneTaken));
        Assert.Equal(["show-b/one", "show-a/one", "show-c/one"], Names(bothTaken));
    }

    /// <summary>
    /// An episode that started on the same day is taken neither as a replay, when it aired, nor as a new one, when it was cut or ran in the
    /// same development run; another replay of the show takes its place.
    /// </summary>
    /// <param name="blockId">The block that asks.</param>
    /// <param name="aired">Whether the episode aired in a scheduled block.</param>
    [Theory]
    [InlineData(ScheduledId, true)]
    [InlineData(ScheduledId, false)]
    [InlineData(DevelopmentId, false)]
    public void Choose_StartedOnTheSameDay_PassesItOver(string blockId, bool aired)
    {
        // Arrange
        EpisodeAiring other = Aired(s_showA, "other", daysAgo: 3);
        EpisodeAiring[] airings = aired ? [Aired(s_showA, "started", daysAgo: 0), other] : [other];
        BlockEpisodes[] day = [OfDay(EarlierId, records: [Started(s_showA, "started")])];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([new(s_showA, [Stored("started"), Stored("other")])], airings, blockId, day: day);

        // Assert
        Assert.Equal(["show-a/other"], Names(candidates));
    }

    /// <summary>
    /// A block that is no repeat takes only an episode without a start on the day; a repeat block that chooses from the shows takes one with
    /// a single start, so no episode starts a third time.
    /// </summary>
    /// <param name="repeats">The block that the asking one repeats; null for none.</param>
    /// <param name="starts">The starts of the episode on the day.</param>
    /// <param name="isFree">Whether the block may take it.</param>
    [Theory]
    [InlineData(null, 0, true)]
    [InlineData(null, 1, false)]
    [InlineData(EarlierId, 1, true)]
    [InlineData(EarlierId, 2, false)]
    public void Choose_StartsOnTheDay_LimitThePlannedEpisodes(string? repeats, int starts, bool isFree)
    {
        // Arrange
        BlockEpisodes[] day = [OfDay(OtherId, records: [.. Enumerable.Repeat(Started(s_showA, "one"), starts)])];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([One(s_showA)], day: day, repeats: repeats);

        // Assert
        Assert.Equal(isFree ? ["show-a/one"] : [], Names(candidates));
    }

    /// <summary>An episode that a block did not air, and whose repeat is still to come, is not free for a block that is no repeat.</summary>
    [Fact]
    public void Choose_RepeatStillToCome_PassesItOver()
    {
        // Arrange
        BlockEpisodes[] day = [OfDay(EarlierId, planned: [new(s_showA.Id, "one")]), OfDay("2026-12-15T1600", EarlierId)];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, IReadOnlyList<(string FeedId, string Reason)> passedOver) = ChooseFrom([One(s_showA)], day: day);

        // Assert
        Assert.Empty(candidates);
        Assert.Equal([(s_showA.Id, NoEpisode)], passedOver);
    }

    /// <summary>
    /// Each start of the episode in any block of the day counts, one as fill too; the end of a play, another episode, the same id of another
    /// feed and a story with that id do not.
    /// </summary>
    [Fact]
    public void StartsOf_RecordsOfTheDay_CountsTheStartsOfTheEpisode()
    {
        // Arrange
        AsRunEntry started = Started(s_showA, "one");
        BlockEpisodes[] day =
        [
            OfDay(EarlierId, records: [started, started with { Event = AsRunEvent.Ended, Outcome = AsRunOutcome.Played }, Started(s_showA, "other"), Started(s_showB, "one"), started with { Kind = EntryKind.Story }]),
            OfDay(OtherId, records: [started with { Fill = true }]),
        ];

        // Act
        (int Started, int ToCome) starts = EpisodeChoice.StartsOf(new ChosenEpisode(s_showA.Id, "one"), day);

        // Assert
        Assert.Equal((2, 0), starts);
    }

    /// <summary>Each block that holds an episode gives it one start: to come until the block has started it, then the one that is recorded.</summary>
    [Fact]
    public void StartsOf_BlocksThatHoldTheEpisode_CountOneStartEach()
    {
        // Arrange
        ChosenEpisode[] held = [new(s_showA.Id, "one"), new(s_showA.Id, "two")];
        BlockEpisodes[] day = [OfDay(EarlierId, records: [Started(s_showA, "one")], held: held), OfDay(OtherId, held: held)];

        // Act
        (int Started, int ToCome) one = EpisodeChoice.StartsOf(new ChosenEpisode(s_showA.Id, "one"), day);
        (int Started, int ToCome) two = EpisodeChoice.StartsOf(new ChosenEpisode(s_showA.Id, "two"), day);
        (int Started, int ToCome) sameIdOfAnotherFeed = EpisodeChoice.StartsOf(new ChosenEpisode(s_showB.Id, "one"), day);

        // Assert
        Assert.Equal((1, 1), one);
        Assert.Equal((0, 2), two);
        Assert.Equal((0, 0), sameIdOfAnotherFeed);
    }

    /// <summary>
    /// The repeat of a block that names the episode gives it one more start while it has not begun, and not a second one when it holds the
    /// episode already; once it has begun, only what it holds counts. An episode that only another block names gets none from it.
    /// </summary>
    /// <param name="isNamed">Whether the repeated block names the episode; else a block that nothing repeats does.</param>
    /// <param name="hasBegun">Whether the repeat has begun; when not, it has the record of a silence, which begins nothing.</param>
    /// <param name="isHeld">Whether the repeat holds the episode.</param>
    /// <param name="toCome">The expected starts to come.</param>
    [Theory]
    [InlineData(true, false, false, 1)]
    [InlineData(true, false, true, 1)]
    [InlineData(true, true, false, 0)]
    [InlineData(true, true, true, 1)]
    [InlineData(false, false, false, 0)]
    public void StartsOf_RepeatOfABlockThatNamesTheEpisode_CountsUntilItBegins(bool isNamed, bool hasBegun, bool isHeld, int toCome)
    {
        // Arrange
        ChosenEpisode[] episode = [new(s_showA.Id, "one")];
        BlockEpisodes[] day =
        [
            OfDay(EarlierId, records: [Started(s_showA, "one")], planned: isNamed ? episode : []),
            OfDay(OtherId, planned: isNamed ? [] : episode),
            OfDay("2026-12-15T1600", EarlierId, hasBegun ? [Started(s_showA, "other")] : [StationRig.Silence("2026-12-15T1600", s_now)], isHeld ? episode : []),
        ];

        // Act
        (int Started, int ToCome) starts = EpisodeChoice.StartsOf(new ChosenEpisode(s_showA.Id, "one"), day);

        // Assert
        Assert.Equal((1, toCome), starts);
    }

    /// <summary>
    /// Fill alone does not begin a repeat: its preparation is late, and the episode of the block that it repeats is still to come. A record of
    /// an entry of its running order, or one of the block, begins it.
    /// </summary>
    /// <param name="index">The entry index of the record beside those of the fill; null for a record of the block, -1 for none.</param>
    /// <param name="toCome">The expected starts to come.</param>
    [Theory]
    [InlineData(-1, 1)]
    [InlineData(99_999, 0)]
    [InlineData(null, 0)]
    public void StartsOf_RepeatWithRecordsOfFill_CountsUntilItBegins(int? index, int toCome)
    {
        // Arrange
        ChosenEpisode[] episode = [new(s_showA.Id, "one")];
        AsRunEntry fill = Started(s_showA, "other") with { EntryIndex = 100_000, Fill = true };
        AsRunEntry other = index is null ? StationRig.ProgrammeSkip("2026-12-15T1600", s_now, AsRunReason.PreparationTimeout, s_now) : fill with { EntryIndex = index, Fill = false };
        BlockEpisodes[] day = [OfDay(EarlierId, records: [Started(s_showA, "one")], planned: episode), OfDay("2026-12-15T1600", EarlierId, index == -1 ? [fill] : [fill, other])];

        // Act
        (int Started, int ToCome) starts = EpisodeChoice.StartsOf(new ChosenEpisode(s_showA.Id, "one"), day);

        // Assert
        Assert.Equal((1, toCome), starts);
    }

    /// <summary>
    /// The time left of a block of 15 h is its length without the allowance, and without each episode that it has taken, with a gap before
    /// and after it.
    /// </summary>
    [Fact]
    public void TimeLeft_EpisodesTaken_IsTheRestOfTheBlock()
    {
        // Arrange
        Block block = BlockOf(ScheduledId, repeats: null);
        TimeSpan allowance = TimeSpan.FromMinutes(3);
        TimeSpan gap = TimeSpan.FromSeconds(0.5);

        // Act
        TimeSpan none = EpisodeChoice.TimeLeft(block, allowance, gap, []);
        TimeSpan two = EpisodeChoice.TimeLeft(block, allowance, gap, [600.25, 100]);

        // Assert
        Assert.Equal(new TimeSpan(14, 57, 0), none);
        Assert.Equal(new TimeSpan(0, 14, 45, 17, 750), two);
    }

    /// <summary>
    /// A repeat takes what the earlier block names in the order of that block, the aired ones as replays, whatever the turn of the shows and
    /// the age of the episodes say, and also when another block holds them.
    /// </summary>
    [Fact]
    public void Repeat_EarlierBlockNamesEpisodes_GivesThemInItsOrder()
    {
        // Arrange
        ShowEpisodes[] shows = [new(s_showA, [Stored("one"), Stored("two"), Stored("new")]), new(s_showB, [Stored("one")])];
        ChosenEpisode[] planned = [new(s_showB.Id, "one"), new(s_showA.Id, "two"), new(s_showA.Id, "one")];

        // Act
        IReadOnlyList<EpisodeCandidate> repeat = RepeatOf(shows, planned, airings: [Aired(s_showA, "two", 0)]);

        // Assert
        Assert.Equal(["show-b/one", "show-a/two", "show-a/one"], Names(repeat));
        Assert.Equal([false, true, false], repeat.Select(c => c.IsReplay));
        Assert.All(repeat, c => Assert.True(c.IsStored));
    }

    /// <summary>
    /// A repeat leaves out an episode that the block has taken already, one that has started twice on the day, one that failed to play in
    /// the earlier block or in two scheduled programmes, one without a stored file, one that is too long for the time left, one of a dated
    /// show, and one of which there is no record; the others stay.
    /// </summary>
    /// <param name="cause">Why the first episode is left out.</param>
    [Theory]
    [InlineData("taken")]
    [InlineData("started twice")]
    [InlineData("failed")]
    [InlineData("failed twice")]
    [InlineData("not stored")]
    [InlineData("too long")]
    [InlineData("dated")]
    [InlineData("no record")]
    [InlineData("store unreadable")]
    public void Repeat_EpisodeMayNotPlayAgain_IsLeftOut(string cause)
    {
        // Arrange
        FeedDefinition show = cause == "dated" ? s_feed : s_showA;
        ChosenEpisode one = new(show.Id, "one");
        EpisodeRecord record = cause switch
        {
            "not stored" => Stored("one") with { Sha256 = s_missingSha },
            "too long" => Stored("one") with { Seconds = 421 },
            _ => Stored("one") with { Seconds = 420 },
        };
        AsRunEntry started = Started(show, "one");
        AsRunEntry[] records = cause switch
        {
            "failed" => [started, started with { Event = AsRunEvent.Ended, Outcome = AsRunOutcome.Failed, Reason = AsRunReason.PlayerFailed }],
            _ => [started],
        };

        // Act
        IReadOnlyList<EpisodeCandidate> repeat = RepeatOf(
            [new(show, cause switch { "no record" => [], "store unreadable" => null, _ => [record] }), new(s_showB, [Stored("two")])],
            [one, new(s_showB.Id, "two")],
            records,
            cause == "failed twice" ? [new(show.Id, "one", null, 2, s_t0)] : [],
            cause == "taken" ? [one] : [],
            cause == "started twice" ? [OfDay(OtherId, records: [started])] : []);

        // Assert
        Assert.Equal(["show-b/two"], Names(repeat));
    }

    /// <summary>
    /// An episode that was cut or left out in the earlier block, that failed to play in one other block, or that has started once, needs
    /// all of the time left or is held for the repeat itself, is taken again.
    /// </summary>
    /// <param name="outcome">How the episode ended in the earlier block.</param>
    /// <param name="reason">The reason of that end.</param>
    [Theory]
    [InlineData(AsRunOutcome.Played, null)]
    [InlineData(AsRunOutcome.Interrupted, null)]
    [InlineData(AsRunOutcome.Failed, AsRunReason.Shutdown)]
    [InlineData(AsRunOutcome.Skipped, AsRunReason.HardOut)]
    public void Repeat_EpisodeDidNotFailInTheEarlierBlock_IsTakenAgain(AsRunOutcome outcome, AsRunReason? reason)
    {
        // Arrange
        AsRunEntry started = Started(s_showA, "one");
        AsRunEntry failedToPlay = started with { Event = AsRunEvent.Ended, Outcome = AsRunOutcome.Failed, Reason = AsRunReason.PlayerFailed };
        AsRunEntry[] records =
        [
            started,
            started with { Event = AsRunEvent.Ended, Outcome = outcome, Reason = reason },
            failedToPlay with { RefIds = ["other"] },
            failedToPlay with { FeedId = s_showB.Id },
        ];

        // Act
        IReadOnlyList<EpisodeCandidate> repeat = RepeatOf([new(s_showA, [Stored("one") with { Seconds = 420 }])], [new(s_showA.Id, "one")], records, others: [OfDay(OtherId, records: [failedToPlay])]);

        // Assert
        Assert.Equal(["show-a/one"], Names(repeat));
    }

    /// <summary>
    /// A repeat block that chooses from the shows does not take what failed to play in the block that it repeats; a failure in another block
    /// of the day keeps nothing out.
    /// </summary>
    /// <param name="failedIn">The block in which the episode failed.</param>
    /// <param name="expected">The first episode in the order.</param>
    [Theory]
    [InlineData(EarlierId, "show-a/two")]
    [InlineData(OtherId, "show-a/one")]
    public void Choose_FailedInTheRepeatedBlock_PassesItOver(string failedIn, string expected)
    {
        // Arrange
        AsRunEntry failed = Started(s_showA, "one") with { Event = AsRunEvent.Ended, Outcome = AsRunOutcome.Failed, Reason = AsRunReason.PlayerFailed };
        BlockEpisodes[] day = [OfDay(EarlierId, records: failedIn == EarlierId ? [failed] : []), OfDay(OtherId, records: failedIn == OtherId ? [failed] : [])];

        // Act
        (IReadOnlyList<EpisodeCandidate> candidates, _) = ChooseFrom([new(s_showA, [Stored("one"), Stored("two") with { PublishedAt = s_t0.AddDays(-1) }])], day: day, repeats: EarlierId);

        // Assert
        Assert.Equal(expected, Names(candidates)[0]);
    }

    private static bool IsStored(string sha256) => sha256 == s_storedSha;

    /// <summary>What the repeat of a block takes with 420 s left, on a day with that block, others and the repeat, which holds what the block names.</summary>
    private static IReadOnlyList<EpisodeCandidate> RepeatOf(
        ShowEpisodes[] shows,
        ChosenEpisode[] planned,
        AsRunEntry[]? records = null,
        EpisodeAiring[]? airings = null,
        ChosenEpisode[]? taken = null,
        BlockEpisodes[]? others = null)
    {
        BlockEpisodes earlier = OfDay(EarlierId, records: records, planned: planned);
        return EpisodeChoice.Repeat(earlier, shows, airings ?? s_noneAired, taken ?? [], [earlier, .. others ?? [], OfDay(ScheduledId, EarlierId, held: planned)], s_shortTime, IsStored);
    }

    private static FeedDefinition Lasting(string id) => s_feed with { Id = id, Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>A show with one episode, <c>one</c>, that was never requested.</summary>
    private static ShowEpisodes One(FeedDefinition show) => new(show, [Episode("one", s_t0, s_t0)]);

    /// <summary>An episode of one minute with a stored file.</summary>
    private static EpisodeRecord Stored(string id) => Episode(id, s_t0, s_t0, requestedAt: s_t0, sha256: s_storedSha) with { Seconds = 60 };

    /// <summary>The airing of an episode in a scheduled programme some days ago.</summary>
    private static EpisodeAiring Aired(FeedDefinition show, string episodeId, int daysAgo) => new(show.Id, episodeId, s_t0.AddDays(-daysAgo), 0, null);

    private static Block BlockOf(string id, string? repeats) => new(id, new DateOnly(2026, 12, 15), s_now, s_now + s_longTime, News: false, Pairs: false, Shows: [], repeats, Last: false);

    /// <summary>A block of the day, by default one that has no records, holds no episode and names none.</summary>
    private static BlockEpisodes OfDay(
        string id,
        string? repeats = null,
        AsRunEntry[]? records = null,
        ChosenEpisode[]? held = null,
        ChosenEpisode[]? planned = null) =>
        new(BlockOf(id, repeats), records ?? [], held ?? [], planned ?? []);

    /// <summary>The record of the start of an episode.</summary>
    private static AsRunEntry Started(FeedDefinition show, string episodeId) =>
        new(EarlierId, 3, AsRunEvent.Started, EntryKind.Episode, [episodeId], s_t0, s_t0, null, null, show.Id);

    private static List<string> Names(IReadOnlyList<EpisodeCandidate> candidates) => [.. candidates.Select(c => c.Show.Id + "/" + c.Episode.EpisodeId)];

    /// <summary>Appends an as-run line of an episode, some days before now.</summary>
    private Task LogAsync(string programmeId, FeedDefinition show, string episodeId, int dayOffset, AsRunOutcome outcome = AsRunOutcome.Played) =>
        EpisodeStoreSeed.AsRunShowAsync(this._stateRoot, programmeId, s_t0.AddDays(dayOffset), show.Id, episodeId, outcome);

    /// <summary>The choice of a scheduled block over several shows from the as-run lines on disk.</summary>
    private (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) ChooseFromLog(ShowEpisodes[] shows)
    {
        AsRunIndex index = this.Index();
        return ChooseFrom(shows, index.EpisodeAirings(s_feed.Id), played: index.PlayedFeedIds(s_feed.Id));
    }

    private AsRunIndex Index() => new(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), NullLogger<AsRunIndex>.Instance);

    /// <summary>
    /// The choice over several shows, by default of a scheduled block that is no repeat, has time for every episode and has taken none, on a
    /// day with no other block, when every show has played.
    /// </summary>
    private static (IReadOnlyList<EpisodeCandidate> Candidates, IReadOnlyList<(string FeedId, string Reason)> PassedOver) ChooseFrom(
        ShowEpisodes[] shows,
        IReadOnlyList<EpisodeAiring>? airings = null,
        string blockId = ScheduledId,
        string? named = null,
        IReadOnlySet<string>? played = null,
        TimeSpan? timeLeft = null,
        ChosenEpisode[]? held = null,
        IReadOnlyList<ChosenEpisode>? taken = null,
        BlockEpisodes[]? day = null,
        string? repeats = null) =>
        EpisodeChoice.Choose(
            BlockOf(blockId, repeats),
            named,
            shows,
            airings ?? s_noneAired,
            played ?? shows.Select(s => s.Show.Id).ToHashSet(StringComparer.Ordinal),
            held ?? [],
            taken ?? [],
            day ?? [],
            s_now,
            timeLeft ?? s_longTime,
            MaxBytes,
            IsStored);

    /// <summary>The first episode that the choice gives for one show, which has played.</summary>
    private static EpisodeRecord? Choose(
        IEnumerable<EpisodeRecord> episodes,
        string blockId,
        IReadOnlyList<EpisodeAiring> airings,
        DateTimeOffset now,
        FeedDefinition feed,
        Func<string, bool> isStored) =>
        EpisodeChoice.Choose(BlockOf(blockId, repeats: null), null, [new(feed, [.. episodes])], airings, new HashSet<string>([feed.Id]), [], [], [], now, s_longTime, MaxBytes, isStored)
            .Candidates.Select(c => c.Episode).FirstOrDefault();

    private static EpisodeRecord? ChooseScheduled(IEnumerable<EpisodeRecord> episodes) =>
        Choose(episodes, ScheduledId, s_noneAired, s_now, s_feed, IsStored);

    /// <summary>The part file name of an enclosure: the lower-case hexadecimal SHA-256 of its URL with <c>.part.mp3</c>.</summary>
    private static string PartName(string enclosureUrl) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(enclosureUrl))) + ".part.mp3";

    private static List<string> ResultLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(ResultLinePrefix, StringComparison.Ordinal))];

    private static EpisodeRecord Episode(string id, DateTimeOffset? publishedAt, DateTimeOffset fetchedAt, DateTimeOffset? requestedAt = null, string? sha256 = null) =>
        new(id, "Example Show", "Placeholder episode", "https://podcast.example/" + id + ".mp3", 60, publishedAt, fetchedAt, "Example credit line", "https://publisher.example/show", new DateOnly(2000, 1, 1), requestedAt, sha256);
}
