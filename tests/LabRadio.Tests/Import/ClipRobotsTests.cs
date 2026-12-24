// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Pairs.Import;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the robots.txt replies of the clip import against the fake clip server on the fake clock: one test per case.</summary>
public sealed class ClipRobotsTests
{
    private const string Robots = "/robots.txt";
    private const string Clip1 = "/audio/download/9200001";
    private const string ClipPrefix = "/audio/download/";
    private const string FetchState = "import/fetch/127.0.0.1.json";
    private const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";
    private const int StoppedExitCode = 69;
    private const int RobotsExitCode = 75;
    private const string NoFailure = "null";
    private const string NoGoodRead = "null";
    private const string GoodRead = """{"fetched_at":"2026-12-17T10:00:00+00:00","status":"rules","body":"User-agent: *\nCrawl-delay: 12\nDisallow: /audio/download/9200001\n"}""";
    private const string GoodReadAtTheLimit = """{"fetched_at":"2026-11-18T10:00:00+00:00","status":"rules","body":"User-agent: *\nCrawl-delay: 12\nDisallow: /audio/download/9200001\n"}""";
    private const string GoodReadTooOld = """{"fetched_at":"2026-11-18T09:59:59+00:00","status":"rules","body":"User-agent: *\nCrawl-delay: 12\nDisallow: /audio/download/9200001\n"}""";
    private const string PauseOver = "\"2026-12-17T22:00:00+00:00\"";
    private const string PauseNotOver = "\"2026-12-17T22:00:01+00:00\"";
    private static readonly string[] s_clips =
        ["/audio/download/9200001", "/audio/download/9200002", "/audio/download/9200006", "/audio/download/9200009", "/audio/download/9200010", "/audio/download/9200012", "/audio/download/9200013"];

    /// <summary>A 404 means no robots.txt: every path is fetched, the read is stored as <c>unavailable</c> and the failure period ends.</summary>
    [Fact]
    public async Task Run_RobotsNotFound_AllowsEveryPathAndEndsTheFailurePeriodAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, PauseNotOver);
        rig.Server.Script(Robots, ClipAnswer.Status(404));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Robots, .. s_clips], rig.Server.Requests.Select(r => r.Path));
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("unavailable", robots.GetProperty("status").GetString());
        Assert.Equal(404, robots.GetProperty("http_status").GetInt32());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal("""{"fetched_at":"2026-12-18T10:00:00+00:00","status":"unavailable","body":null}""", state.RootElement.GetProperty("robots_good_read").GetRawText());
        Assert.Equal(JsonValueKind.Null, state.RootElement.GetProperty("robots_failed_at").ValueKind);
    }

    /// <summary>A 429 starts the failure period: within its 12 h nothing but robots.txt is requested, though a good read is stored.</summary>
    [Fact]
    public async Task Run_RobotsTooManyRequestsWithinThePause_RequestsOnlyRobotsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        rig.Server.Script(Robots, ClipAnswer.Status(429));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("server_error", robots.GetProperty("status").GetString());
        Assert.Equal(429, robots.GetProperty("http_status").GetInt32());
        Assert.Equal("2026-12-18T10:00:00+00:00", robots.GetProperty("robots_failed_at").GetString());
        Assert.Equal(JsonValueKind.Null, robots.GetProperty("good_read_at").ValueKind);
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal("2026-12-18T10:00:00+00:00", state.RootElement.GetProperty("robots_failed_at").GetString());
        Assert.Equal(GoodRead, state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    /// <summary>A 503 one second before the end of the 12 h pause requests nothing but robots.txt and keeps the first failure time.</summary>
    [Fact]
    public async Task Run_RobotsServerErrorWithinThePause_RequestsOnlyRobotsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, PauseNotOver);
        rig.Server.Script(Robots, ClipAnswer.Status(503));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("server_error", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal("2026-12-17T22:00:01+00:00", state.RootElement.GetProperty("robots_failed_at").GetString());
    }

    /// <summary>
    /// A 503 at the end of the 12 h pause with a good read exactly 30 days old fetches under the stored rules, their
    /// <c>Crawl-delay</c> and their <c>Disallow</c>, and logs a review record and a console warning before each clip request.
    /// </summary>
    [Fact]
    public async Task Run_RobotsServerErrorAfterThePause_FetchesUnderTheStoredRulesWithAReviewAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodReadAtTheLimit, PauseOver);
        rig.Server.Script(Robots, ClipAnswer.Status(503));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal([Robots, .. s_clips.Skip(1)], requests.Select(r => r.Path));
        Assert.Equal(TimeSpan.FromSeconds(12), requests[3].Start - requests[2].End!.Value);
        Assert.Equal("robots_disallowed", result.Clip(9200001).GetProperty("reason").GetString());
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("stored_rules", robots.GetProperty("status").GetString());
        Assert.Equal(503, robots.GetProperty("http_status").GetInt32());
        Assert.Equal(12, robots.GetProperty("crawl_delay").GetDouble());
        Assert.Equal("2026-11-18T10:00:00+00:00", robots.GetProperty("good_read_at").GetString());
        Assert.Equal("2026-12-17T22:00:00+00:00", robots.GetProperty("robots_failed_at").GetString());
        IReadOnlyList<JsonElement> reviews = result.Events("robots_review");
        Assert.Equal(s_clips.Skip(1), reviews.Select(r => r.GetProperty("path").GetString()));
        Assert.All(reviews, r => Assert.Equal("2026-11-18T10:00:00+00:00", r.GetProperty("good_read_at").GetString()));
        string[] order = [.. result.Log.Select(r => r.GetProperty("event").GetString()!).Where(e => e is "robots_review" or "request").Skip(1)];
        Assert.Equal(Enumerable.Repeat<string[]>(["robots_review", "request"], 6).SelectMany(p => p), order);
        Assert.Single(result.Console, l => l.StartsWith("robots.txt: stored_rules;", StringComparison.Ordinal));
        Assert.Equal(6, result.Console.Count(l => l.Contains("2026-11-18T10:00:00Z", StringComparison.Ordinal) && l.Contains("review", StringComparison.Ordinal)));
    }

    /// <summary>A 503 after the 12 h pause with a good read older than 30 days, or with none, requests nothing but robots.txt.</summary>
    /// <param name="goodRead">The stored good read, as JSON.</param>
    [Theory]
    [InlineData(GoodReadTooOld)]
    [InlineData(NoGoodRead)]
    public async Task Run_RobotsServerErrorWithAnOldOrNoGoodRead_RequestsOnlyRobotsAsync(string goodRead)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, goodRead, PauseOver);
        rig.Server.Script(Robots, ClipAnswer.Status(503));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("server_error", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
        Assert.Empty(result.Events("robots_review"));
    }

    /// <summary>A robots.txt timeout or transport error requests nothing but robots.txt; the stored good read is not used and no failure period starts.</summary>
    /// <param name="timeout">True for a timeout on the fake clock, false for a closed connection.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_RobotsTimeoutOrTransportError_RequestsOnlyRobotsAsync(bool timeout)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Robots, timeout ? ClipAnswer.Text(FakeClipServer.DefaultRobots) with { Hold = hold.Task } : new ClipAnswer(Abort: true));

        // Act
        Task<ImportResult> run = rig.RunAsync();
        if (timeout)
        {
            await rig.Server.WaitForRequestsAsync(1);
            rig.Time.Advance(ImportRig.RequestTimeout);
        }

        ImportResult result = await run.ConfigureAwait(true);
        hold.SetResult();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("unreachable", robots.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, robots.GetProperty("http_status").ValueKind);
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal(JsonValueKind.Null, state.RootElement.GetProperty("robots_failed_at").ValueKind);
        Assert.Equal(GoodRead, state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    /// <summary>
    /// After a restart the first failure time and the good read come from the stored fetch state: a run 12 h after the first
    /// 503 fetches under the stored rules, and its robots record names the stored times.
    /// </summary>
    [Fact]
    public async Task Run_Restart_KeepsTheFirstFailureAndTheGoodReadAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        rig.Server.Script(Robots, ClipAnswer.Status(503), ClipAnswer.Status(503));
        ImportResult first = await rig.RunAsync();
        rig.Time.Advance(TimeSpan.FromHours(12));

        // Act
        ImportResult second = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        JsonElement robots = Assert.Single(second.Events("robots"));
        Assert.Equal("stored_rules", robots.GetProperty("status").GetString());
        Assert.Equal("2026-12-18T10:00:00+00:00", robots.GetProperty("robots_failed_at").GetString());
        Assert.Equal("2026-12-17T10:00:00+00:00", robots.GetProperty("good_read_at").GetString());
        Assert.Empty(rig.Server.RequestsTo(Clip1));
        Assert.Equal("robots_disallowed", second.Clip(9200001).GetProperty("reason").GetString());
        Assert.Equal(6, second.Events("robots_review").Count);
    }

    /// <summary>A robots.txt that allows no fetch ends the run with exit 75; a 403 or 451 on robots.txt ends it with exit 69; nothing more is requested.</summary>
    /// <param name="status">The robots.txt status.</param>
    /// <param name="exitCode">The exit code.</param>
    /// <param name="stopReason">The stop reason of the end record.</param>
    [Theory]
    [InlineData(503, RobotsExitCode, "robots_unreachable")]
    [InlineData(403, StoppedExitCode, "http_403")]
    [InlineData(451, StoppedExitCode, "http_451")]
    public async Task Run_RobotsAllowsNoFetchOrStops_EndsWithItsExitCodeAsync(int status, int exitCode, string stopReason)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(status));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(exitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(stopReason, Assert.Single(result.Events("run_ended")).GetProperty("stop_reason").GetString());
        Assert.Empty(result.Events("clip"));
    }

    /// <summary>A 403 on robots.txt stores <c>http_403</c>: the next run sends 0 requests.</summary>
    [Fact]
    public async Task Run_RobotsForbidden_StopsTheSourceAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(403));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        await AssertStoppedAsync(rig, result, 403, "http_403");
    }

    /// <summary>A 451 on robots.txt stores <c>http_451</c>: the next run sends 0 requests.</summary>
    [Fact]
    public async Task Run_RobotsUnavailableForLegalReasons_StopsTheSourceAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(451));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        await AssertStoppedAsync(rig, result, 451, "http_451");
    }

    /// <summary>A 429 whose <c>Retry-After</c> of 13 h ends after the 12 h pause holds every request, the next robots.txt read included, to its end.</summary>
    [Fact]
    public async Task Run_RobotsRetryAfterPastThePause_HoldsEveryRequestToItsEndAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        rig.Server.Script(Robots, new ClipAnswer(429, RetryAfter: "46800"));
        ImportResult first = await rig.RunAsync();

        // Act
        await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, first.ExitCode);
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(Robots, requests[1].Path);
        Assert.Equal(TimeSpan.FromHours(13), requests[1].Start - requests[0].End!.Value);
    }

    /// <summary>A robots.txt redirect to another host, or a chain over the limit, requests nothing but robots.txt; the stored good read is not used.</summary>
    /// <param name="overLimit">True for a chain over the limit, false for another host.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_RobotsRedirectOffTheHostOrOverTheLimit_RequestsOnlyRobotsAsync(bool overLimit)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        if (overLimit)
        {
            rig.Settings[RedirectLimitKey] = "2";
            rig.Server.Script(Robots, ClipAnswer.Redirect("/chain/1"));
            rig.Server.Script("/chain/1", ClipAnswer.Redirect("/chain/2"));
            rig.Server.Script("/chain/2", ClipAnswer.Redirect("/chain/3"));
        }
        else
        {
            Uri other = new UriBuilder(new Uri(rig.Server.Origin, Robots)) { Host = "localhost" }.Uri;
            rig.Server.Script(Robots, ClipAnswer.Redirect(other.ToString()));
        }

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.DoesNotContain(rig.Server.Requests, r => r.Path.StartsWith(ClipPrefix, StringComparison.Ordinal) || r.Path == "/chain/3");
        Assert.Equal(overLimit ? 3 : 1, rig.Server.Requests.Count);
        Assert.Equal("unreachable", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal(GoodRead, state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    /// <summary>A 204 with an empty body is a read with no restrictions: every path is fetched, and the read is stored with an empty body.</summary>
    [Fact]
    public async Task Run_RobotsNoContent_AllowsEveryPathAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Status(204));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Robots, .. s_clips], rig.Server.Requests.Select(r => r.Path));
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("rules", robots.GetProperty("status").GetString());
        Assert.Equal(8, robots.GetProperty("crawl_delay").GetDouble());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal("""{"fetched_at":"2026-12-18T10:00:00+00:00","status":"rules","body":""}""", state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    /// <summary>A robots.txt body over the size cap requests nothing but robots.txt; the stored good read is not used.</summary>
    [Fact]
    public async Task Run_RobotsBodyOverTheCap_RequestsOnlyRobotsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        rig.Server.Script(Robots, ClipAnswer.Text(new string('#', 1048577)));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("unreachable", Assert.Single(result.Events("robots")).GetProperty("status").GetString());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal(GoodRead, state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    /// <summary>A robots.txt answer with a 1xx status requests nothing but robots.txt; the stored good read is not used.</summary>
    [Fact]
    public async Task Run_RobotsInformationalStatus_RequestsOnlyRobotsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await WriteStateAsync(rig, GoodRead, NoFailure);
        rig.ConfigureServices = services => services.AddHttpClient(ImportApp.HttpClientName).AddHttpMessageHandler(() => new ContinueHandler());

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        JsonElement request = Assert.Single(result.Events("request"));
        Assert.Equal(Robots, request.GetProperty("path").GetString());
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("unreachable", robots.GetProperty("status").GetString());
        Assert.Equal(100, robots.GetProperty("http_status").GetInt32());
        using JsonDocument state = await ReadStateAsync(rig);
        Assert.Equal(GoodRead, state.RootElement.GetProperty("robots_good_read").GetRawText());
    }

    private static async Task WriteStateAsync(ImportRig rig, string goodRead, string failedAt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Under(FetchState))!);
        await File.WriteAllTextAsync(
            rig.Under(FetchState),
            $$"""{"host":"127.0.0.1","stop_reason":null,"next_request_at":"2026-12-18T10:00:00+00:00","backoff_until":null,"backoff":0,"robots_good_read":{{goodRead}},"robots_failed_at":{{failedAt}}}""",
            TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private static async Task<JsonDocument> ReadStateAsync(ImportRig rig) =>
        JsonDocument.Parse(await File.ReadAllTextAsync(rig.Under(FetchState), TestContext.Current.CancellationToken).ConfigureAwait(true));

    private static async Task AssertStoppedAsync(ImportRig rig, ImportResult result, int status, string expectedReason)
    {
        Assert.Equal(StoppedExitCode, result.ExitCode);
        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal("stopped", robots.GetProperty("status").GetString());
        Assert.Equal(status, robots.GetProperty("http_status").GetInt32());
        using JsonDocument state = await ReadStateAsync(rig).ConfigureAwait(true);
        Assert.Equal(expectedReason, state.RootElement.GetProperty("stop_reason").GetString());
        ImportResult next = await rig.RunAsync().ConfigureAwait(true);
        Assert.Equal(StoppedExitCode, next.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
    }

    /// <summary>Answers every robots.txt request with a status 100 and no body, which the clip server cannot send as a final answer.</summary>
    private sealed class ContinueHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri?.AbsolutePath == Robots ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Continue)) : base.SendAsync(request, cancellationToken);
    }
}
