// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Pairs.Import;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the import of recorded stories from a hand-written list, against a fake server that answers for every host.</summary>
public sealed class StoryImportTests
{
    private const string One = "one.example";
    private const string Two = "two.example";
    private const string Robots = "/robots.txt";
    private const string StoriesFile = "stories/stories.jsonl";
    private const int StoppedExitCode = 69;
    private const int RobotsExitCode = 75;
    private const int ConfigExitCode = 78;
    private const int InterruptedExitCode = 130;
    private const int Precision = 9;
    private static readonly string[] s_quiet = ["-nostdin", "-hide_banner", "-nostats", "-loglevel", "error"];

    /// <summary>A recording of 1,000 s is stored whole: neither its audio nor the output of its measure is cut. Its line has every field.</summary>
    [Fact]
    public async Task Run_RecordingLongerThanAMinute_IsStoredWholeAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        rig.Runner.Script(SourceName(rig, "story-01", One), new ClipScript(SampleRate: 1000, Before: ClipScript.Frames(10_000), After: ClipScript.Frames(10_000), Samples: 1_000_000));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        JsonElement story = Assert.Single(Stories(rig));
        Assert.Equal(["id", "title", "title_en", "audio_key", "seconds", "source", "credit", "licence"], story.EnumerateObject().Select(p => p.Name));
        Assert.Equal("story-01", story.GetProperty("id").GetString());
        Assert.Equal("つくりばなし story-01", story.GetProperty("title").GetString());
        Assert.Equal("Invented tale story-01", story.GetProperty("title_en").GetString());
        Assert.Equal(1_000_001 / 1000.0, story.GetProperty("seconds").GetDouble(), Precision);
        Assert.Equal("https://recordings.example/story-01", story.GetProperty("source").GetString());
        Assert.Equal("Invented collection", story.GetProperty("credit").GetString());
        Assert.Equal("Invented licence", story.GetProperty("licence").GetString());
        string wav = Assert.Single(Directory.GetFiles(rig.Under("stories/audio")));
        byte[] bytes = await File.ReadAllBytesAsync(wav, TestContext.Current.CancellationToken);
        Assert.Equal(44 + (2 * 1_000_001), bytes.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), story.GetProperty("audio_key").GetString());
        Assert.Equal(story.GetProperty("audio_key").GetString() + ".wav", Path.GetFileName(wav));
        Assert.False(File.Exists(rig.PoolPath));
    }

    /// <summary>
    /// A recording of 90 minutes is stored; one that is longer is left out, not cut, and before the trim, which holds a whole recording in
    /// memory. A new download would not help, so the line names no source to delete.
    /// </summary>
    /// <param name="samples">The samples of the recording, 1,000 for each second.</param>
    /// <param name="expectedSteps">The FFmpeg runs, that for the version included.</param>
    /// <param name="expectedLine">The line of a story that is left out, or null.</param>
    [Theory]
    [InlineData(5_400_000, 6, null)]
    [InlineData(5_400_001, 2, "story story-01: left out (measure_failed)")]
    public async Task Run_RecordingAtTheLongestLength_IsStoredUpToItAsync(int samples, int expectedSteps, string? expectedLine)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        rig.Runner.Script(SourceName(rig, "story-01", One), new ClipScript(SampleRate: 1000, Samples: samples));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedSteps, rig.Runner.Calls.Count);
        Assert.Equal(expectedLine is null ? 1 : 0, Stories(rig).Count);
        Assert.Equal(expectedLine, result.Console.SingleOrDefault(l => l.StartsWith("story story-01: left out", StringComparison.Ordinal)));
    }

    /// <summary>A story goes through the steps of a pair clip, with the same loudness target and peak limit; only the decode goes on to one second
    /// over the longest length, so a longer recording is seen, and stops at the first error.</summary>
    /// <param name="loudness">The loudness before the gain.</param>
    /// <param name="peak">The linear true peak before the gain.</param>
    /// <param name="expectedGain">The gain in dB.</param>
    [Theory]
    [InlineData(-18.5, 0.5, 2.5)]
    [InlineData(-20.0, 1.0, -1.6)]
    public async Task Run_Story_GetsTheLoudnessOfThePairClipsAsync(double loudness, double peak, double expectedGain)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        string source = rig.Under("import/sources/" + SourceName(rig, "story-01", One));
        rig.Runner.Script(SourceName(rig, "story-01", One), new ClipScript(Before: ClipScript.Measure(loudness, peak)));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<ProcessCall> calls = rig.Runner.Calls;
        Assert.Equal(6, calls.Count);
        Assert.Equal([.. s_quiet, "-xerror", "-f", "mp3", "-protocol_whitelist", "file", "-i", source, "-t", "5401", "-c:a", "pcm_s16le", "-y", rig.Under("import/work/decoded.wav")], calls[1].Arguments);
        Assert.Equal(FormattableString.Invariant($"volume={expectedGain}dB:precision=double"), calls[4].Arguments[8]);
        JsonElement story = Assert.Single(result.Events("story"));
        Assert.Equal(expectedGain, story.GetProperty("gain_db").GetDouble());
        Assert.Equal(-16.0, story.GetProperty("after").GetProperty("i_lufs").GetDouble());
    }

    /// <summary>
    /// Two hosts of one list do not share robots.txt, rules, crawl delay or state: each is read before its first story, a path is closed
    /// on one host only, and the second host does not wait for the first.
    /// </summary>
    [Fact]
    public async Task Run_TwoHosts_EachHasRobotsAndStateOfItsOwnAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script(One + Robots, ClipAnswer.Text("User-agent: *\nCrawl-delay: 20\n"));
        rig.Server.Script(Two + Robots, ClipAnswer.Text("User-agent: *\nDisallow: /stories/story-04.mp3\n"));
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", Two), Entry("story-03", One), Entry("story-04", Two), Entry("story-04b", One, "/stories/story-04.mp3"));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        IReadOnlyList<ClipRequest> requests = rig.Server.Requests;
        Assert.Equal(
            [One + Robots, One + "/stories/story-01.mp3", One + "/stories/story-03.mp3", One + "/stories/story-04.mp3", Two + Robots, Two + "/stories/story-02.mp3"],
            requests.Select(r => r.Host + r.Path));
        Assert.Equal([20, 20, 20, 0, 8], requests.Zip(requests.Skip(1), (a, b) => (b.Start - a.End!.Value).TotalSeconds));
        Assert.Equal(["one.example.json", "two.example.json"], Directory.GetFiles(rig.Under("import/fetch")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("one.example", State(rig, One).GetProperty("host").GetString());
        Assert.Equal(requests[3].End!.Value.AddSeconds(20), State(rig, One).GetProperty("next_request_at").GetDateTimeOffset());
        Assert.Equal(requests[5].End!.Value.AddSeconds(8), State(rig, Two).GetProperty("next_request_at").GetDateTimeOffset());
        Assert.Equal(["story-01", "story-02", "story-03", "story-04b"], Ids(rig));
        Assert.Contains("robots.txt of one.example: rules; crawl delay 20 s", result.Console);
        Assert.Contains("robots.txt of two.example: rules; crawl delay 8 s", result.Console);
        Assert.Contains("story story-04: left out (robots_disallowed)", result.Console);
    }

    /// <summary>A 403 stops its host for this run and the next one, exit 69 each time; the other host goes on.</summary>
    [Fact]
    public async Task Run_HostAnswers403_StopsThatHostOnlyAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script(One + "/stories/story-01.mp3", ClipAnswer.Status(403));
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One), Entry("story-03", Two));

        // Act
        ImportResult first = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        int sent = rig.Server.Requests.Count;
        ImportResult second = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(StoppedExitCode, first.ExitCode);
        Assert.Contains("story story-01: left out (http_status 403)", first.Console);
        Assert.Contains("story story-02: left out (http_403)", first.Console);
        Assert.Equal([One + Robots, One + "/stories/story-01.mp3", Two + Robots, Two + "/stories/story-03.mp3"], rig.Server.Requests.Select(r => r.Host + r.Path));
        Assert.Equal(StoppedExitCode, second.ExitCode);
        Assert.Equal(sent, rig.Server.Requests.Count);
        Assert.Contains("story story-01: left out (http_403)", second.Console);
        Assert.Single(second.Messages, m => m.Contains("one.example", StringComparison.Ordinal) && m.Contains("http_403", StringComparison.Ordinal));
        Assert.Equal(["story-03"], Ids(rig));
    }

    /// <summary>A host whose robots.txt cannot be read gets no request for a story; the run ends with exit 75.</summary>
    [Fact]
    public async Task Run_RobotsUnreachable_LeavesTheStoriesOutWithExit75Async()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script(One + Robots, ClipAnswer.Status(503));
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(RobotsExitCode, result.ExitCode);
        Assert.Equal([Robots], rig.Server.Requests.Select(r => r.Path));
        Assert.Contains("story story-01: left out (robots_unreachable)", result.Console);
    }

    /// <summary>
    /// The report names each story that was left out with its reason, on the console and in the log: a missing title, a damaged file, a
    /// file that is not there, one that stays too quiet, a repeated id, no id and an address that is not <c>https</c>. An entry with a
    /// fault of its own gets no request.
    /// </summary>
    [Fact]
    public async Task Run_StoriesLeftOut_AreNamedWithTheirReasonAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        JsonObject untitled = Entry("story-02", One);
        untitled.Remove("title");
        JsonObject nameless = Entry("story-06", One);
        nameless.Remove("id");
        JsonObject insecure = Entry("story-07", One);
        insecure["audio_url"] = "http://one.example/stories/story-07.mp3";
        await WriteListAsync(rig, Entry("story-01", One), untitled, Entry("story-03", One), Entry("story-04", One), Entry("story-01", One, "/stories/story-05.mp3"), nameless, insecure, Entry("story-08", One));
        rig.Runner.Script(SourceName(rig, "story-03", One), new ClipScript(FailingStep: FfmpegStep.Decode, StandardError: "Invalid data found"));
        rig.Server.Script("/stories/story-04.mp3", ClipAnswer.Status(404));
        rig.Runner.Script(SourceName(rig, "story-08", One), new ClipScript(After: ClipScript.Measure(-22.1, 0.5)));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            [
                "story story-02: left out (missing_title)",
                "story story-01: left out (repeated_id)",
                "story entry 6: left out (missing_id)",
                "story story-07: left out (audio_url_not_https)",
                "robots.txt of one.example: rules; crawl delay 8 s",
                "story story-04: left out (http_status 404); backoff 16 s",
                "story story-01: stored, -18.5 -> -16.0 LUFS, 0.5 s",
                $"story story-03: left out (measure_failed); delete import/sources/{SourceName(rig, "story-03", One)} before a new download",
                "story story-08: left out (below_floor)",
                "Run ended: stored 1, left out 7.",
            ],
            result.Console);
        IReadOnlyList<JsonElement> records = result.Events("story");
        Assert.Equal(["story-02", "story-01", "entry 6", "story-07", "story-04", "story-01", "story-03", "story-08"], records.Select(r => r.GetProperty("story_id").GetString()));
        Assert.Equal(["left_out", "left_out", "left_out", "left_out", "left_out", "stored", "left_out", "left_out"], records.Select(r => r.GetProperty("result").GetString()));
        Assert.Equal(
            ["missing_title", "repeated_id", "missing_id", "audio_url_not_https", "http_status", null, "measure_failed", "below_floor"],
            records.Select(r => r.GetProperty("reason").GetString()));
        Assert.Equal(404, records[4].GetProperty("http_status").GetInt32());
        Assert.Equal("Invalid data found", records[6].GetProperty("stderr_tail").GetString());
        Assert.Equal([Robots, "/stories/story-01.mp3", "/stories/story-03.mp3", "/stories/story-04.mp3", "/stories/story-08.mp3"], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal(["story-01"], Ids(rig));
        Assert.Single(Directory.GetFiles(rig.Under("stories/audio")));
    }

    /// <summary>An entry without one of its fields, or with an empty one, is left out with the name of the field and gets no request.</summary>
    /// <param name="field">The field.</param>
    /// <param name="json">The JSON value; null leaves the field away.</param>
    [Theory]
    [InlineData("id", null)]
    [InlineData("title", null)]
    [InlineData("title_en", null)]
    [InlineData("audio_url", null)]
    [InlineData("source", null)]
    [InlineData("credit", null)]
    [InlineData("licence", null)]
    [InlineData("title_en", "null")]
    [InlineData("title_en", "\"\"")]
    [InlineData("title_en", "\" \"")]
    public async Task Run_FieldMissingOrEmpty_LeavesTheStoryOutAsync(string field, string? json)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        JsonObject entry = Entry("story-01", One);
        entry.Remove(field);
        if (json is not null)
        {
            entry[field] = JsonNode.Parse(json);
        }

        await WriteListAsync(rig, entry);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("missing_" + field, Assert.Single(result.Events("story")).GetProperty("reason").GetString());
        Assert.Empty(rig.Server.Requests);
        Assert.Empty(Stories(rig));
    }

    /// <summary>An empty place in the list is left out by its number; the story after it is stored.</summary>
    [Fact]
    public async Task Run_NullEntry_IsLeftOutByItsPlaceAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await File.WriteAllTextAsync(rig.StoryListPath, $"[null, {Entry("story-01", One).ToJsonString()}]", TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("story entry 1: left out (missing_id)", result.Console);
        Assert.Equal(["story-01"], Ids(rig));
    }

    /// <summary>
    /// A redirect of a story to a path that robots.txt disallows gets no request, at the first hop and at a later one, and the story is
    /// left out as <c>robots_disallowed</c>.
    /// </summary>
    /// <param name="disallowed">The disallowed path.</param>
    /// <param name="followed">The redirects followed before the refused one.</param>
    [Theory]
    [InlineData("/moved/1.mp3", 0)]
    [InlineData("/moved/2.mp3?part=1", 1)]
    public async Task Run_RedirectToADisallowedPath_SendsNoRequestForItAsync(string disallowed, int followed)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script(Robots, ClipAnswer.Text($"User-agent: *\nDisallow: {disallowed}\n"));
        rig.Server.Script("/stories/story-01.mp3", ClipAnswer.Redirect(followed == 0 ? disallowed : "/moved/1.mp3"));
        rig.Server.Script("/moved/1.mp3", ClipAnswer.Redirect(disallowed));
        string[] chain = followed == 0 ? ["/stories/story-01.mp3"] : ["/stories/story-01.mp3", "/moved/1.mp3"];
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([Robots, .. chain, "/stories/story-02.mp3"], rig.Server.Requests.Select(r => r.Path));
        Assert.Contains("story story-01: left out (robots_disallowed)", result.Console);
        Assert.Equal(["story-02"], Ids(rig));
    }

    /// <summary>A redirect on the host of the story is followed; the log tells the request for a story from robots.txt and from a redirect.</summary>
    [Fact]
    public async Task Run_RedirectOnTheHost_IsFollowedAndLoggedByKindAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script("/stories/story-01.mp3", ClipAnswer.Redirect("/moved/1.mp3"));
        rig.Server.Script("/moved/1.mp3", ClipAnswer.Bytes([1, 2, 3]));
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["robots", "story", "redirect"], result.Events("request").Select(r => r.GetProperty("kind").GetString()));
        Assert.Equal(["story-01"], Ids(rig));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(rig.Under("import/sources/" + SourceName(rig, "story-01", One)), TestContext.Current.CancellationToken));
    }

    /// <summary>A redirect to another host is refused, also to one that the list names: that host has rules of its own.</summary>
    [Fact]
    public async Task Run_RedirectToAnotherHost_IsRefusedAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script(One + "/stories/story-01.mp3", ClipAnswer.Redirect("https://two.example/stories/story-01.mp3"));
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", Two));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("story story-01: left out (redirect_refused); backoff 16 s", result.Console);
        Assert.Equal([Two + Robots, Two + "/stories/story-02.mp3"], rig.Server.Requests.Where(r => r.Host == Two).Select(r => r.Host + r.Path));
    }

    /// <summary>A recording may be as large as the limit for stories and no larger; the limit for clips does not count.</summary>
    /// <param name="bytes">The bytes of the recording.</param>
    /// <param name="expectedStored">The number of stored stories.</param>
    [Theory]
    [InlineData(2048, 1)]
    [InlineData(2049, 0)]
    public async Task Run_RecordingAtTheSizeLimit_IsStoredUpToItAsync(int bytes, int expectedStored)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Settings["LabRadio:Import:MaxStoryBytes"] = "2048";
        rig.Server.Script("/stories/story-01.mp3", ClipAnswer.Bytes(new byte[bytes]));
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedStored, Stories(rig).Count);
        Assert.Equal(expectedStored == 0 ? "body_too_large" : null, Assert.Single(result.Events("story")).GetProperty("reason").GetString());
    }

    /// <summary>
    /// A later run asks for nothing that it has, not even for robots.txt; its stories are those of the list as it is now, with the
    /// changed text. A new story is fetched.
    /// </summary>
    [Fact]
    public async Task Run_LaterRun_FetchesNewStoriesOnlyAndFollowsTheListAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One));
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        int first = rig.Server.Requests.Count;
        JsonObject renamed = Entry("story-02", One);
        renamed["title_en"] = "Another invented tale";
        await WriteListAsync(rig, renamed);

        // Act
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        int second = rig.Server.Requests.Count;
        JsonElement story = Assert.Single(Stories(rig));
        await WriteListAsync(rig, renamed, Entry("story-03", One));
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, first);
        Assert.Equal(first, second);
        Assert.Equal("story-02", story.GetProperty("id").GetString());
        Assert.Equal("Another invented tale", story.GetProperty("title_en").GetString());
        Assert.Equal([Robots, "/stories/story-03.mp3"], rig.Server.Requests.Skip(second).Select(r => r.Path));
        Assert.Equal(["story-02", "story-03"], Ids(rig));
    }

    /// <summary>Ctrl+C ends the run with exit 130 and leaves the last list of stories as it was; the next run asks for no recording again.</summary>
    [Fact]
    public async Task Run_Cancelled_KeepsTheLastListAndTheRecordingsAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        await WriteListAsync(rig, Entry("story-02", One), Entry("story-03", One));
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        rig.Runner.BeforeRun = arguments =>
        {
            if (arguments.Contains(rig.Under("import/sources/" + SourceName(rig, "story-03", One))))
            {
                interrupt.Cancel();
            }
        };

        // Act
        ImportResult cancelled = await rig.RunStoriesAsync(interrupt.Token);
        IReadOnlyList<string?> kept = Ids(rig);
        int sent = rig.Server.Requests.Count;
        rig.Runner.BeforeRun = null;
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(InterruptedExitCode, cancelled.ExitCode);
        Assert.Equal(["story-01"], kept);
        Assert.Equal(sent, rig.Server.Requests.Count);
        Assert.Equal(["story-02", "story-03"], Ids(rig));
    }

    /// <summary>A run deletes the leftovers of a cut one and leaves no work file of its own.</summary>
    [Fact]
    public async Task Run_Leftovers_AreDeletedAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        string leftover = rig.Under("stories/audio/leftover.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        await File.WriteAllTextAsync(leftover, "leftover", TestContext.Current.CancellationToken);
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(leftover));
        Assert.Empty(Directory.EnumerateFileSystemEntries(rig.Under("import/work")));
    }

    /// <summary>A list file that is no JSON list of stories stops the run with exit 78 before any request, in one line that names the key.</summary>
    /// <param name="text">The text of the file.</param>
    [Theory]
    [InlineData("invented text")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"invented text\"]")]
    public async Task Run_ListThatIsNoList_Exits78AndNamesTheKeyAsync(string text)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await File.WriteAllTextAsync(rig.StoryListPath, text, TestContext.Current.CancellationToken);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Single(result.Messages, m => m.Contains("LabRadio:Import:StoryList", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, m => m.Contains("invented text", StringComparison.Ordinal));
        Assert.False(File.Exists(rig.Under(StoriesFile)));
    }

    /// <summary>A fetch state that is cut off stops the run with exit 78 before any request to its host.</summary>
    [Fact]
    public async Task Run_UnreadableFetchState_Exits78BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        Directory.CreateDirectory(rig.Under("import/fetch"));
        await File.WriteAllTextAsync(rig.Under("import/fetch/one.example.json"), """{"host":"one.example","stop_""", TestContext.Current.CancellationToken);
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains("import/fetch/", StringComparison.Ordinal));
    }

    /// <summary>A recording that cannot be decoded has to be deleted before a new download, and the line says so; a later failed step does not.</summary>
    /// <param name="step">The failing step, as its number.</param>
    /// <param name="delete">Whether the line names the stored source.</param>
    [Theory]
    [InlineData((int)FfmpegStep.Decode, true)]
    [InlineData((int)FfmpegStep.Trim, false)]
    public async Task Run_FailedStep_NamesTheSourceToDeleteOnlyForTheDecodeAsync(int step, bool delete)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        string source = SourceName(rig, "story-01", One);
        rig.Runner.Script(source, new ClipScript(FailingStep: (FfmpegStep)step, ExitCode: 183));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        string note = delete ? $"; delete import/sources/{source} before a new download" : string.Empty;
        Assert.Contains("story story-01: left out (measure_failed)" + note, result.Console);
        Assert.True(File.Exists(rig.Under("import/sources/" + source)));
    }

    /// <summary>An English title with a Japanese character, kanji or kana, is left out with a reason of its own and gets no request.</summary>
    /// <param name="titleEn">The English title.</param>
    [Theory]
    [InlineData("Invented tale of 山")]
    [InlineData("Invented tale ばなし")]
    [InlineData("ｶ")]
    public async Task Run_EnglishTitleWithJapanese_IsLeftOutAsync(string titleEn)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        JsonObject entry = Entry("story-01", One);
        entry["title_en"] = titleEn;
        await WriteListAsync(rig, entry);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("title_en_japanese", Assert.Single(result.Events("story")).GetProperty("reason").GetString());
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>An entry with the address of an earlier one is left out; the earlier one is stored.</summary>
    [Fact]
    public async Task Run_RepeatedAudioUrl_IsLeftOutAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One, "/stories/story-01.mp3"));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("story story-02: left out (repeated_audio_url)", result.Console);
        Assert.Equal(["story-01"], Ids(rig));
    }

    /// <summary>A source that is no <c>https</c> address is left out and gets no request.</summary>
    /// <param name="source">The source.</param>
    [Theory]
    [InlineData("http://recordings.example/story-01")]
    [InlineData("recordings.example/story-01")]
    public async Task Run_SourceNotHttps_IsLeftOutAsync(string source)
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        JsonObject entry = Entry("story-01", One);
        entry["source"] = source;
        await WriteListAsync(rig, entry);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("source_not_https", Assert.Single(result.Events("story")).GetProperty("reason").GetString());
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>The log of a run starts with the FFmpeg version and ends with the counts: a recording of an earlier run is kept, the new ones added.</summary>
    [Fact]
    public async Task Run_Log_StartsWithTheVersionsAndEndsWithTheCountsAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One));
        await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        JsonObject untitled = Entry("story-03", One);
        untitled.Remove("title");
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One), untitled, Entry("story-04", One), Entry("story-05", One), Entry("story-06", One));
        rig.Server.Script("/stories/story-04.mp3", ClipAnswer.Status(404));
        rig.Runner.Script(SourceName(rig, "story-05", One), new ClipScript(After: ClipScript.Measure(-22.1, 0.5)));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        JsonElement started = result.Log[0];
        Assert.Equal("run_started", started.GetProperty("event").GetString());
        Assert.Equal(ScriptedProcessRunner.DefaultVersion, started.GetProperty("ffmpeg_version").GetString());
        Assert.NotEmpty(started.GetProperty("import_version").GetString()!);
        JsonElement ended = result.Log[^1];
        Assert.Equal("run_ended", ended.GetProperty("event").GetString());
        Assert.Equal(
            [2, 1, 2, 1, 2, 0, 3],
            ((string[])["stored", "dropped", "failed", "kept", "added", "removed", "pool_size"]).Select(n => ended.GetProperty(n).GetInt32()));
        Assert.True(ended.GetProperty("min_request_gap").GetDouble() >= 8);
        Assert.Equal(JsonValueKind.Null, ended.GetProperty("stop_reason").ValueKind);
    }

    /// <summary>The end record of a run names the stop of a host, and that of a cancelled run says so.</summary>
    [Fact]
    public async Task Run_StoppedOrCancelled_EndsTheLogWithTheReasonAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Server.Script("/stories/story-01.mp3", ClipAnswer.Status(403));
        await WriteListAsync(rig, Entry("story-01", One));
        using CancellationTokenSource interrupt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        ImportResult stopped = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);
        await WriteListAsync(rig, Entry("story-02", Two));
        rig.Runner.BeforeRun = arguments =>
        {
            if (arguments.Contains("-af"))
            {
                interrupt.Cancel();
            }
        };
        ImportResult cancelled = await rig.RunStoriesAsync(interrupt.Token);

        // Assert
        Assert.Equal("http_403", stopped.Log[^1].GetProperty("stop_reason").GetString());
        Assert.Equal(InterruptedExitCode, cancelled.ExitCode);
        Assert.Equal("interrupted", cancelled.Log[^1].GetProperty("stop_reason").GetString());
    }

    /// <summary>The fetch state of every host is read before the first request; a damaged one of the second host is named.</summary>
    [Fact]
    public async Task Run_UnreadableStateOfALaterHost_Exits78BeforeAnyRequestAndNamesItAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        Directory.CreateDirectory(rig.Under("import/fetch"));
        await File.WriteAllTextAsync(rig.Under("import/fetch/two.example.json"), """{"host":"two.example","stop_""", TestContext.Current.CancellationToken);
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", Two));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(Two, StringComparison.Ordinal));
    }

    /// <summary>An FFmpeg that does not run stops the run with exit 78 before any request.</summary>
    [Fact]
    public async Task Run_FfmpegDoesNotRun_Exits78BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        rig.Runner.VersionExitCode = 1;
        await WriteListAsync(rig, Entry("story-01", One));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains("LabRadio:Import:FfmpegPath", StringComparison.Ordinal));
    }

    /// <summary>No title and no path of the state root is in the import log, on the console or in a message.</summary>
    [Fact]
    public async Task Run_Output_HoldsNoTitleAndNoPathAsync()
    {
        // Arrange
        using ImportRig rig = await StartAsync();
        await WriteListAsync(rig, Entry("story-01", One), Entry("story-02", One));
        rig.Runner.Script(SourceName(rig, "story-02", One), new ClipScript(FailingStep: FfmpegStep.Gain, StandardError: rig.Under("import/work/trimmed.wav") + ": invented failure\n"));

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        string[] outputs = [await File.ReadAllTextAsync(rig.Under("import/import-log.jsonl"), TestContext.Current.CancellationToken), .. result.Console, .. result.Messages];
        Assert.All(outputs, o => Assert.DoesNotContain("Invented tale", o, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.DoesNotContain(rig.StateRoot, o, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.DoesNotContain(JsonEncodedText.Encode(rig.StateRoot).ToString(), o, StringComparison.Ordinal));
    }

    /// <summary>A rig whose server answers for every host, with a recording under <c>/stories/</c>.</summary>
    private static async Task<ImportRig> StartAsync()
    {
        ImportRig rig = await ImportRig.StartAsync().ConfigureAwait(true);
        rig.ConfigureServices = services => rig.Server.RouteClipClient(services, ImportApp.HttpClientName);
        rig.Server.EnclosurePathPrefix = "/stories/";
        return rig;
    }

    private static JsonObject Entry(string id, string host, string? path = null) => new()
    {
        ["id"] = id,
        ["title"] = "つくりばなし " + id,
        ["title_en"] = "Invented tale " + id,
        ["audio_url"] = AudioUrl(id, host, path),
        ["source"] = "https://recordings.example/" + id,
        ["credit"] = "Invented collection",
        ["licence"] = "Invented licence",
    };

    private static string AudioUrl(string id, string host, string? path = null) => $"https://{host}{path ?? $"/stories/{id}.mp3"}";

    /// <summary>The file name of the stored source of a story, by which the fake loudness tool knows it.</summary>
    private static string SourceName(ImportRig rig, string id, string host) => Path.GetFileName(new ImportPaths(rig.StateRoot).StorySource(new Uri(AudioUrl(id, host))));

    private static Task WriteListAsync(ImportRig rig, params JsonObject[] entries) =>
        File.WriteAllTextAsync(rig.StoryListPath, new JsonArray([.. entries.Select(e => e.DeepClone())]).ToJsonString(), TestContext.Current.CancellationToken);

    private static IReadOnlyList<JsonElement> Stories(ImportRig rig) => [.. File.ReadAllLines(rig.Under(StoriesFile)).Select(l => JsonElement.Parse(l))];

    private static IReadOnlyList<string?> Ids(ImportRig rig) => [.. Stories(rig).Select(s => s.GetProperty("id").GetString())];

    private static JsonElement State(ImportRig rig, string host) => JsonElement.Parse(File.ReadAllText(rig.Under($"import/fetch/{host}.json")));
}
