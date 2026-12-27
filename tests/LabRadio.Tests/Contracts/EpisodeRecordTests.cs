// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Contracts;

/// <summary>Round-trip tests of an episode store record. The record is invented and its expected JSON is a literal.</summary>
public sealed class EpisodeRecordTests
{
    private const string Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string StoredRecord = $$"""{"episode_id":"https://podcast.example/episodes/0001","show":"Invented Show","title":"Invented episode","enclosure_url":"https://media.example/audio/0001.mp3","feed_seconds":659,"published_at":"2026-12-20T05:00:00+00:00","fetched_at":"2026-12-20T05:50:00+00:00","credit":"Invented credit line","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13","requested_at":"2026-12-20T06:41:00+00:00","sha256":"{{Sha256}}","seconds":659.3}""";

    private const string UnrequestedRecord = """{"episode_id":"https://podcast.example/episodes/0002","show":"Invented Show","title":"Second invented episode","enclosure_url":"https://media.example/audio/0002.mp3","feed_seconds":null,"published_at":null,"fetched_at":"2026-12-20T05:50:00+00:00","credit":"Invented credit line","publisher_link":"https://podcast.example/","terms_checked_on":"2026-12-13","requested_at":null,"sha256":null,"seconds":null}""";

    /// <summary>The literal record of the contract round-trips through the record options and reads through the strict reader.</summary>
    [Fact]
    public void EpisodeRecord_StoredRecord_RoundTripsWithEveryField()
    {
        // Arrange
        EpisodeRecord record = JsonSerializer.Deserialize<EpisodeRecord>(StoredRecord, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(StoredRecord, json);
        Assert.Equal("https://podcast.example/episodes/0001", record.EpisodeId);
        Assert.Equal("Invented Show", record.Show);
        Assert.Equal("Invented episode", record.Title);
        Assert.Equal("https://media.example/audio/0001.mp3", record.EnclosureUrl);
        Assert.Equal(659, record.FeedSeconds);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 5, 0, 0, TimeSpan.Zero), record.PublishedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 5, 50, 0, TimeSpan.Zero), record.FetchedAt);
        Assert.Equal("Invented credit line", record.Credit);
        Assert.Equal("https://podcast.example/", record.PublisherLink);
        Assert.Equal(new DateOnly(2026, 12, 13), record.TermsCheckedOn);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 6, 41, 0, TimeSpan.Zero), record.RequestedAt);
        Assert.Equal(Sha256, record.Sha256);
        Assert.Equal(659.3, record.Seconds);
    }

    /// <summary>A record with the optional fields null reads, and writes them as null.</summary>
    [Fact]
    public void EpisodeRecord_OptionalFieldsNull_ReadsAndWritesNull()
    {
        // Arrange
        EpisodeRecord record = JsonSerializer.Deserialize<EpisodeRecord>(UnrequestedRecord, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Null(record.FeedSeconds);
        Assert.Null(record.PublishedAt);
        Assert.Null(record.RequestedAt);
        Assert.Null(record.Sha256);
        Assert.Null(record.Seconds);
        Assert.Equal(UnrequestedRecord, json);
    }

    /// <summary>The stated size of the enclosure is the last field and round-trips.</summary>
    [Fact]
    public void EpisodeRecord_FeedBytes_RoundTripsAsTheLastField()
    {
        // Arrange
        string expected = StoredRecord[..^1] + ",\"feed_bytes\":6034560}";

        // Act
        EpisodeRecord record = JsonSerializer.Deserialize<EpisodeRecord>(expected, StateJson.Options)!;
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Equal(6034560L, record.FeedBytes);
        Assert.Equal(expected, json);
    }

    /// <summary>A record of an earlier build, with no stated size, is read as null and written back unchanged.</summary>
    [Fact]
    public void EpisodeRecord_NoFeedBytes_ReadsNullAndLeavesTheFieldOut()
    {
        // Arrange
        EpisodeRecord record = JsonSerializer.Deserialize<EpisodeRecord>(StoredRecord, StateJson.Options)!;

        // Act
        string json = JsonSerializer.Serialize(record, RecordJson.Options);

        // Assert
        Assert.Null(record.FeedBytes);
        Assert.Equal(StoredRecord, json);
    }

    /// <summary>A record without one required field does not read through the strict reader.</summary>
    /// <param name="field">The field left out.</param>
    [Theory]
    [InlineData("episode_id")]
    [InlineData("show")]
    [InlineData("title")]
    [InlineData("enclosure_url")]
    [InlineData("fetched_at")]
    [InlineData("credit")]
    [InlineData("publisher_link")]
    [InlineData("terms_checked_on")]
    public void EpisodeRecord_RecordWithoutField_ThrowsJsonException(string field)
    {
        // Arrange
        JsonObject record = JsonNode.Parse(StoredRecord)!.AsObject();
        record.Remove(field);
        string json = record.ToJsonString();

        // Act & Assert
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EpisodeRecord>(json, StateJson.Options));
    }
}
