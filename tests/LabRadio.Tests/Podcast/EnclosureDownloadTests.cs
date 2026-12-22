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
    private const int Cap = 1048576;
    private const string HostStopReason = "http_403";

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
            values[FeedListSettings.Key(2, FeedListSettings.EnclosureHostsField) + ":1"] = "cdn.example");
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
            File.WriteAllBytes(Path.Combine(episodes, new string('c', 64) + ".part"), GeneratedMp3.Build(25));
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

    private static Task<ProgrammeRig> StartWithCapAsync() =>
        ProgrammeRig.StartAsync(adjust: values => values[PodcastSettings.MaxEnclosureBytesKey] = Cap.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static Task<EnclosureOutcome> DownloadAsync(ProgrammeRig rig, EpisodeRecord episode)
    {
        FeedDefinition feed = rig.Services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds.Single(f => f.Role == FeedRole.Podcast);
        return rig.Services.GetRequiredService<EnclosureDownload>().DownloadAsync(feed, episode, TestContext.Current.CancellationToken);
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

    private static void AssertNoPartFile(ProgrammeRig rig)
    {
        string episodes = Path.Combine(rig.Host.StateRoot, "episodes");
        Assert.Empty(Directory.Exists(episodes) ? Directory.EnumerateFiles(episodes, "*.part") : []);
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
