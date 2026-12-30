// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Contracts;

/// <summary>
/// State files written by earlier builds read unchanged: the as-run log, the running order, the pair pool, the item store, the episode
/// store and the host fetch state.
/// Each file is a literal in the form of that build.
/// </summary>
public sealed class CompatibilityTests : IDisposable
{
    private const string AsRunLines = """
        {"programme_id":"2026-12-17","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-17T07:00:00+00:00","at":"2026-12-17T07:00:41+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-17","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-17T07:00:00+00:00","at":"2026-12-17T07:00:52+00:00","outcome":"skipped","reason":"hard_out"}
        {"programme_id":"2026-12-17","entry_index":5,"event":"ended","kind":"pair_japanese","ref_ids":["9000001"],"scheduled_at":"2026-12-17T07:00:00+00:00","at":"2026-12-17T07:01:10+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-17","entry_index":6,"event":"ended","kind":"pair_english","ref_ids":["9000001"],"scheduled_at":"2026-12-17T07:00:00+00:00","at":"2026-12-17T07:01:16+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-17.1","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/3"],"scheduled_at":"2026-12-17T09:00:00+00:00","at":"2026-12-17T09:00:41+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-17.1","entry_index":5,"event":"ended","kind":"pair_japanese","ref_ids":["9000002"],"scheduled_at":"2026-12-17T09:00:00+00:00","at":"2026-12-17T09:01:10+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-18","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-18T07:00:00+00:00","at":"2026-12-18T06:45:00+00:00","outcome":"skipped","reason":"content_omitted"}
        {"programme_id":"2026-12-16","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-16T07:00:00+00:00","at":"2026-12-16T06:45:00+00:00","outcome":"skipped","reason":"news_omitted"}
        """;

    private const string FourthBuildAsRunLines = """
        {"programme_id":"2026-12-22","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-22T07:00:00+00:00","at":"2026-12-22T09:00:00+00:00","outcome":"skipped","reason":"missed_slot"}
        {"programme_id":"2026-12-23","entry_index":0,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/7"],"scheduled_at":"2026-12-23T07:00:00+00:00","at":"2026-12-23T07:00:31+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-23","entry_index":1,"event":"ended","kind":"pair_japanese","ref_ids":["9000007"],"scheduled_at":"2026-12-23T07:00:00+00:00","at":"2026-12-23T07:00:44+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-23","entry_index":2,"event":"ended","kind":"pair_english","ref_ids":["9000007"],"scheduled_at":"2026-12-23T07:00:00+00:00","at":"2026-12-23T07:00:50+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-23","entry_index":3,"event":"ended","kind":"episode","ref_ids":["episode-7"],"scheduled_at":"2026-12-23T07:00:00+00:00","at":"2026-12-23T07:10:50+00:00","outcome":"played","reason":null}
        """;

    private const string InterruptedAsRunLines = """
        {"programme_id":"2026-12-24","entry_index":0,"event":"started","kind":"ident","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:00+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-24","entry_index":0,"event":"ended","kind":"ident","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:03+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-24","entry_index":1,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/8"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:04+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-24","entry_index":1,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/8"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:02:30+00:00","outcome":"interrupted","reason":null}
        {"programme_id":"2026-12-24","entry_index":2,"event":"started","kind":"pair_japanese","ref_ids":["9000008"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:02:31+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-24","entry_index":2,"event":"ended","kind":"pair_japanese","ref_ids":["9000008"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:02:33+00:00","outcome":"played","reason":null}
        """;

    private const string EighthBuildAsRunLines = """
        {"programme_id":"2026-12-26.1","entry_index":5,"event":"started","kind":"episode","ref_ids":["episode-8"],"scheduled_at":"2026-12-26T06:10:00+00:00","at":"2026-12-26T06:11:00+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-26.1","entry_index":5,"event":"ended","kind":"episode","ref_ids":["episode-8"],"scheduled_at":"2026-12-26T06:10:00+00:00","at":"2026-12-26T06:22:00+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-26","entry_index":5,"event":"started","kind":"episode","ref_ids":["episode-9"],"scheduled_at":"2026-12-26T07:00:00+00:00","at":"2026-12-26T07:01:10+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-26","entry_index":5,"event":"ended","kind":"episode","ref_ids":["episode-9"],"scheduled_at":"2026-12-26T07:00:00+00:00","at":"2026-12-26T07:12:10+00:00","outcome":"played","reason":null}
        """;

    private const string EpisodeStoreJson = """{"episodes":[{"episode_id":"episode-9","show":"Invented Show","title":"Invented episode","enclosure_url":"https://media.example/9.mp3","feed_seconds":660,"published_at":"2026-12-26T05:00:00+00:00","fetched_at":"2026-12-26T06:30:00+00:00","credit":"Invented credit line","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-20","requested_at":"2026-12-26T06:46:00+00:00","sha256":"FILE","seconds":659.3},{"episode_id":"episode-8","show":"Invented Show","title":"Earlier invented episode","enclosure_url":"https://media.example/8.mp3","feed_seconds":null,"published_at":null,"fetched_at":"2026-12-25T06:30:00+00:00","credit":"Invented credit line","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-20","requested_at":null,"sha256":null,"seconds":null}]}""";

    private const string EpisodeOrderJson = """{"programme_id":"2026-12-26","start_at":"2026-12-26T07:00:00+00:00","hard_out_at":"2026-12-26T08:00:00+00:00","entries":[{"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3,"gap_after":0.5,"gain_db":-6,"display_text":"An invented ident.","credit":null,"ref_ids":[]},{"index":1,"unit":1,"kind":"link","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":2.4,"gap_after":0.5,"gain_db":-6,"display_text":"An invented link.","credit":null,"ref_ids":[]},{"index":2,"unit":1,"kind":"pair_japanese","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":2.16,"gap_after":3,"gain_db":-9,"display_text":"An invented Japanese sentence.","credit":"Invented pair credit","ref_ids":["9000001"]},{"index":3,"unit":1,"kind":"pair_english","audio_key":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","seconds":2,"gap_after":0.5,"gain_db":-3,"display_text":"An invented English sentence.","credit":"Invented pair credit","ref_ids":["9000001"]},{"index":4,"unit":2,"kind":"link","audio_key":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","seconds":3.6,"gap_after":0.5,"gain_db":-6,"display_text":"Another invented link.","credit":null,"ref_ids":[]},{"index":5,"unit":2,"kind":"episode","audio_key":"ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff","seconds":659.3,"gap_after":0.5,"gain_db":-12,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["episode-9"],"publisher_link":"https://podcast.example/"},{"index":6,"unit":3,"kind":"sign_off","audio_key":"1111111111111111111111111111111111111111111111111111111111111111","seconds":3,"gap_after":0,"gain_db":-6,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}""";

    private const string NinthBuildAsRunLines = """
        {"programme_id":"2026-12-29","entry_index":1,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/29"],"scheduled_at":"2026-12-29T07:00:00+00:00","at":"2026-12-29T07:00:05+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-29","entry_index":1,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/29"],"scheduled_at":"2026-12-29T07:00:00+00:00","at":"2026-12-29T07:00:15+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-29","entry_index":3,"event":"started","kind":"episode","ref_ids":["episode-9"],"scheduled_at":"2026-12-29T07:00:00+00:00","at":"2026-12-29T07:00:15+00:00","outcome":null,"reason":null,"feed_id":"invented-show"}
        {"programme_id":"2026-12-29","entry_index":3,"event":"ended","kind":"episode","ref_ids":["episode-9"],"scheduled_at":"2026-12-29T07:00:00+00:00","at":"2026-12-29T07:11:15+00:00","outcome":"played","reason":null,"feed_id":"invented-show"}
        """;

    private const string NinthBuildOrderJson = """{"programme_id":"2026-12-29","start_at":"2026-12-29T07:00:00+00:00","hard_out_at":"2026-12-29T08:00:00+00:00","entries":[{"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3,"gap_after":0.5,"gain_db":-6,"display_text":"An invented ident.","credit":null,"ref_ids":[]},{"index":1,"unit":1,"kind":"news_item","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":9.25,"gap_after":0.5,"gain_db":-3,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/29"]},{"index":2,"unit":2,"kind":"link","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":3.6,"gap_after":0.5,"gain_db":-6,"display_text":"An invented link.","credit":null,"ref_ids":[]},{"index":3,"unit":2,"kind":"episode","audio_key":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","seconds":659.3,"gap_after":0.5,"gain_db":-12,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["episode-9"],"publisher_link":"https://podcast.example/","feed_id":"invented-show","replay":true},{"index":4,"unit":3,"kind":"sign_off","audio_key":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","seconds":3,"gap_after":0,"gain_db":-6,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}""";

    private const string NinthBuildItemStoreJson = """{"items":[{"item_id":"https://news.example/articles/29","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Invented title","lead":"Invented lead.","published_at":"2026-12-29T06:30:00+00:00","fetched_at":"2026-12-29T06:40:00+00:00","url":"https://news.example/articles/29#top"},{"item_id":"https://news.example/articles/30","feed_id":"mainichi-en","source_name":"The Mainichi","title":"\u7B2C\u4E8C\u306E\u984C\u540D","lead":"","published_at":null,"fetched_at":"2026-12-29T06:40:00+00:00","url":"https://news.example/articles/20261229/k00/00m/010/000030000c"}]}""";

    private const string TenthBuildOrderJson = """{"programme_id":"2026-12-30","start_at":"2026-12-30T07:00:00+00:00","hard_out_at":"2026-12-30T08:00:00+00:00","entries":[{"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3,"gap_after":0.5,"gain_db":-6,"display_text":"An invented ident.","credit":null,"ref_ids":[]},{"index":1,"unit":1,"kind":"news_item","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":9.25,"gap_after":0.5,"gain_db":-3,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/30"]},{"index":2,"unit":2,"kind":"pair_japanese","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":2.16,"gap_after":3,"gain_db":-9,"display_text":"An invented Japanese sentence.","credit":"Invented pair credit","ref_ids":["9000010"]},{"index":3,"unit":2,"kind":"pair_english","audio_key":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","seconds":2,"gap_after":0.5,"gain_db":-3,"display_text":"An invented English sentence.","credit":"Invented pair credit","ref_ids":["9000010"]},{"index":4,"unit":3,"kind":"episode","audio_key":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","seconds":659.3,"gap_after":0.5,"gain_db":-12,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["episode-10"],"publisher_link":"https://podcast.example/","feed_id":"invented-show"},{"index":5,"unit":4,"kind":"sign_off","audio_key":"ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff","seconds":3,"gap_after":0,"gain_db":-6,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}""";

    private const string TenthBuildAsRunLines = """
        {"programme_id":"2026-12-30","entry_index":1,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/30"],"scheduled_at":"2026-12-30T07:00:00+00:00","at":"2026-12-30T07:00:05+00:00","outcome":null,"reason":null}
        {"programme_id":"2026-12-30","entry_index":1,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/30"],"scheduled_at":"2026-12-30T07:00:00+00:00","at":"2026-12-30T07:00:15+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-30","entry_index":2,"event":"ended","kind":"pair_japanese","ref_ids":["9000010"],"scheduled_at":"2026-12-30T07:00:00+00:00","at":"2026-12-30T07:00:18+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-30","entry_index":3,"event":"ended","kind":"pair_english","ref_ids":["9000010"],"scheduled_at":"2026-12-30T07:00:00+00:00","at":"2026-12-30T07:00:23+00:00","outcome":"played","reason":null}
        {"programme_id":"2026-12-30","entry_index":4,"event":"ended","kind":"episode","ref_ids":["episode-10"],"scheduled_at":"2026-12-30T07:00:00+00:00","at":"2026-12-30T07:11:23+00:00","outcome":"played","reason":null,"feed_id":"invented-show"}
        {"programme_id":"2026-12-31","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-31T07:00:00+00:00","at":"2026-12-31T06:45:00+00:00","outcome":"skipped","reason":"content_omitted"}
        """;

    private const string TenthBuildItemStoreJson = """{"items":[{"item_id":"https://news.example/articles/30","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Invented title","lead":"Invented lead.","published_at":"2026-12-30T06:30:00+00:00","fetched_at":"2026-12-30T06:40:00+00:00","url":"https://news.example/articles/30"}]}""";

    private const string TenthBuildEpisodeStoreJson = """{"episodes":[{"episode_id":"episode-10","show":"Invented Show","title":"Invented episode","enclosure_url":"https://media.example/10.mp3","feed_seconds":660,"published_at":"2026-12-30T05:00:00+00:00","fetched_at":"2026-12-30T06:30:00+00:00","credit":"Invented credit line","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-20","requested_at":"2026-12-30T06:46:00+00:00","sha256":"FILE","seconds":659.3,"feed_bytes":5280000}]}""";

    private const string TenthBuildHostFile = """{"host":"podcast.example","stop_reason":null,"next_fetch_at":"2026-12-31T06:30:00+00:00","current_interval":86400,"feed_floor":3600,"request_day":"2026-12-30","request_count":3,"robots":{"fetched_at":"2026-12-30T05:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{"https://podcast.example/rss":{"etag":"\u0022v10\u0022","last_modified":null}},"robots_good_read":{"fetched_at":"2026-12-30T05:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"robots_failed_at":null,"next_request_at":null,"backoff_until":null,"last_request_at":"2026-12-30T06:30:00+00:00","last_outcome":"200","feeds":{"https://podcast.example/rss":{"next_fetch_at":"2026-12-31T06:30:00+00:00","feed_floor":3600,"last_programme_day":"2026-12-30","last_request_at":"2026-12-30T06:30:00+00:00","last_outcome":"200"}}}""";

    private const string TenthBuildPoolLine = """{"pair_id":9000010,"ja":"invented Japanese 10","en":"invented English 10","en_id":9100010,"audio_id":9200010,"audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":2.16,"ja_length":11,"source_url":"https://tatoeba.example/en/sentences/show/9000010","credit":"Invented pair credit","text_licence":"CC BY 2.0 FR","audio_licence":"CC BY 4.0","loudness_lufs":-16,"true_peak_dbtp":-2.3,"readings":[{"text":"invented","reading":"reading placeholder"},{"text":" Japanese 10"}]}""";

    private const string PoolLines = """
        {"pair_id":9000001,"ja":"invented Japanese 1","en":"invented English 1","en_id":9100001,"audio_id":9200001,"audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":2.16,"ja_length":11,"source_url":"https://tatoeba.example/en/sentences/show/9000001","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","text_licence":"CC BY 2.0 FR","audio_licence":"CC BY 4.0","loudness_lufs":-16,"true_peak_dbtp":-2.3}
        {"pair_id":9000002,"ja":"invented Japanese 2","en":"invented English 2","en_id":9100002,"audio_id":9200002,"audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":3,"ja_length":9,"source_url":"https://tatoeba.example/en/sentences/show/9000002","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000002; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","text_licence":"CC BY 2.0 FR","audio_licence":"CC BY 4.0","loudness_lufs":-16,"true_peak_dbtp":-1.75}
        """;

    private const string ReadingsField = ""","readings":[{"text":"invented","reading":"reading placeholder"},{"text":" Japanese 1"}]""";

    private const string ItemStoreJson = """{"items":[{"item_id":"https://news.example/articles/1","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Invented title","lead":"Invented lead.","published_at":"2026-12-15T06:30:00+00:00","fetched_at":"2026-12-15T06:45:00+00:00","url":"https://news.example/articles/1#top"},{"item_id":"https://news.example/articles/2","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Second invented title","lead":"","published_at":null,"fetched_at":"2026-12-15T06:46:00+00:00","url":"https://news.example/articles/2"}]}""";

    private const string M1HostFile = """{"host":"HOST","stop_reason":"http_403","next_fetch_at":"2026-12-15T09:00:00+00:00","current_interval":21600,"feed_floor":3600,"request_day":"2026-12-15","request_count":7,"robots":{"fetched_at":"2026-12-15T05:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{"https://feed.example/rss":{"etag":"\"v1\"","last_modified":"Mon, 14 Dec 2026 23:00:00 GMT"}}}""";

    /// <summary>A host file of the eighth build: a hold until 09:00, 18 requests of the day and a good robots.txt read of 05:30. STOP is its stop reason.</summary>
    private const string EighthBuildHostFile = """{"host":"HOST","stop_reason":STOP,"next_fetch_at":"2026-12-15T09:30:00+00:00","current_interval":21600,"feed_floor":7200,"request_day":"2026-12-15","request_count":18,"robots":{"fetched_at":"2026-12-15T05:30:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{"FEED":{"etag":"\u0022v8\u0022","last_modified":"Mon, 14 Dec 2026 23:00:00 GMT"}},"robots_good_read":{"fetched_at":"2026-12-15T05:30:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"robots_failed_at":null,"next_request_at":"2026-12-15T05:31:00+00:00","backoff_until":"2026-12-15T09:00:00+00:00","last_request_at":"2026-12-15T05:31:00+00:00","last_outcome":"503"}""";

    private const string OtherFeedUrl = "https://feed.example/other";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-compat-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A second-build as-run log reads with every record (eight lines, the programme-level <c>content_omitted</c> and
    /// <c>news_omitted</c> lines included), and the played, aired and pair-airing sets have the second-build values.
    /// </summary>
    [Fact]
    public async Task AsRunIndex_SecondBuildLog_ReadsEveryRecordAndGivesTheSecondBuildSetsAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        await File.WriteAllTextAsync(paths.AsRun, AsRunLines + "\n", TestContext.Current.CancellationToken);
        AsRunIndex reader = new(paths, new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero)), NullLogger<AsRunIndex>.Instance);

        // Act
        IReadOnlyList<AsRunEntry> aired = reader.RecordsOf("2026-12-17");
        IReadOnlyList<AsRunEntry> omitted = reader.RecordsOf("2026-12-18");
        IReadOnlyList<AsRunEntry> newsOmitted = reader.RecordsOf("2026-12-16");

        // Assert
        Assert.Equal([3, 4, 5, 6], aired.Select(r => r.EntryIndex!.Value));
        Assert.Equal([EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.PairJapanese, EntryKind.PairEnglish], aired.Select(r => r.Kind));
        Assert.Equal([(AsRunOutcome.Played, null), (AsRunOutcome.Skipped, AsRunReason.HardOut), (AsRunOutcome.Played, null), (AsRunOutcome.Played, null)], aired.Select(r => (r.Outcome, r.Reason)));
        AsRunEntry contentOmitted = Assert.Single(omitted);
        Assert.Equal((EntryKind.Programme, null, AsRunOutcome.Skipped, AsRunReason.ContentOmitted), (contentOmitted.Kind, contentOmitted.EntryIndex, contentOmitted.Outcome, contentOmitted.Reason));
        AsRunEntry newsOmittedRecord = Assert.Single(newsOmitted);
        Assert.Equal((EntryKind.Programme, null, AsRunOutcome.Skipped, AsRunReason.NewsOmitted), (newsOmittedRecord.Kind, newsOmittedRecord.EntryIndex, newsOmittedRecord.Outcome, newsOmittedRecord.Reason));
        Assert.Equal(["2026-12-16", "2026-12-17", "2026-12-17.1", "2026-12-18"], reader.ProgrammeIds().Order(StringComparer.Ordinal));
        Assert.Equal(["https://news.example/articles/1", "https://news.example/articles/3"], reader.PlayedItemIds().Order(StringComparer.Ordinal));
        Assert.Equal(["https://news.example/articles/1"], reader.AiredItemIds());
        Assert.Equal([("9000001", 1)], reader.PairAirings(scheduledOnly: true).Select(a => (a.Key, a.Value)));
        Assert.Equal([("9000001", 1), ("9000002", 1)], reader.PairAirings(scheduledOnly: false).OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => (a.Key, a.Value)));
    }

    /// <summary>
    /// A fourth-build as-run log, with <c>ended</c> lines only, gives the fourth-build answers: the aired items, pairs and episodes,
    /// the terminal programmes, and both its aired and its skipped programme have ended.
    /// </summary>
    [Fact]
    public async Task AsRunIndex_FourthBuildLog_GivesTheFourthBuildAnswersAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        await File.WriteAllTextAsync(paths.AsRun, FourthBuildAsRunLines + "\n", TestContext.Current.CancellationToken);
        AsRunIndex reader = new(paths, new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero)), NullLogger<AsRunIndex>.Instance);
        RunningOrder order = new(
            "2026-12-23",
            new DateTimeOffset(2026, 12, 23, 7, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
            [.. Enumerable.Range(0, 4).Select(i => PlayoutRig.Entry(i, i, EntryKind.NewsItem, 10, 0))]);

        // Act
        IReadOnlyList<AsRunEntry> aired = reader.RecordsOf("2026-12-23");
        IReadOnlyList<AsRunEntry> skipped = reader.RecordsOf("2026-12-22");

        // Assert
        Assert.Equal(5, aired.Count + skipped.Count);
        Assert.Equal(["https://news.example/articles/7"], reader.AiredItemIds());
        Assert.Equal([("9000007", 1)], reader.PairAirings(scheduledOnly: true).Select(a => (a.Key, a.Value)));
        Assert.Equal(
            [new EpisodeAiring("first-dated-show", "episode-7", new DateTimeOffset(2026, 12, 23, 7, 10, 50, TimeSpan.Zero), 0, null)],
            reader.EpisodeAirings("first-dated-show"));
        Assert.Equal(["2026-12-22"], reader.TerminalProgrammes().Keys);
        Assert.True(AsRunIndex.HasEnded(aired, order));
        Assert.True(AsRunIndex.HasEnded(skipped, order: null));
    }

    /// <summary>
    /// An as-run log with <c>started</c> lines and an <c>interrupted</c> item is written back unchanged; the cut item has ended and
    /// has not aired, and the pair after it has aired.
    /// </summary>
    [Fact]
    public async Task AsRunIndex_LogWithInterruptedRecord_ReadsEveryRecordUnchangedAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        await File.WriteAllTextAsync(paths.AsRun, InterruptedAsRunLines + "\n", TestContext.Current.CancellationToken);
        AsRunIndex reader = new(paths, new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero)), NullLogger<AsRunIndex>.Instance);
        RunningOrder order = new(
            "2026-12-24",
            new DateTimeOffset(2026, 12, 24, 7, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.Zero),
            [.. Enumerable.Range(0, 3).Select(i => PlayoutRig.Entry(i, i, EntryKind.NewsItem, 10, 0))]);

        // Act
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-24");

        // Assert
        Assert.Equal(InterruptedAsRunLines.Split('\n'), records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
        Assert.Equal((1, AsRunEvent.Ended, AsRunOutcome.Interrupted, null), (records[3].EntryIndex, records[3].Event, records[3].Outcome, records[3].Reason));
        Assert.Empty(reader.AiredItemIds());
        Assert.Equal([("9000008", 1)], reader.PairAirings(scheduledOnly: true).Select(a => (a.Key, a.Value)));
        Assert.True(AsRunIndex.HasEnded(records, order));
    }

    /// <summary>A running order of an earlier build with pairs, links and an episode reads through the store and is written back unchanged.</summary>
    [Fact]
    public async Task RunningOrderStore_OrderWithEpisode_ReadsAndWritesItUnchangedAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        string file = paths.RunningOrder("2026-12-26");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, EpisodeOrderJson, TestContext.Current.CancellationToken);
        RunningOrderStore store = new(paths);

        // Act
        RunningOrder? order = await store.ReadAsync("2026-12-26", TestContext.Current.CancellationToken);
        await store.WriteAsync(order!, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [EntryKind.Ident, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff],
            order!.Entries.Select(e => e.Kind));
        Assert.Equal(EpisodeOrderJson, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An as-run log of the build before the feed id is written back unchanged; its episode of a scheduled programme aired for the show
    /// that the caller names, and that of the development run counts only as a play of that show.
    /// </summary>
    [Fact]
    public async Task AsRunIndex_EighthBuildLog_CountsItsEpisodesForTheNamedShowAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        string[] lines = EighthBuildAsRunLines.Split('\n');
        await File.WriteAllLinesAsync(paths.AsRun, lines.Take(2), TestContext.Current.CancellationToken);
        AsRunIndex reader = new(paths, new FakeTimeProvider(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero)), NullLogger<AsRunIndex>.Instance);

        // Act
        IReadOnlySet<string> playedByTheDevelopmentRun = reader.PlayedFeedIds("first-dated-show");
        await File.AppendAllLinesAsync(paths.AsRun, lines.Skip(2), TestContext.Current.CancellationToken);
        IReadOnlyList<AsRunEntry> records = [.. reader.RecordsOf("2026-12-26.1"), .. reader.RecordsOf("2026-12-26")];

        // Assert
        Assert.Equal(lines, records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
        Assert.All(records, r => Assert.Null(r.FeedId));
        Assert.Equal(
            [new EpisodeAiring("first-dated-show", "episode-9", new DateTimeOffset(2026, 12, 26, 7, 12, 10, TimeSpan.Zero), 0, null)],
            reader.EpisodeAirings("first-dated-show"));
        Assert.Equal(["first-dated-show"], playedByTheDevelopmentRun);
    }

    /// <summary>An episode store of the build before the stated size reads with every field, and its episode file is found.</summary>
    [Fact]
    public async Task ReadAsync_EighthBuildEpisodeStoreWithItsFile_ReadsEveryFieldAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        byte[] file = GeneratedMp3.Build(25);
        string sha256 = GeneratedMp3.Sha256(file);
        Directory.CreateDirectory(paths.Episodes);
        await File.WriteAllBytesAsync(Path.Combine(this._stateRoot, "episodes", sha256 + ".mp3"), file, TestContext.Current.CancellationToken);
        string storeFile = Path.Combine(this._stateRoot, "source", "radio-podcast-en", "episodes.json");
        Directory.CreateDirectory(Path.GetDirectoryName(storeFile)!);
        await File.WriteAllTextAsync(storeFile, EpisodeStoreJson.Replace("FILE", sha256, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._stateRoot, NullLogger<EpisodeStore>.Instance);

        // Act
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync("radio-podcast-en", TestContext.Current.CancellationToken);

        // Assert
        DateOnly terms = new(2026, 12, 20);
        Assert.Equal(
            [
                new EpisodeRecord("episode-9", "Invented Show", "Invented episode", "https://media.example/9.mp3", 660, new DateTimeOffset(2026, 12, 26, 5, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 26, 6, 30, 0, TimeSpan.Zero), "Invented credit line", "https://podcast.example/", terms, new DateTimeOffset(2026, 12, 26, 6, 46, 0, TimeSpan.Zero), sha256, 659.3),
                new EpisodeRecord("episode-8", "Invented Show", "Earlier invented episode", "https://media.example/8.mp3", null, null, new DateTimeOffset(2026, 12, 25, 6, 30, 0, TimeSpan.Zero), "Invented credit line", "https://podcast.example/", terms),
            ],
            episodes);
        Assert.True(store.IsStored(sha256));
    }

    /// <summary>
    /// An episode that aired in a scheduled programme of the build before the feed id is not chosen again: the older one of the dated show
    /// plays, also when a lasting show is before that show in the feed list.
    /// </summary>
    /// <param name="lastingShowFirst">Whether a lasting show is the first podcast feed of the list.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_EpisodeAiredByTheEighthBuild_IsNotChosenAgainAsync(bool lastingShowFirst)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            if (lastingShowFirst)
            {
                DirectorTestHost.AddShow(values, 2, DirectorTestHost.Show("lasting-show") with { Kind = ShowKind.Lasting, MaxItemAge = null });
                DirectorTestHost.AddShow(values, 3, DirectorTestHost.PodcastShow);
            }
        });
        EpisodeRecord aired = rig.Episode(1, storedFrames: 25, tag: "aired");
        EpisodeRecord older = rig.Episode(2, storedFrames: 25, tag: "older");
        await rig.SeedEpisodesAsync(aired, older with { PublishedAt = aired.PublishedAt!.Value.AddHours(-2) });
        const string Aired = """{"programme_id":"2026-12-14","entry_index":5,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2026-12-14T07:00:00+00:00","at":"2026-12-14T07:12:10+00:00","outcome":"played","reason":null}""";
        string asRun = new StateRootPaths(rig.Host.StateRoot).AsRun;
        Directory.CreateDirectory(Path.GetDirectoryName(asRun)!);
        await File.AppendAllTextAsync(asRun, Aired + "\n", TestContext.Current.CancellationToken);

        // Act
        SegmentResult podcast = await rig.CandidateAsync(ProgrammeRig.Window());

        // Assert
        Assert.Equal(["https://podcast.example/episodes/2"], podcast.Entries.SelectMany(e => e.RefIds));
    }

    /// <summary>A running order of the ninth build, with a replayed episode of a named show, reads through the store and is written back unchanged.</summary>
    [Fact]
    public async Task RunningOrderStore_NinthBuildOrder_ReadsAndWritesItUnchangedAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        string file = Path.Combine(this._stateRoot, "running-orders", "2026-12-29.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, NinthBuildOrderJson, TestContext.Current.CancellationToken);
        RunningOrderStore store = new(paths);

        // Act
        RunningOrder? order = await store.ReadAsync("2026-12-29", TestContext.Current.CancellationToken);
        await store.WriteAsync(order!, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([EntryKind.Ident, EntryKind.NewsItem, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff], order!.Entries.Select(e => e.Kind));
        Assert.Equal(("invented-show", true, "https://podcast.example/"), (order.Entries[3].FeedId, order.Entries[3].Replay, order.Entries[3].PublisherLink));
        Assert.Equal(NinthBuildOrderJson, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>An as-run log of the ninth build reads with every record unchanged; its news item and its episode of a named show have aired.</summary>
    [Fact]
    public async Task AsRunIndex_NinthBuildLog_ReadsEveryRecordUnchangedAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        string file = Path.Combine(this._stateRoot, "as-run", "as-run.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, NinthBuildAsRunLines + "\n", TestContext.Current.CancellationToken);
        AsRunIndex reader = new(paths, new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero)), NullLogger<AsRunIndex>.Instance);

        // Act
        IReadOnlyList<AsRunEntry> records = reader.RecordsOf("2026-12-29");

        // Assert
        Assert.Equal(NinthBuildAsRunLines.Split('\n'), records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
        Assert.Equal(["https://news.example/articles/29"], reader.AiredItemIds());
        Assert.Equal(
            [new EpisodeAiring("invented-show", "episode-9", new DateTimeOffset(2026, 12, 29, 7, 11, 15, TimeSpan.Zero), 0, null)],
            reader.EpisodeAirings(unnamedFeedId: null));
    }

    /// <summary>An item store of the ninth build reads through the item store with every field of both items, and is written in the same form.</summary>
    [Fact]
    public async Task LatestItemsAsync_NinthBuildItemStore_ReadsEveryFieldAsync()
    {
        // Arrange
        string file = Path.Combine(this._stateRoot, "source", "mainichi-en", "items.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, NinthBuildItemStoreJson, TestContext.Current.CancellationToken);
        using ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(), NullLogger<ItemStore>.Instance);

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);

        // Assert
        DateTimeOffset fetched = new(2026, 12, 29, 6, 40, 0, TimeSpan.Zero);
        Assert.Equal(
            [
                new FeedItem("https://news.example/articles/29", "mainichi-en", "The Mainichi", "Invented title", "Invented lead.", new DateTimeOffset(2026, 12, 29, 6, 30, 0, TimeSpan.Zero), fetched, "https://news.example/articles/29#top"),
                new FeedItem("https://news.example/articles/30", "mainichi-en", "The Mainichi", "第二の題名", string.Empty, null, fetched, "https://news.example/articles/20261229/k00/00m/010/000030000c"),
            ],
            items);
        Assert.Equal(NinthBuildItemStoreJson, JsonSerializer.Serialize(new ItemStore.StoreFile(items), RecordJson.Options));
    }

    /// <summary>A running order of the tenth build, with a news item, a pair and an episode, reads through the store and is written back unchanged.</summary>
    [Fact]
    public async Task RunningOrderStore_TenthBuildOrder_ReadsAndWritesItUnchangedAsync()
    {
        // Arrange
        string file = await this.WriteStateAsync(TenthBuildOrderJson, "running-orders", "2026-12-30.json");
        RunningOrderStore store = new(new StateRootPaths(this._stateRoot));

        // Act
        RunningOrder? order = await store.ReadAsync("2026-12-30", TestContext.Current.CancellationToken);
        await store.WriteAsync(order!, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([EntryKind.Ident, EntryKind.NewsItem, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Episode, EntryKind.SignOff], order!.Entries.Select(e => e.Kind));
        Assert.Equal(TenthBuildOrderJson, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>An as-run log of the tenth build reads with every record unchanged.</summary>
    [Fact]
    public async Task AsRunLog_TenthBuild_ReadsEveryRecordUnchangedAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildAsRunLines + "\n", "as-run", "as-run.jsonl");

        // Act
        IReadOnlyList<AsRunEntry> records = this.ReadAsRun().Records;

        // Assert
        Assert.Equal(TenthBuildAsRunLines.Split('\n'), records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
    }

    /// <summary>An item store of the tenth build reads through the item store and is written in the same form.</summary>
    [Fact]
    public async Task LatestItemsAsync_TenthBuildItemStore_ReadsTheItemAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildItemStoreJson, "source", "mainichi-en", "items.json");
        using ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(), NullLogger<ItemStore>.Instance);

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TenthBuildItemStoreJson, JsonSerializer.Serialize(new ItemStore.StoreFile(items), RecordJson.Options));
    }

    /// <summary>An episode store of the tenth build reads with every field, and the file of its archive is found and listed.</summary>
    [Fact]
    public async Task ReadAsync_TenthBuildEpisodeStoreWithItsArchive_ReadsTheRecordAndFindsTheFileAsync()
    {
        // Arrange
        byte[] audio = GeneratedMp3.Build(25);
        string sha256 = GeneratedMp3.Sha256(audio);
        Directory.CreateDirectory(Path.Combine(this._stateRoot, "episodes"));
        await File.WriteAllBytesAsync(Path.Combine(this._stateRoot, "episodes", sha256 + ".mp3"), audio, TestContext.Current.CancellationToken);
        await this.WriteStateAsync(TenthBuildEpisodeStoreJson.Replace("FILE", sha256, StringComparison.Ordinal), "source", "invented-show", "episodes.json");
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._stateRoot, NullLogger<EpisodeStore>.Instance);

        // Act
        IReadOnlyList<EpisodeRecord>? episodes = await store.ReadAsync("invented-show", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new EpisodeRecord("episode-10", "Invented Show", "Invented episode", "https://media.example/10.mp3", 660, new DateTimeOffset(2026, 12, 30, 5, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 30, 6, 30, 0, TimeSpan.Zero), "Invented credit line", "https://podcast.example/", new DateOnly(2026, 12, 20), new DateTimeOffset(2026, 12, 30, 6, 46, 0, TimeSpan.Zero), sha256, 659.3, 5280000),
            Assert.Single(episodes!));
        Assert.True(store.IsStored(sha256));
        Assert.Equal([sha256 + ".mp3"], store.Files().Select(f => f.Name));
    }

    /// <summary>A fetch state of the tenth build reads with its count, its validators and the wait of its feed.</summary>
    [Fact]
    public async Task ReadAsync_TenthBuildHostFile_ReadsTheCountTheValidatorsAndTheFeedWaitAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildHostFile, "source", "hosts", "podcast.example.json");
        FetchStateStore store = new(new StateRootPaths(this._stateRoot));

        // Act
        FetchState state = (await store.ReadAsync("podcast.example", TestContext.Current.CancellationToken))!;

        // Assert
        DateTimeOffset requested = new(2026, 12, 30, 6, 30, 0, TimeSpan.Zero);
        DateTimeOffset next = requested.AddDays(1);
        Assert.Equal((next, 86400.0, new DateOnly(2026, 12, 30), 3, requested, "200"), (state.NextFetchAt, state.CurrentInterval, state.RequestDay, state.RequestCount, state.LastRequestAt, state.LastOutcome));
        Assert.Equal(new FeedValidators("\"v10\"", null), state.Validators["https://podcast.example/rss"]);
        FeedFetchState feed = state.Feed("https://podcast.example/rss")!;
        Assert.Equal((next, 3600.0, requested, "200"), (feed.NextFetchAt, feed.FeedFloor, feed.LastRequestAt, feed.LastOutcome));
    }

    /// <summary>A pool of the tenth build, with readings, reads with every record and is written back byte for byte.</summary>
    [Fact]
    public async Task JsonLines_TenthBuildPool_ReadsAndWritesItUnchangedAsync()
    {
        // Arrange
        string file = await this.WriteStateAsync(TenthBuildPoolLine + "\n", "pool.jsonl");

        // Act
        (IReadOnlyList<PairRecord> records, int skipped) = JsonLines.ReadCounted<PairRecord>(file, NullLogger.Instance);
        await JsonLines.WriteAllAsync(file, records, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, skipped);
        Assert.Equal(["reading placeholder", null], Assert.Single(records).Readings!.Select(r => r.Reading));
        Assert.Equal(TenthBuildPoolLine + "\n", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>The news item that the tenth build played counts as aired.</summary>
    [Fact]
    public async Task AsRunLog_TenthBuild_ItsNewsItemHasAiredAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildAsRunLines + "\n", "as-run", "as-run.jsonl");

        // Act
        IReadOnlySet<string> aired = this.ReadAsRun().AiredItems;

        // Assert
        Assert.Equal(["https://news.example/articles/30"], aired);
    }

    /// <summary>The pair that the tenth build played counts as aired once.</summary>
    [Fact]
    public async Task AsRunLog_TenthBuild_ItsPairHasAiredAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildAsRunLines + "\n", "as-run", "as-run.jsonl");

        // Act
        IReadOnlyDictionary<string, int> airings = this.ReadAsRun().PairAirings;

        // Assert
        Assert.Equal([("9000010", 1)], airings.Select(a => (a.Key, a.Value)));
    }

    /// <summary>The episode that the tenth build played counts as aired for its show.</summary>
    [Fact]
    public async Task AsRunLog_TenthBuild_ItsEpisodeHasAiredAsync()
    {
        // Arrange
        await this.WriteStateAsync(TenthBuildAsRunLines + "\n", "as-run", "as-run.jsonl");

        // Act
        IReadOnlyList<EpisodeAiring> airings = this.ReadAsRun().Episodes;

        // Assert
        Assert.Equal([new EpisodeAiring("invented-show", "episode-10", new DateTimeOffset(2026, 12, 30, 7, 11, 23, TimeSpan.Zero), 0, null)], airings);
    }

    /// <summary>Writes a state file below the state root, as a build left it, and returns its path.</summary>
    private async Task<string> WriteStateAsync(string content, params string[] parts)
    {
        string file = Path.Combine([this._stateRoot, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return file;
    }

    /// <summary>The as-run log of the state root as the director reads it: every record and what has aired.</summary>
    private (IReadOnlyList<AsRunEntry> Records, IReadOnlySet<string> AiredItems, IReadOnlyDictionary<string, int> PairAirings, IReadOnlyList<EpisodeAiring> Episodes) ReadAsRun()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        AsRunIndex index = new(new StateRootPaths(this._stateRoot), time, NullLogger<AsRunIndex>.Instance);
        return ([.. index.RecordsOf("2026-12-30"), .. index.RecordsOf("2026-12-31")], index.AiredItemIds(), index.PairAirings(scheduledOnly: true), index.EpisodeAirings(unnamedFeedId: null));
    }

    /// <summary>A pool without readings reads with every record, each with no readings, and is written back byte for byte.</summary>
    [Fact]
    public async Task JsonLines_PoolWithoutReadings_ReadsAndWritesItUnchangedAsync()
    {
        // Arrange
        string file = Path.Combine(this._stateRoot, "pool.jsonl");
        await File.WriteAllTextAsync(file, PoolLines + "\n", TestContext.Current.CancellationToken);

        // Act
        (IReadOnlyList<PairRecord> records, int skipped) = JsonLines.ReadCounted<PairRecord>(file, NullLogger.Instance);
        await JsonLines.WriteAllAsync(file, records, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, skipped);
        Assert.Equal([9000001L, 9000002L], records.Select(r => r.PairId));
        Assert.All(records, r => Assert.Null(r.Readings));
        Assert.Equal(PoolLines + "\n", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    /// <summary>The pool record of the build before the readings reads a pool with readings: every record, every field that it knows.</summary>
    [Fact]
    public async Task JsonLines_PoolWithReadings_ReadsWithTheRecordWithoutReadingsAsync()
    {
        // Arrange
        string file = Path.Combine(this._stateRoot, "pool.jsonl");
        string[] lines = PoolLines.Split('\n');
        await File.WriteAllLinesAsync(file, [lines[0][..^1] + ReadingsField + "}", lines[1]], TestContext.Current.CancellationToken);

        // Act
        (IReadOnlyList<SeventhBuildPairRecord> records, int skipped) = JsonLines.ReadCounted<SeventhBuildPairRecord>(file, NullLogger.Instance);

        // Assert
        Assert.Equal(0, skipped);
        Assert.Equal(lines, records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options)));
    }

    /// <summary>A first-build item store reads through the item store with every field of both items.</summary>
    [Fact]
    public async Task LatestItemsAsync_FirstBuildItemStore_ReadsEveryFieldAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Items("mainichi-en"))!);
        await File.WriteAllTextAsync(paths.Items("mainichi-en"), ItemStoreJson, TestContext.Current.CancellationToken);
        using ItemStore store = TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(), NullLogger<ItemStore>.Instance);

        // Act
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync("mainichi-en", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                new FeedItem("https://news.example/articles/1", "mainichi-en", "The Mainichi", "Invented title", "Invented lead.", new DateTimeOffset(2026, 12, 15, 6, 30, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero), "https://news.example/articles/1#top"),
                new FeedItem("https://news.example/articles/2", "mainichi-en", "The Mainichi", "Second invented title", string.Empty, null, new DateTimeOffset(2026, 12, 15, 6, 46, 0, TimeSpan.Zero), "https://news.example/articles/2"),
            ],
            items);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(paths.Items("mainichi-en"))!, "items.json.bad-*"));
    }

    /// <summary>
    /// A first-build host state file reads with every field, and a stored <c>http_403</c> stop sends no feed request.
    /// The field <c>backoff_until</c> is absent and reads as null.
    /// </summary>
    [Fact]
    public async Task ReadAsync_FirstBuildHostFileWithStop_ReadsEveryFieldAndSendsNoRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string folder = Path.Combine(rig.StateRoot, "source", "hosts");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, rig.Host + ".json"), M1HostFile.Replace("HOST", rig.Host, StringComparison.Ordinal), TestContext.Current.CancellationToken);

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(state);
        Assert.Equal(rig.Host, state.Host);
        Assert.Equal("http_403", state.StopReason);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), state.NextFetchAt);
        Assert.Equal(21600, state.CurrentInterval);
        Assert.Equal(3600, state.FeedFloor);
        Assert.Equal(new DateOnly(2026, 12, 15), state.RequestDay);
        Assert.Equal(7, state.RequestCount);
        Assert.Equal(new RobotsCache(new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero), RobotsStatus.Rules, "User-agent: *\nAllow: /\n"), state.Robots);
        Assert.Equal(new FeedValidators("\"v1\"", "Mon, 14 Dec 2026 23:00:00 GMT"), Assert.Single(state.Validators).Value);
        Assert.Null(state.RobotsGoodRead);
        Assert.Null(state.RobotsFailedAt);
        Assert.Null(state.NextRequestAt);
        Assert.Null(state.BackoffUntil);
        Assert.Equal(FeedFetchKind.Stopped, fetch.Kind);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>
    /// A host file of the build before the state of each feed reads with every field and is written back unchanged, and its stop still
    /// holds: no request.
    /// </summary>
    [Fact]
    public async Task ReadAsync_EighthBuildHostFileWithStop_KeepsEveryFieldAndSendsNoRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        string json = await WriteEighthBuildHostFileAsync(rig, "\"http_451\"");
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 16, 9, 30, 0, TimeSpan.Zero));

        // Act
        FetchState? state = await rig.Store.ReadAsync(rig.Host, TestContext.Current.CancellationToken);
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(json, JsonSerializer.Serialize(state, RecordJson.Options));
        Assert.Equal("http_451", state!.StopReason);
        Assert.Equal(FeedFetchKind.Stopped, fetch.Kind);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>
    /// The hold, the next fetch, the floor, the count of the day and the validators of an eighth-build host file still hold: nothing is
    /// sent before the next fetch time, then one conditional request, and at the cap of 20 the next one is not sent.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_EighthBuildHostFile_KeepsItsWaitsCountAndValidatorsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await WriteEighthBuildHostFileAsync(rig, "null");
        rig.Server.Script(rig.Feed.Url.AbsolutePath, FeedAnswer.Status(503) with { RetryAfter = "60" }, FeedAnswer.Redirect("/moved"));
        FetchEtiquette etiquette = rig.Etiquette();
        rig.Time.SetUtcNow(new DateTimeOffset(2026, 12, 15, 9, 29, 59, TimeSpan.Zero));

        // Act
        FeedFetch early = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        int before = rig.Server.Requests.Count;
        rig.Time.SetUtcNow(early.NextFetchAt);
        FeedFetch due = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.SetUtcNow(due.NextFetchAt);
        FeedFetch capped = await etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.NotDue, early.Kind);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero), early.NextFetchAt);
        Assert.Equal(0, before);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 11, 30, 0, TimeSpan.Zero), due.NextFetchAt);
        Assert.Equal(FeedFetchKind.Capped, capped.Kind);
        Assert.Equal([rig.Feed.Url.AbsolutePath, rig.Feed.Url.AbsolutePath], rig.Server.Requests.Select(r => r.Path));
        Assert.Equal("\"v8\"", rig.Server.Requests[0].Header("if-none-match"));
        Assert.Equal("Mon, 14 Dec 2026 23:00:00 GMT", rig.Server.Requests[0].Header("if-modified-since"));
        Assert.Equal(20, (await rig.StateAsync()).RequestCount);
    }

    /// <summary>
    /// The next fetch and the floor of an eighth-build host file belong to the feed that has validators in it. They stay with that feed
    /// when another feed of the host is written first, and the other feed does not take them.
    /// </summary>
    [Fact]
    public async Task WithFeed_EighthBuildHostFileAndAnotherFeedFirst_KeepsTheWaitOfItsOwnFeedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await WriteEighthBuildHostFileAsync(rig, "null");
        FetchState read = await rig.StateAsync();
        FeedFetchState other = new(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), 0);

        // Act
        FeedFetchState? otherBefore = read.Feed(OtherFeedUrl);
        await rig.Store.WriteAsync(read.WithFeed(OtherFeedUrl, other), TestContext.Current.CancellationToken);
        FetchState written = await rig.StateAsync();

        // Assert
        FeedFetchState own = new(new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero), 7200);
        Assert.Null(otherBefore);
        Assert.Equal(own, read.Feed(rig.Feed.Url.AbsoluteUri));
        Assert.Equal(own, written.Feed(rig.Feed.Url.AbsoluteUri));
        Assert.Equal(other, written.Feed(OtherFeedUrl));
    }

    /// <summary>An eighth-build host file with no validators, of a feed that was never read, gives its next fetch to every feed of the host.</summary>
    [Fact]
    public async Task Feed_EighthBuildHostFileWithoutValidators_HoldsEveryFeedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await WriteEighthBuildHostFileAsync(rig, "null");
        FetchState read = (await rig.StateAsync()) with { Validators = new Dictionary<string, FeedValidators>(StringComparer.Ordinal) };

        // Act
        FeedFetchState?[] feeds = [read.Feed(rig.Feed.Url.AbsoluteUri), read.Feed(OtherFeedUrl)];

        // Assert
        Assert.All(feeds, f => Assert.Equal(new FeedFetchState(new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero), 7200), f));
    }

    /// <summary>
    /// A host file of this build with two feeds and the mark of a refused robots.txt has the literal form of the new fields, and the record
    /// of the eighth build, whose first nine fields must be there, reads its stop, hold, count and validators; the next fetch and the floor
    /// that it reads are the later and the larger one of the two feeds.
    /// </summary>
    [Fact]
    public async Task WriteAsync_HostFileOfThisBuild_ReadsWithTheEighthBuildRecordAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        await WriteEighthBuildHostFileAsync(rig, "\"http_403\"");
        FetchState state = (await rig.StateAsync())
            .WithFeed(rig.Feed.Url.AbsoluteUri, new FeedFetchState(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero), 3600))
            .WithFeed(OtherFeedUrl, new FeedFetchState(new DateTimeOffset(2026, 12, 16, 6, 12, 0, TimeSpan.Zero), 60, 86400, new DateOnly(2026, 12, 15), new DateTimeOffset(2026, 12, 15, 6, 12, 0, TimeSpan.Zero), "404")) with
        {
            RobotsForbidden = true,
        };

        // Act
        await rig.Store.WriteAsync(state, TestContext.Current.CancellationToken);
        string json = await File.ReadAllTextAsync(HostFile(rig), TestContext.Current.CancellationToken);
        EighthBuildFetchState? earlier = JsonSerializer.Deserialize<EighthBuildFetchState>(json, RecordJson.Options);

        // Assert
        const string Feeds = ""","feeds":{"FEED":{"next_fetch_at":"2026-12-15T12:00:00+00:00","feed_floor":3600},"https://feed.example/other":{"next_fetch_at":"2026-12-16T06:12:00+00:00","feed_floor":60,"gone_interval":86400,"last_programme_day":"2026-12-15","last_request_at":"2026-12-15T06:12:00+00:00","last_outcome":"404"}},"robots_forbidden":true}""";
        Assert.EndsWith(Feeds.Replace("FEED", rig.Feed.Url.AbsoluteUri, StringComparison.Ordinal), json, StringComparison.Ordinal);
        Assert.Equal(
            ["host", "stop_reason", "next_fetch_at", "current_interval", "feed_floor", "request_day", "request_count", "robots", "validators"],
            JsonElement.Parse(json).EnumerateObject().Select(p => p.Name).Take(9));
        Assert.NotNull(earlier);
        Assert.Equal((rig.Host, "http_403", 21600.0, new DateOnly(2026, 12, 15), 18), (earlier.Host, earlier.StopReason, earlier.CurrentInterval, earlier.RequestDay, earlier.RequestCount));
        Assert.Equal((new DateTimeOffset(2026, 12, 16, 6, 12, 0, TimeSpan.Zero), 3600.0), (earlier.NextFetchAt, earlier.FeedFloor));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), earlier.BackoffUntil);
        Assert.Equal(new FeedValidators("\"v8\"", "Mon, 14 Dec 2026 23:00:00 GMT"), Assert.Single(earlier.Validators).Value);
        Assert.Equal(state.RobotsGoodRead, earlier.RobotsGoodRead);
    }

    /// <summary>Writes the eighth-build host file of the rig's feed and returns its text.</summary>
    private static async Task<string> WriteEighthBuildHostFileAsync(FeedRig rig, string stopReason)
    {
        string json = EighthBuildHostFile
            .Replace("HOST", rig.Host, StringComparison.Ordinal)
            .Replace("FEED", rig.Feed.Url.AbsoluteUri, StringComparison.Ordinal)
            .Replace("STOP", stopReason, StringComparison.Ordinal);
        Directory.CreateDirectory(Path.GetDirectoryName(HostFile(rig))!);
        await File.WriteAllTextAsync(HostFile(rig), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
        return json;
    }

    private static string HostFile(FeedRig rig) => Path.Combine(rig.StateRoot, "source", "hosts", rig.Host + ".json");

    /// <summary>The host fetch state as the eighth build declares it: no state of each feed and no mark of a refused robots.txt.</summary>
    private sealed record EighthBuildFetchState(
        string Host,
        string? StopReason,
        DateTimeOffset NextFetchAt,
        double CurrentInterval,
        double FeedFloor,
        DateOnly RequestDay,
        int RequestCount,
        RobotsCache? Robots,
        IReadOnlyDictionary<string, FeedValidators> Validators,
        RobotsCache? RobotsGoodRead = null,
        DateTimeOffset? RobotsFailedAt = null,
        DateTimeOffset? NextRequestAt = null,
        DateTimeOffset? BackoffUntil = null,
        DateTimeOffset? LastRequestAt = null,
        string? LastOutcome = null);

    /// <summary>The pool record as the seventh build declares it: no readings.</summary>
    private sealed record SeventhBuildPairRecord(
        long PairId,
        string Ja,
        string En,
        long EnId,
        long AudioId,
        string AudioKey,
        double Seconds,
        int JaLength,
        string SourceUrl,
        string Credit,
        string TextLicence,
        string AudioLicence,
        double LoudnessLufs,
        double TruePeakDbtp);
}
