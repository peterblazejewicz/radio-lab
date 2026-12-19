// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.RegularExpressions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the import log records and the console lines.</summary>
public sealed class ImportLogTests
{
    private const string Clip1 = "/audio/download/9200001";
    private const string Contributor = "<contributor>";
    private static readonly string[] s_endCounts = ["stored", "dropped", "failed", "kept", "added", "removed", "pool_size"];
    private static readonly Regex s_absolutePath = new(@"(?:^|[\s""'=(])[A-Za-z]:[\\/]", RegexOptions.CultureInvariant);

    /// <summary>A full run logs <c>run_started</c>, <c>robots</c>, <c>request</c>, <c>clip</c> and <c>run_ended</c> with their fields.</summary>
    [Fact]
    public async Task Run_FullRun_LogsEachRecordWithItsFieldsAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Redirect("/hop/9200001"));
        rig.Server.Script("/hop/9200001", ClipAnswer.Clip());

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        JsonElement started = Assert.Single(result.Events("run_started"));
        Assert.Equal(["event", "at", "import_version", "ffmpeg_version", "text_licence_source", "join_counts"], Names(started));
        Assert.Equal("1.0.0", started.GetProperty("import_version").GetString());
        Assert.Equal("ffmpeg version 8.1-invented Copyright (c) the FFmpeg developers", started.GetProperty("ffmpeg_version").GetString());
        JsonElement counts = started.GetProperty("join_counts");
        Assert.Equal(["japanese_sentences", "with_licensed_audio", "linked_to_english", "within_length", "pairs", "lines_skipped"], Names(counts));
        Assert.Equal(13, counts.GetProperty("japanese_sentences").GetInt32());
        Assert.Equal(9, counts.GetProperty("with_licensed_audio").GetInt32());
        Assert.Equal(8, counts.GetProperty("linked_to_english").GetInt32());
        Assert.Equal(7, counts.GetProperty("within_length").GetInt32());
        Assert.Equal(7, counts.GetProperty("pairs").GetInt32());
        Assert.Equal(2, counts.GetProperty("lines_skipped").GetProperty("jpn_sentences.tsv").GetInt32());

        JsonElement robots = Assert.Single(result.Events("robots"));
        Assert.Equal(["event", "at", "status", "http_status", "crawl_delay", "good_read_at", "robots_failed_at"], Names(robots));
        Assert.Equal("rules", robots.GetProperty("status").GetString());
        Assert.Equal(200, robots.GetProperty("http_status").GetInt32());
        Assert.Equal(JsonValueKind.Null, robots.GetProperty("good_read_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, robots.GetProperty("robots_failed_at").ValueKind);
        Assert.Empty(result.Events("robots_review"));

        IReadOnlyList<JsonElement> requests = result.Events("request");
        Assert.Equal(9, requests.Count);
        Assert.All(requests, r => Assert.Equal(["event", "at", "path", "kind", "status", "ended_at"], Names(r)));
        Assert.Equal(["robots", "clip", "redirect", "clip"], requests.Take(4).Select(r => r.GetProperty("kind").GetString()));
        Assert.Equal(["/robots.txt", Clip1, "/hop/9200001"], requests.Take(3).Select(r => r.GetProperty("path").GetString()));
        Assert.Equal([200, 302, 200], requests.Take(3).Select(r => r.GetProperty("status").GetInt32()));

        JsonElement clip = result.Clip(9200001);
        Assert.Equal(
            ["event", "at", "audio_id", "pair_id", "result", "reason", "http_status", "content_type", "final_host", "hops", "bytes", "source_channels", "source_rate", "before", "after", "gain_db", "seconds", "audio_key"],
            Names(clip));
        Assert.Equal(9000001, clip.GetProperty("pair_id").GetInt64());
        Assert.Equal("stored", clip.GetProperty("result").GetString());
        Assert.Equal(JsonValueKind.Null, clip.GetProperty("reason").ValueKind);
        Assert.Equal(200, clip.GetProperty("http_status").GetInt32());
        Assert.Equal("audio/mpeg", clip.GetProperty("content_type").GetString());
        Assert.Equal("127.0.0.1", clip.GetProperty("final_host").GetString());
        Assert.Equal(1, clip.GetProperty("hops").GetInt32());
        Assert.Equal(44 + (2 * 1600), clip.GetProperty("bytes").GetInt32());
        Assert.Equal(["i_lufs", "tp_dbtp"], Names(clip.GetProperty("before")));

        JsonElement ended = Assert.Single(result.Events("run_ended"));
        Assert.Equal(["event", "at", "stored", "dropped", "failed", "kept", "added", "removed", "pool_size", "min_request_gap", "stop_reason"], Names(ended));
        Assert.Equal([7, 0, 0, 0, 7, 0, 7], s_endCounts.Select(n => ended.GetProperty(n).GetInt32()));
        Assert.Equal(8, ended.GetProperty("min_request_gap").GetDouble());
        Assert.Equal(JsonValueKind.Null, ended.GetProperty("stop_reason").ValueKind);
    }

    /// <summary>
    /// Under the stored rules after a robots.txt server error, each clip request follows a <c>robots_review</c> record with its
    /// fields and a console warning that names the time of the read and asks for a review of the source.
    /// </summary>
    [Fact]
    public async Task Run_StoredRules_LogsARobotsReviewBeforeEachClipRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        Directory.CreateDirectory(rig.Under("import/fetch"));
        await File.WriteAllTextAsync(
            rig.Under("import/fetch/127.0.0.1.json"),
            """{"host":"127.0.0.1","stop_reason":null,"next_request_at":"2026-12-18T10:00:00+00:00","backoff_until":null,"backoff":0,"robots_good_read":{"fetched_at":"2026-12-17T10:00:00+00:00","status":"unavailable","body":null},"robots_failed_at":"2026-12-17T22:00:00+00:00"}""",
            TestContext.Current.CancellationToken);
        rig.Server.Script("/robots.txt", ClipAnswer.Status(500));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        IReadOnlyList<JsonElement> reviews = result.Events("robots_review");
        Assert.Equal(7, reviews.Count);
        Assert.All(reviews, r => Assert.Equal(["event", "at", "path", "good_read_at", "robots_failed_at"], Names(r)));
        JsonElement review = reviews[0];
        Assert.Equal(Clip1, review.GetProperty("path").GetString());
        Assert.Equal("2026-12-17T10:00:00+00:00", review.GetProperty("good_read_at").GetString());
        Assert.Equal("2026-12-17T22:00:00+00:00", review.GetProperty("robots_failed_at").GetString());
        Assert.Equal(review.GetProperty("at").GetString(), result.Events("request")[1].GetProperty("at").GetString());
        string warning = Assert.Single(result.Console, l => l.Contains(Clip1, StringComparison.Ordinal));
        Assert.Equal(
            "robots.txt could not be read: /audio/download/9200001 is requested under the rules read at 2026-12-17T10:00:00Z; review the source's robots.txt, licence and terms.",
            warning);
    }

    /// <summary>A run with fewer than 2 requests logs no smallest gap.</summary>
    [Fact]
    public async Task Run_OneRequest_LogsNoSmallestGapAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        await rig.RunAsync();

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Single(result.Events("request"));
        Assert.Equal(JsonValueKind.Null, Assert.Single(result.Events("run_ended")).GetProperty("min_request_gap").ValueKind);
    }

    /// <summary>No import log record and no console line holds a fixture sentence text, the fixture contributor or an absolute path.</summary>
    [Fact]
    public async Task Run_Records_HoldNoTextContributorOrAbsolutePathAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.Script(9200002, new ClipScript(FailingStep: FfmpegStep.Gain, StandardError: rig.Under("import/work/trimmed.wav") + ": invented failure\n"));
        string[] texts = [.. File.ReadAllLines(rig.Under("import/exports/jpn_sentences.tsv")).Concat(File.ReadAllLines(rig.Under("import/exports/eng_sentences.tsv")))
            .Select(l => l.Split('\t')).Where(c => c.Length == 3 && c[2].Length > 0).Select(c => c[2])];

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        string log = await File.ReadAllTextAsync(rig.Under("import/import-log.jsonl"), TestContext.Current.CancellationToken);
        string[] outputs = [log, .. result.Console];
        Assert.NotEmpty(texts);
        Assert.All(outputs, o => Assert.DoesNotContain(Contributor, o, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.All(texts, t => Assert.DoesNotContain(t, o, StringComparison.Ordinal)));
        Assert.All(outputs, o => Assert.DoesNotMatch(s_absolutePath, o));
        Assert.All(outputs, o => Assert.DoesNotContain(Path.GetDirectoryName(rig.Parent)!, o, StringComparison.Ordinal));
    }

    /// <summary>One console line per clip in the form of the import command, times in UTC.</summary>
    [Fact]
    public async Task Run_Clips_PrintOneConsoleLineEachAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Server.Script(Clip1, ClipAnswer.Status(404));
        rig.Runner.Script(9200002, new ClipScript(After: ClipScript.Measure(-23.0, 0.5)));

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        string[] clips = [.. result.Console.Where(l => l.StartsWith('['))];
        Assert.Equal(7, clips.Length);
        Assert.Equal("[1/7] audio 9200001: failed (http_status 404); backoff 16 s", clips[0]);
        Assert.Equal("[2/7] audio 9200002: dropped (below_floor), after -23.0 LUFS", clips[1]);
        Assert.Equal("[3/7] audio 9200006: stored, -18.5 -> -16.0 LUFS, TP -4.0 dBTP; next request 10:00:40Z; about 0 h 0 min left", clips[2]);
    }

    private static string[] Names(JsonElement record) => [.. record.EnumerateObject().Select(p => p.Name)];
}
