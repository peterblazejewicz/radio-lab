// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Source;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Podcast;

/// <summary>
/// The enclosure guards of the episode download, on the fake enclosure server and its request log: the URL checks with no request, the
/// redirect rules, the size cap, the status and type, the length, the host rules (stop, hold, robots.txt, daily cap), the User-Agent,
/// and no part file after a failure or a restart.
/// </summary>
public sealed class EnclosureDownloadTests
{
    private const string Robots = "/robots.txt";
    private const string Enclosure = "/episodes/1.mp3";
    private const string Hop = "/episodes/2.mp3";
    private const string FailedLinePrefix = "Episode download failed";
    private const string LostLinePrefix = "Episode lost";
    private const int Cap = 1048576;
    private const string HostStopReason = "http_403";
    private const int BigBodyBytes = (64 * 1048576) + 1;

    /// <summary>The SHA-256 of <see cref="BigBodyBytes"/> zero bytes.</summary>
    private const string BigBodySha256 = "91990977345985aaf03af1358f4f989d7eaf985b58529efb72f613c588f6599a";

    private static readonly DateOnly s_today = new(2026, 12, 15);

    /// <summary>
    /// An <c>http</c> URL, a URL with user info, one on a port that is not the HTTPS default and one on a host
    /// that is not an enclosure host each get 0 requests, no request time, no part file and <c>download_failed</c>.
    /// </summary>
    /// <param name="url">The enclosure URL.</param>
    [Theory]
    [InlineData("http://localhost/episodes/1.mp3")]
    [InlineData("https://guest@localhost/episodes/1.mp3")]
    [InlineData("https://localhost:8443/episodes/1.mp3")]
    [InlineData("https://other.example/episodes/1.mp3")]
    public async Task DownloadAsync_UrlFailsCheck_SendsNoRequestAndFailsAsync(string url)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1) with { EnclosureUrl = url };
        await rig.SeedEpisodesAsync(episode);

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A redirect to a host that is not an enclosure host, to <c>http</c>, to a port other than the HTTPS default or to a URL with
    /// user info is not followed: the request log holds robots.txt and the first request only, the URL is requested, no part file,
    /// <c>download_failed</c>.
    /// </summary>
    /// <param name="location">The redirect target.</param>
    [Theory]
    [InlineData("https://other.example/episodes/2.mp3")]
    [InlineData("http://localhost/episodes/2.mp3")]
    [InlineData("https://localhost:8443/episodes/2.mp3")]
    [InlineData("https://guest@localhost/episodes/2.mp3")]
    public async Task DownloadAsync_RedirectOffTheHosts_IsNotFollowedAsync(string location)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, ClipAnswer.Redirect(location));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal([("localhost", Robots), ("localhost", Enclosure)], Log(rig));
        Assert.Equal(ProgrammeRig.Now, Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// With <c>Podcast:EnclosureRedirectLimit</c> 3, a chain of 3 redirects is followed to a complete
    /// part file and a chain of 4 is rejected, <c>download_failed</c>, with no part file; each hop is one request of the host, counted in
    /// its daily count with robots.txt: 5.
    /// </summary>
    /// <param name="redirects">The redirects of the chain.</param>
    /// <param name="complete">Whether the download ends with a part file.</param>
    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task DownloadAsync_RedirectChain_IsFollowedUpToTheLimitAndEachHopCountsAsync(int redirects, bool complete)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        string path = Enclosure;
        for (int hop = 1; hop <= redirects; hop++)
        {
            string next = "/episodes/r" + hop + ".mp3";
            rig.Enclosures.Script(path, ClipAnswer.Redirect("https://localhost" + next));
            path = next;
        }

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal(complete, outcome.Part is not null);
        Assert.Equal(complete ? null : SegmentReason.DownloadFailed, outcome.Failure);
        Assert.Equal(["/robots.txt", "/episodes/1.mp3", "/episodes/r1.mp3", "/episodes/r2.mp3", "/episodes/r3.mp3"], Log(rig).Select(r => r.Path));
        Assert.Equal(5, (await HostStateAsync(rig)).RequestCount);
        if (!complete)
        {
            AssertNoPartFile(rig);
        }
    }

    /// <summary>
    /// A <c>Content-Length</c> of the cap plus one byte is rejected before the body: 0 bytes
    /// reach the part file, which is gone after; <c>download_failed</c>.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_ContentLengthOverCap_FailsBeforeTheBodyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartWithCapAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, ClipAnswer.Bytes(new byte[Cap + 1]));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal(["Episode download failed from localhost (0, body_too_large, 0 bytes)."], FailedLines(rig));
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A body with no <c>Content-Length</c> that grows past the cap is cut at the cap plus one byte:
    /// the cap's bytes reach the part file, which is gone after; <c>download_failed</c>.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_ChunkedBodyPastCap_IsCutAtCapPlusOneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartWithCapAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(Body: new byte[Cap + 65536], Chunked: true));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal(["Episode download failed from localhost (0, body_too_large, 1048576 bytes)."], FailedLines(rig));
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A 200 of type <c>audio/mp4</c>, a 206 and a 500 of type <c>audio/mpeg</c> are rejected before
    /// the body: 0 bytes reach the part file, which is gone after; <c>download_failed</c>. A 404 and a 200 of type <c>text/html</c> are
    /// also pinned through the candidate in <c>PodcastCandidateExecutorTests</c>.
    /// </summary>
    /// <param name="code">The status of the answer.</param>
    /// <param name="contentType">The <c>Content-Type</c> of the answer.</param>
    /// <param name="line">The expected failure log line.</param>
    [Theory]
    [InlineData(200, "audio/mp4", "Episode download failed from localhost (200, headers_refused, 0 bytes).")]
    [InlineData(206, "audio/mpeg", "Episode download failed from localhost (206, headers_refused, 0 bytes).")]
    [InlineData(500, "audio/mpeg", "Episode download failed from localhost (500, none, 0 bytes).")]
    public async Task DownloadAsync_NotOkOrNotMpeg_FailsBeforeTheBodyAsync(int code, string contentType, string line)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(code, GeneratedMp3.Build(25), contentType));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal([line], FailedLines(rig));
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A body shorter than its <c>Content-Length</c> is rejected, <c>download_failed</c>, with no part file:
    /// a server that ends the connection early, and an answer whose body ends one byte early with no transport error.
    /// </summary>
    /// <param name="cutInClient">True when a handler of the enclosure client ends the body one byte early; false when the server does.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadAsync_BodyShorterThanContentLength_FailsAsync(bool cutInClient)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
        {
            if (cutInClient)
            {
                builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).AddHttpMessageHandler(() => new ShortBodyHandler());
            }
        });
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        byte[] body = GeneratedMp3.Build(25);
        rig.Enclosures.Script(Enclosure, cutInClient ? ClipAnswer.Bytes(body) : new ClipAnswer(Body: body, ContentLength: body.Length + 100));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A 404, a 410 and a 500 give <c>download_failed</c> with the request time stored; the next run of the
    /// candidate sends 0 requests for that URL and gives <c>no_episode</c>.
    /// </summary>
    /// <param name="code">The status of the answer.</param>
    [Theory]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(500)]
    public async Task HandleAsync_FailedUrl_GetsNoRequestOnTheNextRunAsync(int code)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        rig.Enclosures.Script(Enclosure, ClipAnswer.Status(code));
        SegmentResult first = await rig.CandidateAsync(ProgrammeRig.Window());
        EpisodeRecord failed = Assert.Single(await rig.StoredEpisodesAsync());

        // Act
        SegmentResult next = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.DownloadFailed), (first.Status, first.Reason));
        Assert.Equal(ProgrammeRig.Now, failed.RequestedAt);
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoEpisode), (next.Status, next.Reason));
        Assert.Single(rig.Enclosures.RequestsTo(Enclosure));
        AssertNoPartFile(rig);
    }

    /// <summary>An enclosure host stopped in its host file gives <c>source_stopped</c> with 0 requests and no request time.</summary>
    [Fact]
    public async Task DownloadAsync_StoppedHost_IsSourceStoppedWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        await SeedHostAsync(rig, HostState() with { StopReason = HostStopReason });

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.SourceStopped), (outcome.Part, outcome.Failure));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// Through the candidate, an enclosure host stopped in its host file gives <c>omitted</c>, <c>source_stopped</c> with 0 requests
    /// and no request time.
    /// </summary>
    [Fact]
    public async Task HandleAsync_StoppedHost_IsOmittedSourceStoppedWithNoRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.SeedEpisodesAsync(rig.Episode(1));
        await SeedHostAsync(rig, HostState() with { StopReason = HostStopReason });

        // Act
        SegmentResult result = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.SourceStopped), (result.Status, result.Reason));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
    }

    /// <summary>
    /// A download redirected to a second enclosure host sends robots.txt and the request on each host, 4
    /// requests, and every one carries the radio's User-Agent.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_RedirectToSecondHost_SendsTheUserAgentOnEveryRequestAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust: values =>
            values[FeedListSettings.EnclosureHostKey(2, 1)] = "cdn.example");
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, ClipAnswer.Redirect("https://cdn.example/episodes/2.mp3"));

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.NotNull(outcome.Part);
        Assert.Equal([("localhost", Robots), ("localhost", Enclosure), ("cdn.example", Robots), ("cdn.example", Hop)], Log(rig));
        Assert.All(rig.Enclosures.Requests, r => Assert.Matches(@"^LabRadio/\d+\.\d+\.\d+$", r.Header("user-agent")));
    }

    /// <summary>
    /// A part file that an interrupted download left in the episodes folder is gone when the director starts
    /// again; each failure test of this class also checks that no part file is left.
    /// </summary>
    [Fact]
    public async Task Start_PartFileOfInterruptedDownload_IsDeletedAsync()
    {
        // Arrange
        string? episodes = null;

        // Act
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust: values =>
        {
            episodes = Path.Combine(values[HostSettings.StateRootKey]!, "episodes");
            Directory.CreateDirectory(episodes);
            File.WriteAllBytes(Path.Combine(episodes, new string('c', 64) + ".part.mp3"), GeneratedMp3.Build(25));
        });

        // Assert
        Assert.NotNull(episodes);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A URL that robots.txt disallows gets no request after robots.txt, no request time and no
    /// part file; <c>download_failed</c>.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_RobotsDisallowsUrl_SendsNoEnclosureRequestAndDoesNotMarkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Enclosures.Robots = "User-agent: *\nDisallow: /episodes/\n";
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal([("localhost", Robots)], Log(rig));
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// An enclosure host at its daily cap of 20, seeded in its host file, gets 0 requests, no request time and
    /// no part file; <c>download_failed</c>.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_HostAtDailyCap_SendsNoRequestAndDoesNotMarkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        await SeedHostAsync(rig, HostState() with { RequestCount = 20 });

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>An enclosure host held by a <c>Retry-After</c> that has not ended gets 0 requests and no request time; <c>download_failed</c>.</summary>
    [Fact]
    public async Task DownloadAsync_HostHeld_SendsNoRequestAndDoesNotMarkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        await SeedHostAsync(rig, HostState() with { BackoffUntil = ProgrammeRig.Now.AddHours(1) });

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Empty(rig.Enclosures.Requests);
        Assert.Null(Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// With a podcast budget of 1 min, a body that stalls ends the download at 20 s: <c>download_failed</c>, the episode requested and
    /// lost with one log line, no part file, and the host held for 1 h from then.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_BodyStallsToTheTimeLimit_FailsAndHoldsTheHostAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust: values => values[ProgrammeSettings.PodcastBudgetKey] = "00:01:00");
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: new TaskCompletionSource().Task, BodyBeforeHold: 100));
        Task<EnclosureOutcome> download = DownloadAsync(rig, episode);
        await rig.Enclosures.WaitForRequestsAsync(2);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(20));
        EnclosureOutcome outcome = await download.ConfigureAwait(true);

        // Assert
        Assert.Equal((null, (SegmentReason?)SegmentReason.DownloadFailed), (outcome.Part, outcome.Failure));
        Assert.Equal(ProgrammeRig.Now, Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        Assert.Equal(ProgrammeRig.Now.AddSeconds(20).AddHours(1), (await HostStateAsync(rig)).BackoffUntil);
        Assert.Equal(["Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1, time_limit."], LostLines(rig));
        AssertNoPartFile(rig);
    }

    /// <summary>With a podcast budget of 1 min, a body that goes on 1 ms before 20 s is stored: the time limit is a third of the budget, not less.</summary>
    [Fact]
    public async Task DownloadAsync_BodyEndsJustInsideTheTimeLimit_IsStoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust: values => values[ProgrammeSettings.PodcastBudgetKey] = "00:01:00");
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        TaskCompletionSource body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: body.Task));
        Task<EnclosureOutcome> download = DownloadAsync(rig, episode);
        await rig.Enclosures.WaitForRequestsAsync(2);

        // Act
        rig.Time.Advance(TimeSpan.FromMilliseconds(19999));
        body.SetResult();
        EnclosureOutcome outcome = await download.ConfigureAwait(true);

        // Assert
        Assert.NotNull(outcome.Part);
        Assert.Null((await HostStateAsync(rig)).BackoffUntil);
        Assert.Empty(LostLines(rig));
    }

    /// <summary>
    /// A cancellation of the caller's token while the body stalls, as at a stop of the director, is raised as a cancellation: the host
    /// is not held, no part file is left, and the episode, which was requested, is lost with one log line.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_CallerCancelled_HoldsNoHostAndLogsTheLossAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(Body: GeneratedMp3.Build(25), HoldBody: new TaskCompletionSource().Task));
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<EnclosureOutcome> download = DownloadCancellableAsync(rig, episode, caller.Token);
        await rig.Enclosures.WaitForRequestsAsync(2);

        // Act
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.Null((await HostStateAsync(rig)).BackoffUntil);
        Assert.Equal(ProgrammeRig.Now, Assert.Single(await rig.StoredEpisodesAsync()).RequestedAt);
        Assert.Equal(["Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1, interrupted."], LostLines(rig));
        AssertNoPartFile(rig);
    }

    /// <summary>
    /// A requested episode whose download fails gives one line with its feed id, its whole episode id, and the
    /// failure, else the status of the answer; no line has the query string of the enclosure URL.
    /// </summary>
    /// <param name="code">The status of the answer.</param>
    /// <param name="contentType">The <c>Content-Type</c> of the answer.</param>
    /// <param name="line">The expected log line.</param>
    [Theory]
    [InlineData(404, "audio/mpeg", "Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1?p=2205, 404.")]
    [InlineData(200, "audio/mp4", "Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1?p=2205, headers_refused.")]
    public async Task DownloadAsync_RequestedEpisodeFails_LogsOneLossWithTheWholeIdAsync(int code, string contentType, string line)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        episode = episode with { EpisodeId = episode.EpisodeId + "?p=2205", EnclosureUrl = episode.EnclosureUrl + "?token=query-value" };
        await rig.SeedEpisodesAsync(episode);
        rig.Enclosures.Script(Enclosure, new ClipAnswer(code, GeneratedMp3.Build(25), contentType));

        // Act
        await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal([line], LostLines(rig));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains("query-value", StringComparison.Ordinal));
    }

    /// <summary>A redirect that finds its host at the daily cap loses the requested episode; the line names the cap.</summary>
    [Fact]
    public async Task DownloadAsync_RedirectAtDailyCap_LogsTheLossAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        await SeedHostAsync(rig, HostState() with { RequestCount = 18 });
        rig.Enclosures.Script(Enclosure, ClipAnswer.Redirect("https://localhost" + Hop));

        // Act
        await DownloadAsync(rig, episode);

        // Assert
        Assert.Equal(["Episode lost: feed radio-podcast-en, episode https://podcast.example/episodes/1, daily_cap."], LostLines(rig));
    }

    /// <summary>An episode that got no request, because its host is held, is not lost: no loss line.</summary>
    [Fact]
    public async Task DownloadAsync_NoRequestSent_LogsNoLossAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);
        await SeedHostAsync(rig, HostState() with { BackoffUntil = ProgrammeRig.Now.AddHours(1) });

        // Act
        await DownloadAsync(rig, episode);

        // Assert
        Assert.Empty(LostLines(rig));
    }

    /// <summary>
    /// With a cap of 256 MiB, a body of 64 MiB and one byte is stored whole: every byte is in the part file and in its SHA-256. The
    /// body is zeros from an empty file of that length, so no memory holds it.
    /// </summary>
    [Fact]
    public async Task DownloadAsync_BodyOver64MiBWithinTheCap_IsStoredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            adjust: values => values[PodcastSettings.MaxEnclosureBytesKey] = "268435456",
            configure: builder => builder.Services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName).AddHttpMessageHandler(() => new ZeroBodyHandler(BigBodyBytes)));
        EpisodeRecord episode = rig.Episode(1);
        await rig.SeedEpisodesAsync(episode);

        // Act
        EnclosureOutcome outcome = await DownloadAsync(rig, episode);

        // Assert
        (string sha256, string partPath) = Assert.NotNull(outcome.Part);
        Assert.Equal(BigBodySha256, sha256);
        Assert.Equal(BigBodyBytes, new FileInfo(partPath).Length);
    }

    private static Task<ProgrammeRig> StartWithCapAsync() =>
        ProgrammeRig.StartAsync(adjust: values => values[PodcastSettings.MaxEnclosureBytesKey] = Cap.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static Task<EnclosureOutcome> DownloadAsync(ProgrammeRig rig, EpisodeRecord episode) =>
        DownloadCancellableAsync(rig, episode, TestContext.Current.CancellationToken);

    private static Task<EnclosureOutcome> DownloadCancellableAsync(ProgrammeRig rig, EpisodeRecord episode, CancellationToken cancellationToken)
    {
        FeedDefinition feed = rig.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds.Single(f => f.Role == FeedRole.Podcast);
        return rig.Services.GetRequiredService<EnclosureDownload>().DownloadAsync(feed, episode, TestSettings.NoBlock, cancellationToken);
    }

    /// <summary>A fresh fetch state of the enclosure host on the rig's day.</summary>
    private static FetchState HostState() =>
        new(ProgrammeRig.EnclosureHost, null, ProgrammeRig.Now, 30 * 60, 0, s_today, 0, null, new Dictionary<string, FeedValidators>(StringComparer.Ordinal));

    private static Task SeedHostAsync(ProgrammeRig rig, FetchState state) =>
        rig.Services.GetRequiredService<FetchStateStore>().WriteAsync(state, TestContext.Current.CancellationToken);

    private static async Task<FetchState> HostStateAsync(ProgrammeRig rig) =>
        await rig.Services.GetRequiredService<FetchStateStore>().ReadAsync(ProgrammeRig.EnclosureHost, TestContext.Current.CancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("No fetch state was written.");

    /// <summary>The host and path of each request to the fake enclosure server, in arrival order.</summary>
    private static List<(string Host, string Path)> Log(ProgrammeRig rig) => [.. rig.Enclosures.Requests.Select(r => (r.Header("host")!, r.Path))];

    private static List<string> FailedLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(FailedLinePrefix, StringComparison.Ordinal))];

    private static List<string> LostLines(ProgrammeRig rig) => [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(LostLinePrefix, StringComparison.Ordinal))];

    private static void AssertNoPartFile(ProgrammeRig rig)
    {
        string episodes = Path.Combine(rig.Host.StateRoot, "episodes");
        Assert.Empty(Directory.Exists(episodes) ? Directory.EnumerateFiles(episodes, "*.part*") : []);
    }

    /// <summary>Answers each enclosure request with an MP3 type and a body of zeros, read from a temporary file that is deleted when the body is closed.</summary>
    /// <param name="length">The bytes of the body.</param>
    private sealed class ZeroBodyHandler(int length) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            FileStream zeros = new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
            zeros.SetLength(length);
            StreamContent body = new(zeros);
            body.Headers.ContentType = new(ClipAnswer.Mpeg);
            return Task.FromResult(new HttpResponseMessage { Content = body });
        }
    }

    /// <summary>Ends the body of each enclosure answer one byte early and keeps its full <c>Content-Length</c>, with no transport error.</summary>
    private sealed class ShortBodyHandler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            ByteArrayContent shorter = new(body[..^1]);
            shorter.Headers.ContentType = response.Content.Headers.ContentType;
            shorter.Headers.ContentLength = body.Length;
            response.Content.Dispose();
            response.Content = shorter;
            return response;
        }
    }
}
