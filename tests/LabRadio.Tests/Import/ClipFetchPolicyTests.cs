// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the clip fetch policy against the fake clip server on the fake clock: one test per fetch rule.</summary>
public sealed class ClipFetchPolicyTests
{
    private const string Robots = "/robots.txt";
    private const string Clip1 = "/audio/download/9200001";
    private const string Clip2 = "/audio/download/9200002";
    private const string Clip3 = "/audio/download/9200006";
    private const string Clip4 = "/audio/download/9200009";
    private const string Clip5 = "/audio/download/9200010";
    private const string Clip6 = "/audio/download/9200012";
    private const string Clip7 = "/audio/download/9200013";
    private const string InfoUrlKey = "LabRadio:Import:InfoUrl";
    private const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";
    private const string FetchState = "import/fetch/127.0.0.1.json";
    private const int StoppedExitCode = 69;
    private const int RobotsExitCode = 75;
    private static readonly string[] s_clips = [Clip1, Clip2, Clip3, Clip4, Clip5, Clip6, Clip7];
    private static readonly TimeSpan s_floor = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_day = TimeSpan.FromHours(24);

    /// <summary>Every request, robots.txt and a redirect hop included, carries the radio's User-Agent, with no comment when the info URL is unset, and no <c>Accept-Encoding</c>.</summary>
    /// <param name="infoUrl">The info URL, or null.</param>
    /// <param name="expected">The User-Agent.</param>
    [Theory]
    [InlineData(null, "LabRadio/1.0.0")]
    [InlineData("https://info.example/radio", "LabRadio/1.0.0 (+https://info.example/radio)")]
    public async Task Run_EveryRequest_CarriesTheUserAgentAsync(string? infoUrl, string expected)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[InfoUrlKey] = infoUrl;
        rig.Server.Script(Clip1, ClipAnswer.Redirect("/hop/9200001"));
        rig.Server.Script("/hop/9200001", ClipAnswer.Clip());

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal([Robots, Clip1, "/hop/9200001", Clip2], rig.Server.Requests.Take(4).Select(r => r.Path));
        Assert.All(rig.Server.Requests, r => Assert.Equal(expected, r.Header("user-agent")));
        Assert.All(rig.Server.Requests, r => Assert.Null(r.Header("accept-encoding")));
    }

    /// <summary>Each of 2 runs requests robots.txt before its first clip request.</summary>
    [Fact]
    public async Task Run_TwoRuns_EachReadsRobotsBeforeItsFirstClipAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip7, ClipAnswer.Status(404));
        await rig.RunAsync();
        int first = rig.Server.Requests.Count;

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal(Robots, rig.Server.Requests[0].Path);
        Assert.Equal([Robots, Clip7], rig.Server.Requests.Skip(first).Select(r => r.Path));
    }

    /// <summary>Once 24 h have passed since the read, robots.txt is read again before the next clip request.</summary>
    [Fact]
    public async Task Run_PastTwentyFourHours_ReadsRobotsAgainBeforeTheNextClipAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal([Robots, Clip1, Robots, Clip2], requests.Take(4).Select(r => r.Path));
        Assert.True(requests[2].Start - requests[0].Start >= s_day);
    }

    /// <summary>A robots.txt that answers 503 when it is read again after 24 h ends the run with exit 75 and no further clip request, and the pairs after the first get no clip record.</summary>
    [Fact]
    public async Task Run_RobotsUnreachableOnTheReread_EndsTheRunWithExit75Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text(FakeClipServer.DefaultRobots), ClipAnswer.Status(503));
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots, Clip1, Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("robots_unreachable", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
        Assert.Equal([9200001L], result.Events("clip").Select(r => r.GetProperty("audio_id").GetInt64()));
    }

    /// <summary>A robots.txt that answers 403 when it is read again after 24 h ends the run with exit 69 and <c>http_403</c>, and the pairs after the first get no clip record.</summary>
    [Fact]
    public async Task Run_RobotsForbiddenOnTheReread_EndsTheRunWithExit69Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text(FakeClipServer.DefaultRobots), ClipAnswer.Status(403));
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.Equal([Robots, Clip1, Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("http_403", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
        Assert.Equal([9200001L], result.Events("clip").Select(r => r.GetProperty("audio_id").GetInt64()));
    }

    /// <summary>A robots.txt that disallows the clip path when it is read again after 24 h fails each remaining clip as <c>robots_disallowed</c> with no request.</summary>
    [Fact]
    public async Task Run_RobotsDisallowsOnTheReread_SendsNoFurtherClipRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text(FakeClipServer.DefaultRobots), ClipAnswer.Text("User-agent: *\nDisallow: /audio/download/\n"));
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Robots, Clip1, Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.All([9200002L, 9200006L, 9200009L, 9200010L, 9200012L, 9200013L], id => Assert.Equal("robots_disallowed", result.Clip(id).GetProperty("reason").GetString()));
    }

    /// <summary>The next request time is stored before a request is sent: while the first clip request is held, the fetch state holds its start plus the crawl delay.</summary>
    [Fact]
    public async Task Run_RequestInFlight_StoresTheNextRequestTimeBeforeItAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Clip1, ClipAnswer.Clip() with { Hold = hold.Task });
        Task<ImportResult> run = rig.RunAsync();
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        string state = await File.ReadAllTextAsync(rig.Under(FetchState), TestContext.Current.CancellationToken);
        hold.SetResult();
        await run.ConfigureAwait(true);

        // Assert
        using JsonDocument stored = JsonDocument.Parse(state);
        Assert.Equal("2026-12-18T10:00:16+00:00", stored.RootElement.GetProperty("next_request_at").GetString());
    }

    /// <summary>A <c>Crawl-delay</c> of 2 days is capped at 24 h: the next request starts 24 h after the robots.txt answer.</summary>
    [Fact]
    public async Task Run_CrawlDelayOverADay_SpacesTheRequestsByADayAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nCrawl-delay: 172800\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(s_day, requests[1].Start - requests[0].End!.Value);
        Assert.Equal(86400, result.Events("robots")[0].GetProperty("crawl_delay").GetDouble());
    }

    /// <summary>A <c>Crawl-delay</c> that is not a non-negative number is ignored with one log line: the delay stays at the 8 s floor.</summary>
    [Fact]
    public async Task Run_InvalidCrawlDelay_IsIgnoredWithOneLogLineAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nCrawl-delay: 30s\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(8, Assert.Single(result.Events("robots")).GetProperty("crawl_delay").GetDouble());
        Assert.Single(result.Messages, m => m.Contains("Crawl-delay", StringComparison.Ordinal));
    }

    /// <summary>A clip path that the <c>*</c> group disallows gets 0 requests and the clip fails.</summary>
    [Fact]
    public async Task Run_StarGroupDisallows_SendsNoRequestAndFailsTheClipAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nDisallow: /audio/download/9200001\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Empty(rig.Server.RequestsTo(Clip1));
        Assert.Equal("failed", result.Clip(9200001).GetProperty("result").GetString());
        Assert.Equal("robots_disallowed", result.Clip(9200001).GetProperty("reason").GetString());
        Assert.Single(rig.Server.RequestsTo(Clip2));
    }

    /// <summary>A clip path that the <c>LabRadio</c> group disallows gets 0 requests, though <c>*</c> allows it.</summary>
    [Fact]
    public async Task Run_OwnGroupDisallows_SendsNoRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nAllow: /\n\nUser-agent: LabRadio\nDisallow: /audio/download/9200001\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Empty(rig.Server.RequestsTo(Clip1));
        Assert.Equal("robots_disallowed", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>A <c>Crawl-delay</c> of 3 s, under the 8 s floor, spaces every clip request by 8 s.</summary>
    [Fact]
    public async Task Run_CrawlDelayUnderTheFloor_SpacesEveryRequestByEightSecondsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nCrawl-delay: 3\n"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(8, requests.Count);
        for (int i = 1; i < requests.Count; i++)
        {
            Assert.Equal(s_floor, requests[i].Start - requests[i - 1].End!.Value);
            Assert.Equal(s_floor, requests[i].Start - requests[i - 1].Start);
        }

        Assert.Equal(8, Assert.Single(result.Events("robots")).GetProperty("crawl_delay").GetDouble());
    }

    /// <summary>
    /// Each request starts exactly the crawl delay after the end of the previous response, and no two
    /// starts are closer: a <c>Crawl-delay</c> at or above the 8 s floor.
    /// </summary>
    /// <param name="crawlDelay">The robots.txt value.</param>
    /// <param name="expectedSeconds">The delay in seconds.</param>
    [Theory]
    [InlineData("8", 8)]
    [InlineData("12", 12)]
    public async Task Run_CrawlDelay_SpacesEveryRequestAsync(string crawlDelay, int expectedSeconds)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text($"User-agent: *\nCrawl-delay: {crawlDelay}\n"));
        TimeSpan expected = TimeSpan.FromSeconds(expectedSeconds);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(8, requests.Count);
        for (int i = 1; i < requests.Count; i++)
        {
            Assert.Equal(expected, requests[i].Start - requests[i - 1].End!.Value);
            Assert.Equal(expected, requests[i].Start - requests[i - 1].Start);
        }

        Assert.Equal(expectedSeconds, Assert.Single(result.Events("robots")).GetProperty("crawl_delay").GetDouble());
    }

    /// <summary>Over a run of several clips, some with a redirect hop, at most 1 request is in flight.</summary>
    [Fact]
    public async Task Run_SeveralClips_HasOneRequestInFlightAtMostAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Redirect("/hop/1"));
        rig.Server.Script("/hop/1", ClipAnswer.Clip());
        rig.Server.Script(Clip2, ClipAnswer.Redirect("/hop/2"));
        rig.Server.Script("/hop/2", ClipAnswer.Clip());

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal(10, rig.Server.Requests.Count);
        Assert.Equal(1, rig.Server.MaxInFlight);
    }

    /// <summary>A redirect to an <c>http</c> URL gets 0 requests and the clip fails.</summary>
    [Fact]
    public async Task Run_RedirectToHttp_SendsNoRequestAndFailsTheClipAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Redirect(new Uri(rig.Server.HttpOrigin, Clip1).ToString()));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.DoesNotContain(rig.Server.Requests, r => r.Scheme == "http");
        Assert.Equal("redirect_refused", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>
    /// A redirect to a path that robots.txt disallows gets no request, at the first hop and at a later one: the clip fails as
    /// <c>robots_disallowed</c> with no backoff, so the next clip follows the last request by the crawl delay.
    /// </summary>
    /// <param name="group">The robots.txt group that holds the rule.</param>
    /// <param name="disallowed">The disallowed path.</param>
    /// <param name="followed">The redirects followed before the refused one.</param>
    [Theory]
    [InlineData("*", "/hop/1", 0)]
    [InlineData("LabRadio", "/hop/1", 0)]
    [InlineData("*", "/hop/2?part=1", 1)]
    public async Task Run_RedirectToADisallowedPath_SendsNoRequestForItAsync(string group, string disallowed, int followed)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text($"User-agent: {group}\nDisallow: {disallowed}\n"));
        string[] chain = followed == 0 ? [Clip1] : [Clip1, "/hop/1"];
        rig.Server.Script(Clip1, ClipAnswer.Redirect(followed == 0 ? disallowed : "/hop/1"));
        rig.Server.Script("/hop/1", ClipAnswer.Redirect(disallowed));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal([Robots, .. chain, Clip2], requests.Take(chain.Length + 2).Select(r => r.Path));
        Assert.Equal(TimeSpan.FromSeconds(8), requests[chain.Length + 1].Start - requests[chain.Length].End!.Value);
        JsonElement clip = result.Clip(9200001);
        Assert.Equal("failed", clip.GetProperty("result").GetString());
        Assert.Equal("robots_disallowed", clip.GetProperty("reason").GetString());
        Assert.Equal(302, clip.GetProperty("http_status").GetInt32());
        Assert.Equal("127.0.0.1", clip.GetProperty("final_host").GetString());
        Assert.Equal(followed, clip.GetProperty("hops").GetInt32());
    }

    /// <summary>The rules limit the clip paths only: a redirect of robots.txt itself to a path that the last read disallows is followed.</summary>
    [Fact]
    public async Task Run_RobotsRedirectOnTheReread_IsNotHeldByTheLastRulesAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text("User-agent: *\nDisallow: /moved\n"), ClipAnswer.Redirect("/moved"));
        rig.Server.Script("/moved", ClipAnswer.Text(FakeClipServer.DefaultRobots));
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal([Robots, Clip1, Robots, "/moved", Clip2], rig.Server.Requests.Take(5).Select(r => r.Path));
    }

    /// <summary>A redirect chain longer than the limit is rejected before the hop over the limit.</summary>
    [Fact]
    public async Task Run_ChainOverTheLimit_IsRejectedAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[RedirectLimitKey] = "2";
        rig.Server.Script(Clip1, ClipAnswer.Redirect("/chain/1"));
        rig.Server.Script("/chain/1", ClipAnswer.Redirect("/chain/2"));
        rig.Server.Script("/chain/2", ClipAnswer.Redirect("/chain/3"));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Single(rig.Server.RequestsTo("/chain/2"));
        Assert.Empty(rig.Server.RequestsTo("/chain/3"));
        Assert.Equal("redirect_limit", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>A <c>Content-Length</c> over the cap is refused before the body, and a body without a length is refused once its counted bytes pass the cap.</summary>
    [Fact]
    public async Task Run_BodyOverTheCap_IsRefusedAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        TaskCompletionSource neverSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Clip1, new ClipAnswer(Body: new byte[16], ContentLength: 1048577, HoldBody: neverSent.Task));
        rig.Server.Script(Clip2, new ClipAnswer(Body: new byte[1048577], Chunked: true));

        // Act
        ImportResult result = await rig.RunAsync();
        neverSent.SetResult();

        // Assert
        Assert.Equal("body_too_large", result.Clip(9200001).GetProperty("reason").GetString());
        Assert.Equal("body_too_large", result.Clip(9200002).GetProperty("reason").GetString());
        Assert.Equal("stored", result.Clip(9200006).GetProperty("result").GetString());
    }

    /// <summary>A 200 with <c>text/html</c> is rejected and its type logged.</summary>
    [Fact]
    public async Task Run_NotAudio_IsRejectedAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Clip() with { ContentType = "text/html" });

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        JsonElement clip = result.Clip(9200001);
        Assert.Equal("content_type", clip.GetProperty("reason").GetString());
        Assert.Equal("text/html", clip.GetProperty("content_type").GetString());
        Assert.DoesNotContain(rig.Pool(), r => r.PairId == 9000001);
    }

    /// <summary>A redirect to another host gets 0 requests and the clip fails.</summary>
    [Fact]
    public async Task Run_RedirectToAnotherHost_SendsNoRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        Uri other = new UriBuilder(new Uri(rig.Server.Origin, "/other/9200001")) { Host = "localhost" }.Uri;
        rig.Server.Script(Clip1, ClipAnswer.Redirect(other.ToString()));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Empty(rig.Server.RequestsTo("/other/9200001"));
        Assert.Equal("redirect_refused", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>A <c>Retry-After</c> delta delays the next request by its value; a value below the crawl delay is raised to it.</summary>
    /// <param name="retryAfter">The header value.</param>
    /// <param name="expectedSeconds">The wait after the response in seconds.</param>
    [Theory]
    [InlineData("120", 120)]
    [InlineData("3", 8)]
    public async Task Run_RetryAfterDelta_DelaysTheNextRequestAsync(string retryAfter, int expectedSeconds)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: retryAfter));

        // Act
        await rig.RunAsync();

        // Assert
        ClipRequest failed = Assert.Single(rig.Server.RequestsTo(Clip1));
        ClipRequest next = Assert.Single(rig.Server.RequestsTo(Clip2));
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), next.Start - failed.End!.Value);
    }

    /// <summary>A <c>Retry-After</c> HTTP date delays the next request to that date.</summary>
    [Fact]
    public async Task Run_RetryAfterDate_DelaysTheNextRequestToTheDateAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        DateTimeOffset date = ImportRig.Start + TimeSpan.FromSeconds(300);
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: date.ToString("r", CultureInfo.InvariantCulture)));

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal(date, Assert.Single(rig.Server.RequestsTo(Clip2)).Start);
    }

    /// <summary>A <c>Retry-After</c> of 2 days delays the next request by 24 h.</summary>
    [Fact]
    public async Task Run_RetryAfterOverADay_DelaysTheNextRequestByADayAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, new ClipAnswer(503, RetryAfter: "172800"));

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(Clip1, requests[1].Path);
        Assert.Equal(s_day, requests[2].Start - requests[1].End!.Value);
    }

    /// <summary>
    /// An error with no <c>Retry-After</c> sets the backoff to the larger of the doubled backoff and twice the
    /// delay: 16 s, then 32 s; a success resets it, so the next error waits 16 s again.
    /// </summary>
    [Fact]
    public async Task Run_ErrorsWithoutRetryAfter_DoubleTheBackoffUntilASuccessAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(500));
        rig.Server.Script(Clip2, ClipAnswer.Status(500));
        rig.Server.Script(Clip4, ClipAnswer.Status(500));

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal([Robots, .. s_clips], requests.Select(r => r.Path));
        Assert.Equal(TimeSpan.FromSeconds(16), requests[2].Start - requests[1].End!.Value);
        Assert.Equal(TimeSpan.FromSeconds(32), requests[3].Start - requests[2].End!.Value);
        Assert.Equal(s_floor, requests[4].Start - requests[3].End!.Value);
        Assert.Equal(TimeSpan.FromSeconds(16), requests[5].Start - requests[4].End!.Value);
    }

    /// <summary>The doubled backoff is capped at 24 h.</summary>
    [Fact]
    public async Task Run_BackoffAtTheCap_StaysAtADayAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Under(FetchState))!);
        await File.WriteAllTextAsync(
            rig.Under(FetchState),
            """{"host":"127.0.0.1","stop_reason":null,"next_request_at":"2026-12-18T10:00:00+00:00","backoff_until":null,"backoff":86400}""",
            TestContext.Current.CancellationToken);
        rig.Server.Script(Clip1, ClipAnswer.Status(500));

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(Clip1, requests[1].Path);
        Assert.Equal(s_day, requests[2].Start - requests[1].End!.Value);
    }

    /// <summary>A 403 stores <c>http_403</c>, ends the run with exit 69 and sends nothing more.</summary>
    [Fact]
    public async Task Run_Forbidden_StoresTheStopAndSendsNothingMoreAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(403));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        await AssertStoppedAsync(rig, result, "http_403");
    }

    /// <summary>A 451 stores <c>http_451</c>, ends the run with exit 69 and sends nothing more.</summary>
    [Fact]
    public async Task Run_UnavailableForLegalReasons_StoresTheStopAndSendsNothingMoreAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(451));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        await AssertStoppedAsync(rig, result, "http_451");
    }

    /// <summary>After a 403 a new run reads the stored stop, sends 0 requests and exits 69.</summary>
    [Fact]
    public async Task Run_AfterAStop_SendsNoRequestAndExits69Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(403));
        await rig.RunAsync();
        int before = rig.Server.Requests.Count;

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.Equal(before, rig.Server.Requests.Count);
    }

    /// <summary>
    /// A run that ended after a 500 leaves the next request time, the backoff end and the
    /// backoff in the fetch state, and the next run waits for the later of the two.
    /// </summary>
    [Fact]
    public async Task Run_AfterAnError_KeepsTheSpacingAndTheBackoffAcrossRunsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip7, ClipAnswer.Status(500));
        await rig.RunAsync();
        int before = rig.Server.Requests.Count;

        // Act
        string state = await File.ReadAllTextAsync(rig.Under(FetchState), TestContext.Current.CancellationToken);
        await rig.RunAsync();

        // Assert
        Assert.Equal(
            """{"host":"127.0.0.1","stop_reason":null,"next_request_at":"2026-12-18T10:01:04+00:00","backoff_until":"2026-12-18T10:01:12+00:00","backoff":16,"robots_good_read":{"fetched_at":"2026-12-18T10:00:00+00:00","status":"rules","body":"User-agent: *\nCrawl-delay: 8\nAllow: /\n"},"robots_failed_at":null}""",
            state);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 10, 1, 12, TimeSpan.Zero), rig.Server.Requests[before].Start);
    }

    /// <summary>A robots.txt 404 allows every path: the run fetches its clips and logs robots.txt as unavailable.</summary>
    [Fact]
    public async Task Run_RobotsNotFound_AllowsEveryPathAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(404));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Robots, .. s_clips], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("unavailable", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
    }

    /// <summary>
    /// A 403 for the first robots.txt read ends the run with exit 69 and no clip request: the clip host gets no exception for a host
    /// that serves only audio.
    /// </summary>
    [Fact]
    public async Task Run_RobotsForbiddenOnTheFirstRead_StopsWithNoClipRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(403));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("http_403", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
    }

    /// <summary>
    /// A robots.txt 503 or transport error ends the run with exit 75, requests nothing more and stores a backoff of twice the
    /// crawl delay; only the 503 stores the time of the first failure.
    /// </summary>
    /// <param name="abort">True for a transport error, false for a 503.</param>
    /// <param name="failedAt">The stored time of the first failure, or null.</param>
    [Theory]
    [InlineData(false, "2026-12-18T10:00:00+00:00")]
    [InlineData(true, null)]
    public async Task Run_RobotsUnreachable_EndsTheRunWithExit75Async(bool abort, string? failedAt)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, abort ? new ClipAnswer(Abort: true) : ClipAnswer.Status(503));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("robots_unreachable", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
        Assert.Equal(abort ? "unreachable" : "server_error", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
        using JsonDocument state = JsonDocument.Parse(await File.ReadAllTextAsync(rig.Under(FetchState), TestContext.Current.CancellationToken));
        Assert.Equal("2026-12-18T10:00:16+00:00", state.RootElement.GetProperty("backoff_until").GetString());
        Assert.Equal(failedAt, state.RootElement.GetProperty("robots_failed_at").GetString());
    }

    /// <summary>A <c>Retry-After</c> on a robots.txt read with rules holds the first clip request to its end.</summary>
    [Fact]
    public async Task Run_RobotsRetryAfterOnAGoodRead_HoldsTheFirstClipRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text(FakeClipServer.DefaultRobots) with { RetryAfter = "120" });

        // Act
        await rig.RunAsync();

        // Assert
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(Clip1, requests[1].Path);
        Assert.Equal(TimeSpan.FromSeconds(120), requests[1].Start - requests[0].End!.Value);
    }

    /// <summary>A robots.txt read past the request timeout on the fake clock ends the run with exit 75 and requests nothing more.</summary>
    [Fact]
    public async Task Run_RobotsTimeout_EndsTheRunWithExit75Async()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Robots, ClipAnswer.Text(FakeClipServer.DefaultRobots) with { Hold = hold.Task });
        Task<ImportResult> run = rig.RunAsync();
        await rig.Server.WaitForRequestsAsync(1);

        // Act
        rig.Time.Advance(ImportRig.RequestTimeout);
        ImportResult result = await run.ConfigureAwait(true);
        hold.SetResult();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Single(rig.Server.Requests);
        Assert.Equal("robots_unreachable", Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
    }

    /// <summary>A clip request past the request timeout on the fake clock fails as <c>timeout</c>.</summary>
    [Fact]
    public async Task Run_ClipTimeout_FailsTheClipAsTimeoutAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Clip1, ClipAnswer.Clip() with { Hold = hold.Task });
        Task<ImportResult> run = rig.RunAsync();
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        rig.Time.Advance(ImportRig.RequestTimeout);
        ImportResult result = await run.ConfigureAwait(true);
        hold.SetResult();

        // Assert
        Assert.Equal("failed", result.Clip(9200001).GetProperty("result").GetString());
        Assert.Equal("timeout", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>A clip request whose connection closes with no answer fails as <c>transport</c>.</summary>
    [Fact]
    public async Task Run_ClipTransportError_FailsTheClipAsTransportAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, new ClipAnswer(Abort: true));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal("transport", result.Clip(9200001).GetProperty("reason").GetString());
    }

    /// <summary>After a 403 stop the remaining clips fail as <c>source_stopped</c>, with 0 requests for them.</summary>
    [Fact]
    public async Task Run_AfterAStopInTheRun_FailsTheRemainingClipsAsSourceStoppedAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(403));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal("http_status", result.Clip(9200001).GetProperty("reason").GetString());
        Assert.All([9200002L, 9200006L, 9200009L, 9200010L, 9200012L, 9200013L], id => Assert.Equal("source_stopped", result.Clip(id).GetProperty("reason").GetString()));
        Assert.All(s_clips.Skip(1), path => Assert.Empty(rig.Server.RequestsTo(path)));
    }

    private static async Task AssertStoppedAsync(ImportRig rig, ImportResult result, string expectedReason)
    {
        Assert.Equal(StoppedExitCode, result.ExitCode);
        Assert.Equal([Robots, Clip1], rig.Server.Requests.Select(r => r.Path));
        using JsonDocument state = JsonDocument.Parse(await File.ReadAllTextAsync(rig.Under(FetchState), TestContext.Current.CancellationToken).ConfigureAwait(true));
        Assert.Equal(expectedReason, state.RootElement.GetProperty("stop_reason").GetString());
        Assert.Equal(expectedReason, Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
    }
}
