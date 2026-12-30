// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Contracts;

/// <summary>
/// Round-trip tests of the handoff records through <see cref="RecordJson"/>: snake_case names,
/// snake_case string enums and UTC times with offset <c>+00:00</c>. The expected JSON is written as literals.
/// </summary>
public sealed class HandoffRecordTests
{
    private const string FeedId = "mainichi-en";
    private const string ItemId = "https://news.example/articles/1";
    private const string AudioKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);

    /// <summary>A feed item round-trips with its field names and UTC times.</summary>
    [Fact]
    public void FeedItem_RoundTrip_KeepsSnakeCaseFieldsAndUtcTimes()
    {
        // Arrange
        FeedItem item = new(ItemId, FeedId, "The Mainichi", "Invented title", "Invented lead.", s_start.AddMinutes(-30), s_start.AddMinutes(-15), ItemId + "#top");
        const string Expected = """{"item_id":"https://news.example/articles/1","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Invented title","lead":"Invented lead.","published_at":"2026-12-15T06:30:00+00:00","fetched_at":"2026-12-15T06:45:00+00:00","url":"https://news.example/articles/1#top"}""";

        // Act
        string json = JsonSerializer.Serialize(item, RecordJson.Options);
        FeedItem back = JsonSerializer.Deserialize<FeedItem>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(item, back);
    }

    /// <summary>A feed item without a published time writes null.</summary>
    [Fact]
    public void FeedItem_NoPublishedTime_WritesNull()
    {
        // Arrange
        FeedItem item = new(ItemId, FeedId, "The Mainichi", "Invented title", string.Empty, null, s_start, ItemId);

        // Act
        string json = JsonSerializer.Serialize(item, RecordJson.Options);

        // Assert
        Assert.Contains("\"published_at\":null", json, StringComparison.Ordinal);
        Assert.Null(JsonSerializer.Deserialize<FeedItem>(json, RecordJson.Options)!.PublishedAt);
    }

    /// <summary>A time with a non-zero offset is written in UTC with offset <c>+00:00</c>.</summary>
    [Fact]
    public void GateResult_TimeWithOffset_IsWrittenInUtc()
    {
        // Arrange
        DateTimeOffset tokyo = new(2026, 12, 15, 15, 47, 0, TimeSpan.FromHours(9));
        GateResult result = new(ItemId, GateVerdict.Pass, null, null, 0, "2026-12-15", FeedId, tokyo);

        // Act
        string json = JsonSerializer.Serialize(result, RecordJson.Options);

        // Assert
        Assert.Contains("\"at\":\"2026-12-15T06:47:00+00:00\"", json, StringComparison.Ordinal);
        Assert.Equal(tokyo, JsonSerializer.Deserialize<GateResult>(json, RecordJson.Options)!.At);
    }

    /// <summary>A nullable time with a non-zero offset is written in UTC with offset <c>+00:00</c>.</summary>
    [Fact]
    public void FeedItem_PublishedAtWithOffset_IsWrittenInUtc()
    {
        // Arrange
        FeedItem item = new(ItemId, FeedId, "The Mainichi", "Invented title", string.Empty, new DateTimeOffset(2026, 12, 15, 15, 30, 0, TimeSpan.FromHours(9)), s_start, ItemId);

        // Act
        string json = JsonSerializer.Serialize(item, RecordJson.Options);

        // Assert
        Assert.Contains("\"published_at\":\"2026-12-15T06:30:00+00:00\"", json, StringComparison.Ordinal);
    }

    /// <summary>A brief round-trips with its two fields.</summary>
    [Fact]
    public void Brief_RoundTrip_KeepsSnakeCaseFields()
    {
        // Arrange
        Brief brief = new(ItemId, "An invented brief.");
        const string Expected = """{"item_id":"https://news.example/articles/1","text":"An invented brief."}""";

        // Act
        string json = JsonSerializer.Serialize(brief, RecordJson.Options);
        Brief back = JsonSerializer.Deserialize<Brief>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(brief, back);
    }

    /// <summary>A gate result round-trips with its verdict and rule as snake_case strings.</summary>
    [Fact]
    public void GateResult_RoundTrip_KeepsSnakeCaseEnumsAndUtcTime()
    {
        // Arrange
        GateResult result = new(ItemId, GateVerdict.Drop, GateRule.Number, "two decades", 3, "2026-12-15", FeedId, s_start.AddMinutes(-13));
        const string Expected = """{"item_id":"https://news.example/articles/1","verdict":"drop","rule":"number","token":"two decades","overlap_score":3,"programme_id":"2026-12-15","feed_id":"mainichi-en","at":"2026-12-15T06:47:00+00:00"}""";

        // Act
        string json = JsonSerializer.Serialize(result, RecordJson.Options);
        GateResult back = JsonSerializer.Deserialize<GateResult>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(result, back);
    }

    /// <summary>Every gate verdict and rule has its contract text.</summary>
    [Theory]
    [InlineData(GateVerdict.Pass, "\"pass\"")]
    [InlineData(GateVerdict.Drop, "\"drop\"")]
    public void GateVerdict_EachValue_HasContractText(GateVerdict verdict, string expected)
    {
        // Arrange
        GateVerdict value = verdict;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>Every gate rule has its contract text.</summary>
    [Theory]
    [InlineData(GateRule.Number, "\"number\"")]
    [InlineData(GateRule.Name, "\"name\"")]
    [InlineData(GateRule.Overlap, "\"overlap\"")]
    [InlineData(GateRule.Empty, "\"empty\"")]
    [InlineData(GateRule.JapaneseText, "\"japanese_text\"")]
    [InlineData(GateRule.Institution, "\"institution\"")]
    public void GateRule_EachValue_HasContractText(GateRule rule, string expected)
    {
        // Arrange
        GateRule value = rule;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>A segment result round-trips with its entries.</summary>
    [Fact]
    public void SegmentResult_RoundTrip_KeepsSnakeCaseFieldsAndEntries()
    {
        // Arrange
        SegmentResult result = new(
            SegmentKind.News,
            SegmentStatus.Ready,
            null,
            [new SegmentEntry(EntryKind.NewsItem, AudioKey, 3.5, "An invented brief.", "The Mainichi", [ItemId])]);
        const string Expected = """{"kind":"news","status":"ready","reason":null,"entries":[{"kind":"news_item","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":3.5,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/1"]}]}""";

        // Act
        string json = JsonSerializer.Serialize(result, RecordJson.Options);
        SegmentResult back = JsonSerializer.Deserialize<SegmentResult>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>Every segment status and reason has its contract text.</summary>
    [Theory]
    [InlineData(SegmentStatus.Ready, "\"ready\"")]
    [InlineData(SegmentStatus.Fallback, "\"fallback\"")]
    [InlineData(SegmentStatus.Omitted, "\"omitted\"")]
    public void SegmentStatus_EachValue_HasContractText(SegmentStatus status, string expected)
    {
        // Arrange
        SegmentStatus value = status;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>Every segment failure reason has its contract text.</summary>
    [Theory]
    [InlineData(SegmentReason.SpeechUnavailable, "\"speech_unavailable\"")]
    [InlineData(SegmentReason.WriterUnavailable, "\"writer_unavailable\"")]
    [InlineData(SegmentReason.ContinuityFailed, "\"continuity_failed\"")]
    [InlineData(SegmentReason.NoItems, "\"no_items\"")]
    [InlineData(SegmentReason.AllItemsDropped, "\"all_items_dropped\"")]
    [InlineData(SegmentReason.BudgetExhausted, "\"budget_exhausted\"")]
    [InlineData(SegmentReason.ExecutorFailed, "\"executor_failed\"")]
    [InlineData(SegmentReason.PoolUnavailable, "\"pool_unavailable\"")]
    [InlineData(SegmentReason.NoCandidates, "\"no_candidates\"")]
    [InlineData(SegmentReason.EnglishFailed, "\"english_failed\"")]
    [InlineData(SegmentReason.NoEpisode, "\"no_episode\"")]
    [InlineData(SegmentReason.EpisodeTooLong, "\"episode_too_long\"")]
    [InlineData(SegmentReason.SourceStopped, "\"source_stopped\"")]
    [InlineData(SegmentReason.DownloadFailed, "\"download_failed\"")]
    [InlineData(SegmentReason.EpisodeUnreadable, "\"episode_unreadable\"")]
    [InlineData(SegmentReason.NotPlanned, "\"not_planned\"")]
    public void SegmentReason_EachValue_HasContractText(SegmentReason reason, string expected)
    {
        // Arrange
        SegmentReason value = reason;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>Every segment kind has its contract text.</summary>
    [Theory]
    [InlineData(SegmentKind.News, "\"news\"")]
    [InlineData(SegmentKind.Pairs, "\"pairs\"")]
    [InlineData(SegmentKind.Podcast, "\"podcast\"")]
    public void SegmentKind_EachValue_HasContractText(SegmentKind kind, string expected)
    {
        // Arrange
        SegmentKind value = kind;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>A pairs segment result round-trips with a Japanese and an English entry of one pair.</summary>
    [Fact]
    public void SegmentResult_PairsRoundTrip_KeepsPairEntries()
    {
        // Arrange
        const string Expected = """{"kind":"pairs","status":"ready","reason":null,"entries":[{"kind":"pair_japanese","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2.16,"display_text":"invented Japanese placeholder","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},{"kind":"pair_english","audio_key":"fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210","seconds":2.71,"display_text":"invented English placeholder","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]}]}""";

        // Act
        SegmentResult result = JsonSerializer.Deserialize<SegmentResult>(Expected, RecordJson.Options)!;
        string json = JsonSerializer.Serialize(result, RecordJson.Options);

        // Assert
        Assert.Equal((SegmentKind.Pairs, EntryKind.PairJapanese, EntryKind.PairEnglish), (result.Kind, result.Entries[0].Kind, result.Entries[1].Kind));
        Assert.Equal(Expected, json);
    }

    /// <summary>A running order with the Japanese and the English entry of one pair round-trips.</summary>
    [Fact]
    public void RunningOrder_PairEntriesRoundTrip_KeepsGainsAndGaps()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-20","start_at":"2026-12-20T07:00:00+00:00","hard_out_at":"2026-12-20T22:00:00+00:00","entries":[{"index":4,"unit":2,"kind":"pair_japanese","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2.16,"gap_after":3,"gain_db":-9,"display_text":"invented Japanese placeholder","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},{"index":5,"unit":2,"kind":"pair_english","audio_key":"fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210","seconds":2.71,"gap_after":0.5,"gain_db":0,"display_text":"invented English placeholder","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: contributor placeholder, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]}]}""";

        // Act
        RunningOrder order = JsonSerializer.Deserialize<RunningOrder>(Expected, RecordJson.Options)!;
        string json = JsonSerializer.Serialize(order, RecordJson.Options);

        // Assert
        Assert.Equal([EntryKind.PairJapanese, EntryKind.PairEnglish], order.Entries.Select(e => e.Kind));
        Assert.Equal(3, order.Entries[0].GapAfter);
        Assert.Equal(-9, order.Entries[0].GainDb);
        Assert.Equal(Expected, json);
    }

    /// <summary>A running order round-trips with its entries, gaps and gain.</summary>
    [Fact]
    public void RunningOrder_RoundTrip_KeepsSnakeCaseFieldsAndUtcTimes()
    {
        // Arrange
        RunningOrder order = new(
            "2026-12-15.1",
            s_start,
            s_start.AddHours(15),
            [
                new RunningOrderEntry(0, 0, EntryKind.Ident, AudioKey, 4.25, 0.5, -3, "An invented ident.", null, []),
                new RunningOrderEntry(1, 1, EntryKind.NewsItem, AudioKey, 3.5, 0, 0, "An invented brief.", "The Mainichi", [ItemId]),
            ]);
        const string Expected = """{"programme_id":"2026-12-15.1","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[{"index":0,"unit":0,"kind":"ident","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":4.25,"gap_after":0.5,"gain_db":-3,"display_text":"An invented ident.","credit":null,"ref_ids":[]},{"index":1,"unit":1,"kind":"news_item","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":3.5,"gap_after":0,"gain_db":0,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/1"]}]}""";

        // Act
        string json = JsonSerializer.Serialize(order, RecordJson.Options);
        RunningOrder back = JsonSerializer.Deserialize<RunningOrder>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>Every entry kind has its contract text.</summary>
    [Theory]
    [InlineData(EntryKind.Ident, "\"ident\"")]
    [InlineData(EntryKind.DateLine, "\"date_line\"")]
    [InlineData(EntryKind.Attribution, "\"attribution\"")]
    [InlineData(EntryKind.NewsItem, "\"news_item\"")]
    [InlineData(EntryKind.SignOff, "\"sign_off\"")]
    [InlineData(EntryKind.Programme, "\"programme\"")]
    [InlineData(EntryKind.PairJapanese, "\"pair_japanese\"")]
    [InlineData(EntryKind.PairEnglish, "\"pair_english\"")]
    [InlineData(EntryKind.Link, "\"link\"")]
    [InlineData(EntryKind.Episode, "\"episode\"")]
    [InlineData(EntryKind.Story, "\"story\"")]
    public void EntryKind_EachValue_HasContractText(EntryKind kind, string expected)
    {
        // Arrange
        EntryKind value = kind;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>An entry-level as-run record round-trips.</summary>
    [Fact]
    public void AsRunEntry_EntryRecord_RoundTripsAsContractExample()
    {
        // Arrange
        AsRunEntry entry = new("2026-12-15", 3, AsRunEvent.Ended, EntryKind.NewsItem, [ItemId], s_start, s_start.AddSeconds(41), AsRunOutcome.Played, null);
        const string Expected = """{"programme_id":"2026-12-15","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-15T07:00:00+00:00","at":"2026-12-15T07:00:41+00:00","outcome":"played","reason":null}""";

        // Act
        string json = JsonSerializer.Serialize(entry, RecordJson.Options);
        AsRunEntry back = JsonSerializer.Deserialize<AsRunEntry>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>A <c>started</c> as-run record round-trips with no outcome and no reason, also through the strict read of the state root.</summary>
    [Fact]
    public void AsRunEntry_StartedRecord_RoundTripsWithNullOutcomeAndReason()
    {
        // Arrange
        DateTimeOffset scheduled = new(2026, 12, 24, 7, 0, 0, TimeSpan.Zero);
        AsRunEntry entry = new("2026-12-24", 3, AsRunEvent.Started, EntryKind.NewsItem, [ItemId], scheduled, scheduled.AddSeconds(31), null, null);
        const string Expected = """{"programme_id":"2026-12-24","entry_index":3,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/1"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:31+00:00","outcome":null,"reason":null}""";

        // Act
        string json = JsonSerializer.Serialize(entry, RecordJson.Options);
        AsRunEntry back = JsonSerializer.Deserialize<AsRunEntry>(json, StateJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal((AsRunEvent.Started, null, null), (back.Event, back.Outcome, back.Reason));
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>An <c>interrupted</c> as-run record is an <c>ended</c> line with no reason and round-trips.</summary>
    [Fact]
    public void AsRunEntry_InterruptedRecord_RoundTripsWithNullReason()
    {
        // Arrange
        DateTimeOffset scheduled = new(2026, 12, 24, 7, 0, 0, TimeSpan.Zero);
        AsRunEntry entry = new("2026-12-24", 4, AsRunEvent.Ended, EntryKind.NewsItem, ["https://news.example/articles/2"], scheduled, scheduled.AddSeconds(80), AsRunOutcome.Interrupted, null);
        const string Expected = """{"programme_id":"2026-12-24","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:01:20+00:00","outcome":"interrupted","reason":null}""";

        // Act
        string json = JsonSerializer.Serialize(entry, RecordJson.Options);
        AsRunEntry back = JsonSerializer.Deserialize<AsRunEntry>(json, StateJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Interrupted, null), (back.Event, back.Outcome, back.Reason));
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>A programme-level as-run record round-trips.</summary>
    [Fact]
    public void AsRunEntry_ProgrammeRecord_RoundTripsAsContractExample()
    {
        // Arrange
        DateTimeOffset scheduled = s_start.AddDays(1);
        AsRunEntry entry = new("2026-12-16", null, AsRunEvent.Ended, EntryKind.Programme, [], scheduled, scheduled.AddMinutes(-15), AsRunOutcome.Skipped, AsRunReason.NewsOmitted);
        const string Expected = """{"programme_id":"2026-12-16","entry_index":null,"event":"ended","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-16T07:00:00+00:00","at":"2026-12-16T06:45:00+00:00","outcome":"skipped","reason":"news_omitted"}""";

        // Act
        string json = JsonSerializer.Serialize(entry, RecordJson.Options);
        AsRunEntry back = JsonSerializer.Deserialize<AsRunEntry>(json, RecordJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal(Expected, JsonSerializer.Serialize(back, RecordJson.Options));
    }

    /// <summary>An episode entry of a segment result has <c>feed_id</c> and <c>replay</c> as its last fields and round-trips through the strict read of the state root.</summary>
    [Fact]
    public void SegmentResult_EpisodeWithFeedIdAndReplay_RoundTripsWithThemLast()
    {
        // Arrange
        const string Expected = """{"kind":"podcast","status":"ready","reason":null,"entries":[{"kind":"episode","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2592.4,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://podcast.example/","feed_id":"invented-show","replay":true}]}""";

        // Act
        SegmentResult record = JsonSerializer.Deserialize<SegmentResult>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(("invented-show", true), (record.Entries[0].FeedId, record.Entries[0].Replay));
        Assert.Equal(Expected, json);
    }

    /// <summary>An episode entry of a segment result of an earlier build, with no <c>feed_id</c> and <c>replay</c>, is read as an episode with no feed id that is no replay, and written back unchanged.</summary>
    [Fact]
    public void SegmentResult_EpisodeOfEarlierBuild_ReadsNoFeedAndNoReplayAndLeavesTheFieldsOut()
    {
        // Arrange
        const string Expected = """{"kind":"podcast","status":"ready","reason":null,"entries":[{"kind":"episode","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2592.4,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://podcast.example/"}]}""";

        // Act
        SegmentResult record = JsonSerializer.Deserialize<SegmentResult>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal((null, false), (record.Entries[0].FeedId, record.Entries[0].Replay));
        Assert.Equal(Expected, json);
    }

    /// <summary>An episode entry of a running order has <c>feed_id</c> and <c>replay</c> as its last fields and round-trips through the strict read of the state root.</summary>
    [Fact]
    public void RunningOrder_EpisodeWithFeedIdAndReplay_RoundTripsWithThemLast()
    {
        // Arrange
        const string Expected = """{"programme_id":"2027-01-04","start_at":"2027-01-04T07:00:00+00:00","hard_out_at":"2027-01-04T22:00:00+00:00","entries":[{"index":21,"unit":9,"kind":"episode","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2592.4,"gap_after":0.5,"gain_db":-11,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://podcast.example/","feed_id":"invented-show","replay":true}]}""";

        // Act
        RunningOrder record = JsonSerializer.Deserialize<RunningOrder>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(("invented-show", true), (record.Entries[0].FeedId, record.Entries[0].Replay));
        Assert.Equal(Expected, json);
    }

    /// <summary>An episode entry of a running order of an earlier build, with no <c>feed_id</c> and <c>replay</c>, is read as an episode with no feed id that is no replay, and written back unchanged.</summary>
    [Fact]
    public void RunningOrder_EpisodeOfEarlierBuild_ReadsNoFeedAndNoReplayAndLeavesTheFieldsOut()
    {
        // Arrange
        const string Expected = """{"programme_id":"2027-01-04","start_at":"2027-01-04T07:00:00+00:00","hard_out_at":"2027-01-04T22:00:00+00:00","entries":[{"index":21,"unit":9,"kind":"episode","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2592.4,"gap_after":0.5,"gain_db":-11,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://podcast.example/"}]}""";

        // Act
        RunningOrder record = JsonSerializer.Deserialize<RunningOrder>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal((null, false), (record.Entries[0].FeedId, record.Entries[0].Replay));
        Assert.Equal(Expected, json);
    }

    /// <summary>An as-run record of an episode has <c>feed_id</c> as its last field and round-trips through the strict read of the state root.</summary>
    [Fact]
    public void AsRunEntry_EpisodeWithFeedId_RoundTripsWithItLast()
    {
        // Arrange
        const string Expected = """{"programme_id":"2027-01-04","entry_index":21,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2027-01-04T07:00:00+00:00","at":"2027-01-04T07:50:00+00:00","outcome":"played","reason":null,"feed_id":"invented-show"}""";

        // Act
        AsRunEntry record = JsonSerializer.Deserialize<AsRunEntry>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal("invented-show", record.FeedId);
        Assert.Equal(Expected, json);
    }

    /// <summary>An as-run record of an episode of an earlier build, with no <c>feed_id</c>, is read as null and written back unchanged.</summary>
    [Fact]
    public void AsRunEntry_EpisodeOfEarlierBuild_ReadsNullAndLeavesTheFieldOut()
    {
        // Arrange
        const string Expected = """{"programme_id":"2027-01-04","entry_index":21,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2027-01-04T07:00:00+00:00","at":"2027-01-04T07:50:00+00:00","outcome":"played","reason":null}""";

        // Act
        AsRunEntry record = JsonSerializer.Deserialize<AsRunEntry>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Null(record.FeedId);
        Assert.Equal(Expected, json);
    }

    /// <summary>Every as-run outcome has its contract text.</summary>
    [Theory]
    [InlineData(AsRunOutcome.Played, "\"played\"")]
    [InlineData(AsRunOutcome.Skipped, "\"skipped\"")]
    [InlineData(AsRunOutcome.Failed, "\"failed\"")]
    [InlineData(AsRunOutcome.Muted, "\"muted\"")]
    [InlineData(AsRunOutcome.Interrupted, "\"interrupted\"")]
    public void AsRunOutcome_EachValue_HasContractText(AsRunOutcome outcome, string expected)
    {
        // Arrange
        AsRunOutcome value = outcome;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>Every as-run reason of the closed lists has its contract text.</summary>
    [Theory]
    [InlineData(AsRunReason.MissedSlot, "\"missed_slot\"")]
    [InlineData(AsRunReason.PreparationTimeout, "\"preparation_timeout\"")]
    [InlineData(AsRunReason.PreparationFailed, "\"preparation_failed\"")]
    [InlineData(AsRunReason.WorkflowFailed, "\"workflow_failed\"")]
    [InlineData(AsRunReason.NewsOmitted, "\"news_omitted\"")]
    [InlineData(AsRunReason.IdentUnavailable, "\"ident_unavailable\"")]
    [InlineData(AsRunReason.RunningOrderFailed, "\"running_order_failed\"")]
    [InlineData(AsRunReason.RunningOrderUnreadable, "\"running_order_unreadable\"")]
    [InlineData(AsRunReason.SinkUnavailable, "\"sink_unavailable\"")]
    [InlineData(AsRunReason.HardOut, "\"hard_out\"")]
    [InlineData(AsRunReason.UnitIncomplete, "\"unit_incomplete\"")]
    [InlineData(AsRunReason.Shutdown, "\"shutdown\"")]
    [InlineData(AsRunReason.PlayerFailed, "\"player_failed\"")]
    [InlineData(AsRunReason.ContentOmitted, "\"content_omitted\"")]
    [InlineData(AsRunReason.Paused, "\"paused\"")]
    [InlineData(AsRunReason.NothingFits, "\"nothing_fits\"")]
    [InlineData(AsRunReason.NotRunning, "\"not_running\"")]
    public void AsRunReason_EachValue_HasContractText(AsRunReason reason, string expected)
    {
        // Arrange
        AsRunReason value = reason;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>An enum value outside the closed list is refused on read, and an integer is not a value.</summary>
    [Theory]
    [InlineData("\"maybe\"")]
    [InlineData("1")]
    public void GateVerdict_ValueOutsideList_IsRefused(string json)
    {
        // Arrange
        string text = json;

        // Act
        Exception? ex = Record.Exception(() => JsonSerializer.Deserialize<GateVerdict>(text, RecordJson.Options));

        // Assert
        Assert.IsType<JsonException>(ex);
    }

    /// <summary>The members that later features add are the last of their enums, so no earlier value changes.</summary>
    [Fact]
    public void Enums_AddedMembers_AreTheLastOfEachEnum()
    {
        // Arrange
        // Act
        SegmentKind[] kinds = Enum.GetValues<SegmentKind>();
        EntryKind[] entryKinds = Enum.GetValues<EntryKind>();
        UnitKind[] unitKinds = Enum.GetValues<UnitKind>();
        SegmentReason[] reasons = Enum.GetValues<SegmentReason>();
        AsRunEvent[] events = Enum.GetValues<AsRunEvent>();
        AsRunReason[] asRunReasons = Enum.GetValues<AsRunReason>();

        // Assert
        Assert.Equal(SegmentKind.Podcast, kinds[^1]);
        Assert.Equal([EntryKind.Link, EntryKind.Episode, EntryKind.Story], entryKinds[^3..]);
        Assert.Equal([UnitKind.SignOff, UnitKind.Story], unitKinds[^2..]);
        Assert.Equal(
            [SegmentReason.NoEpisode, SegmentReason.EpisodeTooLong, SegmentReason.SourceStopped, SegmentReason.DownloadFailed, SegmentReason.EpisodeUnreadable, SegmentReason.NotPlanned],
            reasons[^6..]);
        Assert.Equal([AsRunEvent.Started, AsRunEvent.Silence], events[^2..]);
        Assert.Equal([AsRunReason.ContentOmitted, AsRunReason.Paused, AsRunReason.NothingFits, AsRunReason.NotRunning], asRunReasons[^4..]);
    }

    /// <summary>Every as-run event has its contract text.</summary>
    [Theory]
    [InlineData(AsRunEvent.Ended, "\"ended\"")]
    [InlineData(AsRunEvent.Started, "\"started\"")]
    [InlineData(AsRunEvent.Silence, "\"silence\"")]
    public void AsRunEvent_EachValue_HasContractText(AsRunEvent asRunEvent, string expected)
    {
        // Arrange
        AsRunEvent value = asRunEvent;

        // Act
        string json = JsonSerializer.Serialize(value, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
    }

    /// <summary>A fill order keeps the block's times, numbers its entries from the fill base and marks each with <c>fill</c> as the last field.</summary>
    [Fact]
    public void RunningOrder_FillOrder_RoundTripsAsContractExample()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-30T0900","start_at":"2026-12-30T09:00:00+00:00","hard_out_at":"2026-12-30T10:00:00+00:00","entries":[{"index":100001,"unit":100001,"kind":"link","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2.9,"gap_after":0.5,"gain_db":0,"display_text":"An invented link.","credit":null,"ref_ids":[],"fill":true}]}""";
        DateTimeOffset start = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        RunningOrder order = new(
            "2026-12-30T0900",
            start,
            start.AddHours(1),
            [new RunningOrderEntry(RunningOrder.FillIndexBase + 1, RunningOrder.FillIndexBase + 1, EntryKind.Link, AudioKey, 2.9, 0.5, 0, "An invented link.", null, [], Fill: true)]);

        // Act
        string json = JsonSerializer.Serialize(order, RecordJson.Options);
        RunningOrder back = JsonSerializer.Deserialize<RunningOrder>(json, StateJson.Options)!;

        // Assert
        Assert.Equal(100_000, RunningOrder.FillIndexBase);
        Assert.Equal(Expected, json);
        Assert.True(back.Entries[0].Fill);
    }

    /// <summary>An as-run record of a fill entry has <c>fill</c> after its feed id and round-trips through the strict read of the state root.</summary>
    [Fact]
    public void AsRunEntry_FillRecord_RoundTripsWithFillLast()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-30T0900","entry_index":100001,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2026-12-30T09:00:00+00:00","at":"2026-12-30T09:50:00+00:00","outcome":"skipped","reason":"paused","feed_id":"invented-show","fill":true}""";

        // Act
        AsRunEntry record = JsonSerializer.Deserialize<AsRunEntry>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal((true, AsRunReason.Paused, null), (record.Fill, record.Reason, record.Seconds));
        Assert.Equal(Expected, json);
    }

    /// <summary>A silence record has no entry index and its length last; it does not stand for the whole block, so it ends none.</summary>
    [Fact]
    public void AsRunEntry_SilenceRecord_RoundTripsAndIsNotProgrammeLevel()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-30T0900","entry_index":null,"event":"silence","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-30T09:00:00+00:00","at":"2026-12-30T09:12:00+00:00","outcome":null,"reason":"nothing_fits","seconds":84.2}""";
        DateTimeOffset scheduled = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        AsRunEntry silence = new("2026-12-30T0900", null, AsRunEvent.Silence, EntryKind.Programme, [], scheduled, scheduled.AddMinutes(12), null, AsRunReason.NothingFits, Seconds: 84.2);

        // Act
        string json = JsonSerializer.Serialize(silence, RecordJson.Options);
        AsRunEntry back = JsonSerializer.Deserialize<AsRunEntry>(json, StateJson.Options)!;

        // Assert
        Assert.Equal(Expected, json);
        Assert.Equal((AsRunEvent.Silence, 84.2, false), (back.Event, back.Seconds, back.Fill));
        Assert.False(silence.IsProgrammeLevel);
    }

    /// <summary>The record that skips a whole block still stands for the block.</summary>
    [Fact]
    public void AsRunEntry_BlockLevelEndedRecord_IsProgrammeLevel()
    {
        // Arrange
        DateTimeOffset scheduled = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

        // Act
        AsRunEntry record = new("2026-12-30T0900", null, AsRunEvent.Ended, EntryKind.Programme, [], scheduled, scheduled, AsRunOutcome.Skipped, AsRunReason.Paused);

        // Assert
        Assert.True(record.IsProgrammeLevel);
    }

    /// <summary>A ready podcast result with one episode entry round-trips with the publisher link.</summary>
    [Fact]
    public void SegmentResult_PodcastReady_RoundTripsWithThePublisherLink()
    {
        // Arrange
        const string Expected = """{"kind":"podcast","status":"ready","reason":null,"entries":[{"kind":"episode","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":659.3,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/0001"],"publisher_link":"https://podcast.example/"}]}""";

        // Act
        SegmentResult result = JsonSerializer.Deserialize<SegmentResult>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(result, RecordJson.Options);

        // Assert
        Assert.Equal((SegmentKind.Podcast, SegmentStatus.Ready, EntryKind.Episode), (result.Kind, result.Status, result.Entries[0].Kind));
        Assert.Equal("https://podcast.example/", result.Entries[0].PublisherLink);
        Assert.Equal(Expected, json);
    }

    /// <summary>An omitted podcast result with a reason and no entry round-trips.</summary>
    [Fact]
    public void SegmentResult_PodcastOmitted_RoundTripsWithItsReason()
    {
        // Arrange
        const string Expected = """{"kind":"podcast","status":"omitted","reason":"episode_too_long","entries":[]}""";

        // Act
        SegmentResult result = JsonSerializer.Deserialize<SegmentResult>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(result, RecordJson.Options);

        // Assert
        Assert.Equal((SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong), (result.Kind, result.Status, result.Reason));
        Assert.Empty(result.Entries);
        Assert.Equal(Expected, json);
    }

    /// <summary>A running order with the link and episode entries of a pairs unit and a podcast unit round-trips; a link entry carries no publisher link.</summary>
    [Fact]
    public void RunningOrder_LinkAndEpisodeEntries_RoundTripWithThePublisherLinkOnTheEpisodeOnly()
    {
        // Arrange
        const string Expected = """{"programme_id":"2026-12-20","start_at":"2026-12-20T07:00:00+00:00","hard_out_at":"2026-12-20T22:00:00+00:00","entries":[{"index":5,"unit":2,"kind":"link","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":2.4,"gap_after":0.5,"gain_db":0,"display_text":"Now, five sentences in Japanese.","credit":null,"ref_ids":[]},{"index":16,"unit":3,"kind":"link","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":3.6,"gap_after":0.5,"gain_db":0,"display_text":"And now, Invented Show, from Invented Publisher.","credit":null,"ref_ids":[]},{"index":17,"unit":3,"kind":"episode","audio_key":"fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210","seconds":659.3,"gap_after":0.5,"gain_db":-9,"display_text":"Invented Show: Invented episode","credit":"Invented credit line","ref_ids":["https://podcast.example/episodes/0001"],"publisher_link":"https://podcast.example/"},{"index":18,"unit":4,"kind":"sign_off","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":4.1,"gap_after":0,"gain_db":0,"display_text":"This is Lab Radio. That is the end of today\u0027s programme.","credit":null,"ref_ids":[]}]}""";

        // Act
        RunningOrder order = JsonSerializer.Deserialize<RunningOrder>(Expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(order, RecordJson.Options);

        // Assert
        Assert.Equal([EntryKind.Link, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([null, null, "https://podcast.example/", null], order.Entries.Select(e => e.PublisherLink));
        Assert.Equal(Expected, json);
    }

    /// <summary>A segment entry and a running-order entry without a publisher link read it as null.</summary>
    [Fact]
    public void PublisherLink_AbsentOnEntries_ReadsAsNull()
    {
        // Arrange
        const string SegmentEntryJson = """{"kind":"news_item","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":3.5,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/1"]}""";
        const string RunningOrderEntryJson = """{"index":1,"unit":1,"kind":"news_item","audio_key":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","seconds":3.5,"gap_after":0,"gain_db":0,"display_text":"An invented brief.","credit":"The Mainichi","ref_ids":["https://news.example/articles/1"]}""";

        // Act
        SegmentEntry segmentEntry = JsonSerializer.Deserialize<SegmentEntry>(SegmentEntryJson, StateJson.Options)!;
        RunningOrderEntry runningOrderEntry = JsonSerializer.Deserialize<RunningOrderEntry>(RunningOrderEntryJson, StateJson.Options)!;

        // Assert
        Assert.Null(segmentEntry.PublisherLink);
        Assert.Null(runningOrderEntry.PublisherLink);
        Assert.Equal(SegmentEntryJson, JsonSerializer.Serialize(segmentEntry, RecordJson.Options));
        Assert.Equal(RunningOrderEntryJson, JsonSerializer.Serialize(runningOrderEntry, RecordJson.Options));
    }
}
