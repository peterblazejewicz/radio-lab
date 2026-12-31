// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// Tests for the two scripts of the newsroom page, which run as they are embedded in the director, with a fake request, clock and page.
/// The first script gets the states from the stream; the second one shows them and says when the connection is lost.
/// </summary>
public sealed class PageScriptTests
{
    private const string Source = "source.js";
    private const string Display = "page.js";
    private const string PageRoute = "/page/newsroom";
    private const string RunStarted = """{"type":"RUN_STARTED","threadId":"t","runId":"r"}""";
    private const string RunError = """{"type":"RUN_ERROR","message":"The agent failed."}""";

    /// <summary>The most milliseconds without an event that are no loss.</summary>
    private const int LongestSilence = 29_999;

    /// <summary>The milliseconds from a loss to the next try.</summary>
    private const int RetryDelay = 5_000;

    /// <summary>The script opens the stream once, with an empty JSON object; the browser adds the cookie by itself.</summary>
    [Fact]
    public void Source_Start_OpensTheStreamOnce()
    {
        // Arrange & Act
        using Watch watch = new();

        // Assert
        FakeBrowser.FakeRequest request = Assert.Single(watch.Browser.Requests);
        Assert.Equal(("/newsroom", "POST", "application/json", "{}"), (request.Url, request.Method, request.ContentType, request.Body));
        Assert.Empty(watch.Names);
        Assert.Equal(0, watch.Losses);
    }

    /// <summary>Each snapshot reaches the page with its six fields, in order, also when more than one event comes in one part. No other event does.</summary>
    [Fact]
    public void Source_EventsInOnePart_GivesEachSnapshotInOrder()
    {
        // Arrange
        using Watch watch = new();
        watch.Request.Answer();

        // Act
        watch.Request.Send(Event(RunStarted) + Snapshot("first") + Event("""{"type":"STATE_DELTA","delta":[],"snapshot":{"personas":[{"name":"wrong"}]}}""") + Snapshot("second") + Snapshot("third"));

        // Assert
        Assert.Equal(["first", "second", "third"], watch.Names);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"id":"voice","name":"third","state":"working","started_at":"2026-12-29T05:20:00+00:00","count":7,"block":"2026-12-29T0700"}]"""), watch.States[^1]));
        Assert.Equal(0, watch.Losses);
    }

    /// <summary>
    /// An event that comes in two parts reaches the page once and whole, wherever it is cut: inside a character of more than one byte and
    /// between the two characters of a line end too. It does not reach the page before its last line has ended.
    /// </summary>
    /// <param name="lineEnd">The line end of the stream.</param>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Source_EventCutInTwoParts_GivesItOnceAndWhole(string lineEnd)
    {
        // Arrange
        const string Name = "\u732b \u00e9 \U0001f4fb";
        byte[] bytes = Encoding.UTF8.GetBytes(Snapshot(Name).ReplaceLineEndings(lineEnd));
        using Watch watch = new();
        watch.Request.Answer();
        List<int> early = [];

        // Act
        for (int cut = 1; cut < bytes.Length; cut++)
        {
            watch.Request.Send(bytes[..cut]);
            if (watch.Names.Count != cut - 1)
            {
                early.Add(cut);
            }

            watch.Request.Send(bytes[cut..]);
        }

        // Assert
        Assert.Empty(early);
        Assert.Equal(Enumerable.Repeat(Name, bytes.Length - 1), watch.Names);
        Assert.Equal(0, watch.Losses);
    }

    /// <summary>The data of an event can stand on more than one line, between lines of other fields and comments, which are left out.</summary>
    [Fact]
    public void Source_EventWithOtherLines_ReadsItsDataOnly()
    {
        // Arrange
        using Watch watch = new();
        watch.Request.Answer();

        // Act
        watch.Request.Send(": a comment\nevent: message\nid: 1\ndata:{\"type\":\"STATE_SNAPSHOT\",\ndata: \"snapshot\":{\"personas\":[{\"name\":\"whole\"}]}}\nretry: 1\n\n");

        // Assert
        Assert.Equal("whole", Assert.Single(watch.Names));
    }

    /// <summary>
    /// After 30 s without an event the connection counts as lost, not 1 ms before: from the request on while there is no answer or no event
    /// yet, and later from the last event on. A part of an event and a comment are no event. The old request is ended then.
    /// </summary>
    /// <param name="sign">What came at 10 s.</param>
    /// <param name="isEvent">Whether that is an event.</param>
    [Theory]
    [InlineData("no_answer", false)]
    [InlineData("no_event", false)]
    [InlineData("half_an_event", false)]
    [InlineData("comment", false)]
    [InlineData("run_started", true)]
    [InlineData("snapshot", true)]
    public void Source_NoEventFor30Seconds_ReportsALossAndEndsTheRequest(string sign, bool isEvent)
    {
        // Arrange
        const int Before = 10_000;
        using Watch watch = new();
        FakeBrowser.FakeRequest request = watch.Request;
        watch.Browser.Advance(Before);
        if (sign != "no_answer")
        {
            request.Answer();
            request.Send(sign switch
            {
                "half_an_event" => Snapshot("half")[..^1],
                "comment" => ": still here\n\n",
                "run_started" => Event(RunStarted),
                "snapshot" => Snapshot("whole"),
                _ => string.Empty,
            });
        }

        // Act
        watch.Browser.Advance(LongestSilence - (isEvent ? 0 : Before));
        (int Losses, bool IsOpen) before = (watch.Losses, request.IsOpen);
        watch.Browser.Advance(1);

        // Assert
        Assert.Equal((0, true), before);
        Assert.Equal((1, false), (watch.Losses, request.IsOpen));
        Assert.Single(watch.Browser.Requests);
    }

    /// <summary>
    /// Every other end of the stream is a loss at once, and what follows it in the same part is not read. The next try comes 5 s later, not
    /// 1 ms before, when the old request has ended; its states reach the page again, and its silence is measured from its own start.
    /// </summary>
    /// <param name="end">How the stream ends.</param>
    [Theory]
    [InlineData("director_does_not_answer")]
    [InlineData("connection_breaks")]
    [InlineData("stream_ends")]
    [InlineData("run_error")]
    [InlineData("no_free_place")]
    [InlineData("not_json")]
    public void Source_StreamEnds_ReportsOneLossAndTriesAgainAfter5Seconds(string end)
    {
        // Arrange
        using Watch watch = new();
        FakeBrowser.FakeRequest first = watch.Request;
        watch.Browser.Advance(1_000);

        // Act
        switch (end)
        {
            case "director_does_not_answer":
                first.Break();
                break;
            case "no_free_place":
                first.Answer(429);
                break;
            default:
                first.Answer();
                first.Send(Event(RunStarted));
                break;
        }

        switch (end)
        {
            case "connection_breaks":
                first.Break();
                break;
            case "stream_ends":
                first.End();
                break;
            case "run_error":
                first.Send(Event(RunError) + Snapshot("late"));
                break;
            case "not_json":
                first.Send(Event("{") + Snapshot("late"));
                break;
        }

        (int Losses, bool IsOpen) atTheEnd = (watch.Losses, first.IsOpen);
        watch.Browser.Advance(RetryDelay - 1);
        int requestsBefore = watch.Browser.Requests.Count;
        watch.Browser.Advance(1);
        FakeBrowser.FakeRequest second = watch.Request;
        watch.Browser.Advance(LongestSilence);
        second.Answer();
        second.Send(Snapshot("again"));

        // Assert
        Assert.Equal((1, false), atTheEnd);
        Assert.Equal(1, requestsBefore);
        Assert.Equal(2, watch.Browser.Requests.Count);
        Assert.Equal("again", Assert.Single(watch.Names));
        Assert.Equal((1, true), (watch.Losses, second.IsOpen));
        Assert.Null(watch.Browser.WentTo);
    }

    /// <summary>
    /// A callback that fails on the states, for example that of a page which is older than the director, is a loss too: one, with the next
    /// try 5 s later, and the error is in the console.
    /// </summary>
    [Fact]
    public void Source_CallbackThrows_ReportsOneLossAndTheErrorAndTriesAgainAfter5Seconds()
    {
        // Arrange
        using Watch watch = new("""() => { throw new Error("unknown persona"); }""");
        FakeBrowser.FakeRequest first = watch.Request;
        first.Answer();

        // Act
        first.Send(Snapshot("first"));
        (int Losses, bool IsOpen) atTheError = (watch.Losses, first.IsOpen);
        watch.Browser.Advance(RetryDelay - 1);
        int requestsBefore = watch.Browser.Requests.Count;
        watch.Browser.Advance(1);

        // Assert
        Assert.Equal((1, false), atTheError);
        Assert.Equal(1, requestsBefore);
        Assert.Equal(2, watch.Browser.Requests.Count);
        Assert.Equal("Error: unknown persona", Assert.Single(watch.Browser.Errors));
    }

    /// <summary>The script says whether a try failed because all places of the stream are taken, which status 429 says.</summary>
    /// <param name="status">The status of the answer, or 0 for none.</param>
    /// <param name="taken">What the callback of the loss gets.</param>
    [Theory]
    [InlineData(429, "true")]
    [InlineData(500, "false")]
    [InlineData(0, "false")]
    public void Source_TryFails_SaysWhetherAllPlacesAreTaken(int status, string taken)
    {
        // Arrange
        using Watch watch = new();

        // Act
        if (status == 0)
        {
            watch.Request.Break();
        }
        else
        {
            watch.Request.Answer(status);
        }

        // Assert
        Assert.Equal([taken], watch.Taken);
    }

    /// <summary>A lost connection leaves no timer of its silence behind: only that of the next try runs.</summary>
    [Fact]
    public void Source_Loss_LeavesOnlyTheTimerOfTheNextTry()
    {
        // Arrange
        using Watch watch = new();

        // Act
        watch.Request.Break();

        // Assert
        Assert.Equal((1, 1), (watch.Losses, watch.Browser.OpenTimers));
    }

    /// <summary>While the director is away, the script tries every 5 s, with one request at a time.</summary>
    [Fact]
    public void Source_DirectorStaysAway_TriesEvery5Seconds()
    {
        // Arrange
        using Watch watch = new();

        // Act
        List<(int Requests, int Open)> tries = [];
        for (int i = 0; i < 4; i++)
        {
            watch.Request.Break();
            watch.Browser.Advance(RetryDelay);
            tries.Add((watch.Browser.Requests.Count, watch.Browser.Requests.Count(r => r.IsOpen)));
        }

        // Assert
        Assert.Equal([(2, 1), (3, 1), (4, 1), (5, 1)], tries);
        Assert.Equal(4, watch.Losses);
    }

    /// <summary>When the sign-in has expired, the page goes to the sign-in form: that is no loss, and there is no other try.</summary>
    /// <param name="earlier">Whether an earlier stream of the page has ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_Unauthorized_GoesToTheSignIn(bool earlier)
    {
        // Arrange
        using Watch watch = new();
        if (earlier)
        {
            watch.Request.Answer();
            watch.Request.End();
            watch.Browser.Advance(RetryDelay);
        }

        int losses = watch.Losses;
        int requests = watch.Browser.Requests.Count;

        // Act
        watch.Request.Answer(401);
        watch.Browser.Advance(60_000);

        // Assert
        Assert.Equal("/page/sign-in", watch.Browser.WentTo);
        Assert.Equal(losses, watch.Losses);
        Assert.Equal(requests, watch.Browser.Requests.Count);
        Assert.False(watch.Request.IsOpen);
    }

    /// <summary>
    /// The page shows the state as a word, the count, and the start in the time zone of the programme, here nine hours ahead: on the next
    /// day, and at midnight as hour 0. A persona that has not started says so. The texts of a state are no markup.
    /// </summary>
    [Fact]
    public async Task Display_NewStates_ShowsStateStartAndCountAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(adjust: v => v["LabRadio:Programme:TimeZone"] = "Asia/Tokyo");
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        Feed feed = Feed.Start(browser);

        // Act
        feed.States(
            ("feed_intake", "done", "2026-12-29T05:20:59+00:00", 42),
            ("item_filter", "working", "2026-12-31T15:00:00+00:00", 0),
            ("news_writing", "waiting", null, 0),
            ("voice", "<b>failed</b>", "2026-12-29T23:59:00.1234567+00:00", 1));

        // Assert
        Assert.Equal("State: done. Started: 2026-12-29 14:20. Count: 42.", Shown(page, "feed_intake"));
        Assert.Equal("State: working. Started: 2027-01-01 00:00. Count: 0.", Shown(page, "item_filter"));
        Assert.Equal("State: waiting. Started: not yet. Count: 0.", Shown(page, "news_writing"));
        Assert.Equal("State: <b>failed</b>. Started: 2026-12-30 08:59. Count: 1.", Shown(page, "voice"));
    }

    /// <summary>
    /// The page shows the block that a persona works or last worked for: its planned start, which the id names in local time already, so the time
    /// zone of the page does not move it, or the words for a development run. For no block it shows nothing, also after another one.
    /// </summary>
    /// <param name="block">The id of the block.</param>
    /// <param name="shown">What follows the count.</param>
    [Theory]
    [InlineData("2026-12-29T0700", " Block: 2026-12-29 07:00.")]
    [InlineData("2026-12-29T2345", " Block: 2026-12-29 23:45.")]
    [InlineData("2026-12-29.1", " Block: development run.")]
    [InlineData("2026-12-29.12", " Block: development run.")]
    [InlineData("", "")]
    public async Task Display_BlockOfAPersona_ShowsItsStartOrTheRunAsync(string block, string shown)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(adjust: v => v["LabRadio:Programme:TimeZone"] = "Asia/Tokyo");
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        Feed feed = Feed.Start(browser);
        feed.State("voice", "2026-12-28T0600");

        // Act
        feed.State("voice", block);

        // Assert
        Assert.Equal("State: working. Started: 2026-12-29 14:20. Count: 7." + shown, Shown(page, "voice"));
    }

    /// <summary>Later states replace the shown ones, a start that is gone among them.</summary>
    [Fact]
    public async Task Display_LaterStates_ReplaceTheEarlierOnesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        Feed feed = Feed.Start(browser);
        feed.States(("voice", "done", "2026-12-29T05:20:00+00:00", 42));

        // Act
        feed.States(("voice", "waiting", null, 0));

        // Assert
        Assert.Equal("State: waiting. Started: not yet. Count: 0.", Shown(page, "voice"));
    }

    /// <summary>
    /// A loss is said in words, and each of the 16 states is marked as old; what the page showed stays. New states take the marks away and
    /// say that the page is connected.
    /// </summary>
    [Fact]
    public async Task Display_Loss_MarksTheStatesAsOldUntilNewOnesComeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        Feed feed = Feed.Start(browser);
        (string, string, string?, int)[] states = [.. Enum.GetValues<PersonaId>().Select(id => (RecordJson.NameOf(id), "done", (string?)"2026-12-29T05:20:00+00:00", 3))];
        feed.States(states);
        string[] before = ShownStates(page);

        // Act
        feed.Lose();
        (string Connection, string[] States) lost = (Connection(page).Value, ShownStates(page));
        feed.States(states);

        // Assert
        Assert.Equal("Connection lost. The states are old. The page connects again by itself.", lost.Connection);
        Assert.Equal(Enumerable.Repeat("State: done (old). Started: 2026-12-29 05:20. Count: 3.", 16), lost.States);
        Assert.Equal(Enumerable.Repeat("State: done. Started: 2026-12-29 05:20. Count: 3.", 16), before);
        Assert.Equal(before, ShownStates(page));
        Assert.Equal("Connected.", Connection(page).Value);
    }

    /// <summary>
    /// A screen reader reads the line of the connection each time a script writes it. So it is written when the connection comes or goes,
    /// not with each change of the states and not with each try that fails.
    /// </summary>
    [Fact]
    public async Task Display_RepeatedStatesAndLosses_WritesTheConnectionOnceEachAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        Feed feed = Feed.Start(browser);
        List<string> written = [];
        XElement connection = Connection(page);
        connection.Changed += (_, change) =>
        {
            if (change.ObjectChange == XObjectChange.Add)
            {
                written.Add(connection.Value);
            }
        };

        // Act
        feed.States(("voice", "working", "2026-12-29T05:20:00+00:00", 1));
        feed.States(("voice", "working", "2026-12-29T05:20:00+00:00", 2));
        feed.Lose();
        feed.Lose();
        feed.States(("voice", "done", "2026-12-29T05:20:00+00:00", 2));

        // Assert
        Assert.Equal(["Connected.", "Connection lost. The states are old. The page connects again by itself.", "Connected."], written);
        Assert.Equal("status", connection.Attribute("role")?.Value);
    }

    /// <summary>
    /// Both scripts with the page and the stream of a real director: the request of the script opens the stream, its bytes reach the page as
    /// they come, and the page shows the present states.
    /// </summary>
    [Fact]
    public async Task Scripts_StreamOfTheDirector_ShowThePresentStatesAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        using PersonaWork work = host.Services.GetRequiredService<NewsroomStatus>().For("2026-12-15T0700").Begin(PersonaId.Playout);
        work.Add(12);
        string cookie = await LanPageRig.CookieAsync(host);
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        browser.Run((Source, Script(Source)), (Display, Script(Display)));
        FakeBrowser.FakeRequest request = Assert.Single(browser.Requests);
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host, cookie, request.Body);
        Stream body = await stream.Response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);

        // Act
        request.Answer((int)stream.Response.StatusCode);
        byte[] buffer = new byte[256];
        string sent = string.Empty;
        while (!sent.Contains("STATE_SNAPSHOT", StringComparison.Ordinal) || !sent.EndsWith("\n\n", StringComparison.Ordinal))
        {
            int read = await body.ReadAsync(buffer, TestContext.Current.CancellationToken);
            Assert.NotEqual(0, read);
            request.Send(buffer[..read]);
            sent += Encoding.UTF8.GetString(buffer, 0, read);
        }

        // Assert
        Assert.Equal("Connected.", Connection(page).Value);
        Assert.Equal("State: working. Started: 2026-12-15 06:00. Count: 12. Block: 2026-12-15 07:00.", Shown(page, "playout"));
        Assert.Equal(15, ShownStates(page).Count(s => s == "State: waiting. Started: not yet. Count: 0."));
    }

    /// <summary>
    /// With eight streams of a real director open, the page of a ninth client says that all places are taken, and it tries again 5 s later,
    /// not 1 ms before. When that try gets a stream, the page is connected.
    /// </summary>
    [Fact]
    public async Task Scripts_NinthClient_SaysThatAllPlacesAreTakenAndTriesAgainAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        NewsroomStream[] open = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => NewsroomStream.OpenAsync(host)));
        string cookie = await LanPageRig.CookieAsync(host);
        XDocument page = await NewsroomPageAsync(host);
        using FakeBrowser browser = new(page);
        browser.Run((Source, Script(Source)), (Display, Script(Display)));
        FakeBrowser.FakeRequest request = Assert.Single(browser.Requests);
        using NewsroomStream ninth = await NewsroomStream.OpenAsync(host, cookie, request.Body);

        // Act
        request.Answer((int)ninth.Response.StatusCode);
        string said = Connection(page).Value;
        browser.Advance(RetryDelay - 1);
        int requestsBefore = browser.Requests.Count;
        browser.Advance(1);
        browser.Requests[^1].Answer();
        browser.Requests[^1].Send(Snapshot("voice"));
        foreach (NewsroomStream stream in open)
        {
            stream.Dispose();
        }

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, ninth.Response.StatusCode);
        Assert.Equal("All places are taken.", said);
        Assert.Equal((1, 2), (requestsBefore, browser.Requests.Count));
        Assert.Equal("Connected.", Connection(page).Value);
    }

    private static string Event(string json) => $"data: {json}\n\n";

    private static string Snapshot(string name) =>
        Event("""{"type":"STATE_SNAPSHOT","snapshot":{"personas":[{"id":"voice","name":"NAME","state":"working","started_at":"2026-12-29T05:20:00+00:00","count":7,"block":"2026-12-29T0700"}]}}""".Replace("NAME", name, StringComparison.Ordinal));

    private static string Script(string name)
    {
        using Stream? file = typeof(DirectorApp).Assembly.GetManifestResourceStream("LabRadio.Director.Host.Newsroom.Page." + name);
        Assert.True(file is not null, $"The director has no script {name}.");
        using StreamReader reader = new(file);
        return reader.ReadToEnd();
    }

    private static async Task<XDocument> NewsroomPageAsync(DirectorTestHost host)
    {
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, PageRoute, await LanPageRig.CookieAsync(host).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return XDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    private static XElement Connection(XDocument page) => page.Descendants().Single(e => e.Attribute("id")?.Value == "connection");

    /// <summary>The line of one persona as a reader sees it, without what is hidden.</summary>
    private static string Shown(XDocument page, string persona) => ShownLine(LanPageRig.With(page, "data-persona").Single(e => e.Attribute("data-persona")!.Value == persona));

    private static string[] ShownStates(XDocument page) => [.. LanPageRig.With(page, "data-persona").Select(ShownLine)];

    private static string ShownLine(XElement persona) => string.Concat(
        persona.Element("p")!.DescendantNodes().OfType<XText>().Where(t => !t.Ancestors().Any(a => a.Attribute("hidden") is not null)).Select(t => t.Value));

    /// <summary>The first script with a page that only keeps what it is given.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly List<JsonArray> _states = [];
        private readonly List<string> _taken = [];

        public Watch(string onStates = "(personas) => give(JSON.stringify(personas))")
        {
            this.Browser.Provide("give", json => this._states.Add(JsonNode.Parse(json)!.AsArray()));
            this.Browser.Provide("lose", taken =>
            {
                this.Losses++;
                this._taken.Add(taken);
            });
            this.Browser.Run((Source, Script(Source)), (Display, $$"""
                import { watchNewsroom } from "./source.js";
                watchNewsroom({{onStates}}, (taken) => lose(String(taken)));
                """));
        }

        public FakeBrowser Browser { get; } = new();

        /// <summary>Gets the newest request.</summary>
        public FakeBrowser.FakeRequest Request => this.Browser.Requests[^1];

        public IReadOnlyList<JsonArray> States => this._states;

        /// <summary>Gets the name of the first persona of each list of states.</summary>
        public IReadOnlyList<string> Names => [.. this._states.Select(s => (string)s[0]!["name"]!)];

        public int Losses { get; private set; }

        /// <summary>Gets what each loss said of the places.</summary>
        public IReadOnlyList<string> Taken => this._taken;

        public void Dispose() => this.Browser.Dispose();
    }

    /// <summary>
    /// The second script with another source in the place of the first one. It gives what the test gives it, and has nothing but the one
    /// function with its two callbacks, so the page works with any part that has that function.
    /// </summary>
    private sealed class Feed
    {
        private readonly FakeBrowser _browser;

        private Feed(FakeBrowser browser) => this._browser = browser;

        public static Feed Start(FakeBrowser browser)
        {
            browser.Run((Source, """
                export function watchNewsroom(...callbacks) {
                    const [onStates, onLost] = callbacks;
                    if (callbacks.length !== 2) {
                        throw new Error(`${callbacks.length} callbacks`);
                    }

                    globalThis.giveStates = (json) => onStates(JSON.parse(json));
                    globalThis.lose = onLost;
                }
                """), (Display, Script(Display)));
            Assert.Empty(browser.Requests);
            return new Feed(browser);
        }

        public void States(params (string Id, string State, string? StartedAt, int Count)[] personas) => this._browser.Call(
            "giveStates",
            new JsonArray([.. personas.Select(p => new JsonObject { ["id"] = p.Id, ["name"] = "other", ["state"] = p.State, ["started_at"] = p.StartedAt, ["count"] = p.Count, ["block"] = "" })]).ToJsonString());

        /// <summary>One persona that works since 05:20 UTC with a count of 7.</summary>
        public void State(string id, string block) => this._browser.Call(
            "giveStates",
            new JsonArray(new JsonObject { ["id"] = id, ["name"] = "other", ["state"] = "working", ["started_at"] = "2026-12-29T05:20:00+00:00", ["count"] = 7, ["block"] = block }).ToJsonString());

        public void Lose() => this._browser.Call("lose");
    }
}
