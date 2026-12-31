// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Mcp;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>
/// The <c>history</c> tool over a hand-written as-run log of five records: two of a scheduled programme, one of a development run
/// stored after them with an earlier time, a programme-level record and one record of a second development run.
/// </summary>
public sealed class HistoryTests
{
    private const string HistoryTool = "history";

    private static readonly AsRunEntry[] s_log =
    [
        new("2026-12-14", 0, AsRunEvent.Ended, EntryKind.Ident, [], At(14, 7, 0, 0), At(14, 7, 0, 5), AsRunOutcome.Played, null),
        new("2026-12-14", 1, AsRunEvent.Ended, EntryKind.DateLine, [], At(14, 7, 0, 0), At(14, 7, 0, 10), AsRunOutcome.Played, null),
        new("2026-12-14.1", 0, AsRunEvent.Ended, EntryKind.Ident, [], At(14, 6, 0, 0), At(14, 6, 0, 0), AsRunOutcome.Muted, null),
        new("2026-12-15", null, AsRunEvent.Ended, EntryKind.Programme, [], At(15, 7, 0, 0), At(15, 7, 0, 0), AsRunOutcome.Skipped, AsRunReason.MissedSlot),
        new("2026-12-15.1", 3, AsRunEvent.Ended, EntryKind.NewsItem, ["item-1"], At(15, 9, 0, 0), At(15, 9, 0, 20), AsRunOutcome.Failed, AsRunReason.PlayerFailed),
    ];

    /// <summary>A <c>programme_id</c> filter gives that programme's records only.</summary>
    [Fact]
    public async Task History_ProgrammeFilter_GivesThatProgrammesRecordsAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("programme_id", "2026-12-14")));

        // Assert
        Assert.Equal([("2026-12-14", 0), ("2026-12-14", 1)], Keys(reply));
        Assert.Equal(JsonValueKind.Null, reply.Structured!.Value.GetProperty("continuation").ValueKind);
    }

    /// <summary>A UTC range includes a record at its start, also given with another offset, and excludes a record at its end.</summary>
    [Fact]
    public async Task History_Range_IncludesTheStartAndExcludesTheEndAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, Args(("from", "2026-12-14T08:00:05+01:00"), ("to", "2026-12-15T07:00:00+00:00")));

        // Assert
        Assert.Equal([("2026-12-14", 0), ("2026-12-14", 1)], Keys(reply));
    }

    /// <summary>No filter gives every record, with the field names of the stored record and the development mark.</summary>
    [Fact]
    public async Task History_NoFilter_GivesEveryRecordAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool);

        // Assert
        Assert.False(reply.IsError);
        JsonElement page = reply.Structured!.Value;
        Assert.Equal(["schema_version", "records", "continuation"], page.EnumerateObject().Select(p => p.Name));
        Assert.Equal(5, page.GetProperty("records").GetArrayLength());

        // The text block keeps the server's bytes; the transport escapes "+" in the structured content.
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        Assert.Equal(
            """{"programme_id":"2026-12-15.1","entry_index":3,"event":"ended","kind":"news_item","ref_ids":["item-1"],"scheduled_at":"2026-12-15T09:00:00+00:00","at":"2026-12-15T09:00:20+00:00","outcome":"failed","reason":"player_failed","development":true}""",
            text.RootElement.GetProperty("records")[4].GetRawText());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("continuation").ValueKind);
    }

    /// <summary>The records come in log order as stored, not in time order.</summary>
    [Fact]
    public async Task History_NoFilter_KeepsTheLogOrderAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool);

        // Assert
        Assert.Equal([("2026-12-14", 0), ("2026-12-14", 1), ("2026-12-14.1", 0), ("2026-12-15", null), ("2026-12-15.1", 3)], Keys(reply));
    }

    /// <summary>Each record of a <c>&lt;day&gt;.&lt;n&gt;</c> id is marked development; the others are scheduled.</summary>
    [Fact]
    public async Task History_DevelopmentIds_AreMarkedAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool);

        // Assert
        Assert.Equal(
            [false, false, true, false, true],
            reply.Structured!.Value.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("development").GetBoolean()));
    }

    /// <summary>A page size of 2 over 5 records gives 2, then the next 2 by the continuation, then 1 with no continuation.</summary>
    [Fact]
    public async Task History_PageSizeTwo_PagesThroughWithTheContinuationAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply first = await client.CallAsync(HistoryTool, Args(("page_size", 2)));
        McpReply second = await client.CallAsync(HistoryTool, Args(("page_size", 2), ("continuation", Continuation(first))));
        McpReply third = await client.CallAsync(HistoryTool, Args(("page_size", 2), ("continuation", Continuation(second))));

        // Assert
        Assert.Equal([("2026-12-14", 0), ("2026-12-14", 1)], Keys(first));
        Assert.Equal([("2026-12-14.1", 0), ("2026-12-15", null)], Keys(second));
        Assert.Equal([("2026-12-15.1", 3)], Keys(third));
        Assert.Equal(JsonValueKind.Null, third.Structured!.Value.GetProperty("continuation").ValueKind);
    }

    /// <summary>
    /// A cut entry gives its <c>started</c> record with no outcome and its <c>interrupted</c> record, both as stored, and the page size
    /// counts records, not entries.
    /// </summary>
    [Fact]
    public async Task History_CutEntry_GivesTheStartedAndTheInterruptedRecordOnePerPageSlotAsync()
    {
        // Arrange
        const string Started = """{"programme_id":"2026-12-24","entry_index":4,"event":"started","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:00:42+00:00","outcome":null,"reason":null,"development":false}""";
        const string Interrupted = """{"programme_id":"2026-12-24","entry_index":4,"event":"ended","kind":"news_item","ref_ids":["https://news.example/articles/2"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:01:20+00:00","outcome":"interrupted","reason":null,"development":false}""";
        string[] refIds = ["https://news.example/articles/2"];
        AsRunEntry[] log =
        [
            new("2026-12-24", 4, AsRunEvent.Started, EntryKind.NewsItem, refIds, At(24, 7, 0, 0), At(24, 7, 0, 42), null, null),
            new("2026-12-24", 4, AsRunEvent.Ended, EntryKind.NewsItem, refIds, At(24, 7, 0, 0), At(24, 7, 1, 20), AsRunOutcome.Interrupted, null),
        ];
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(At(24, 12, 0, 0)), root => StationRig.RecordsAsync(root, log));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply first = await client.CallAsync(HistoryTool, Args(("page_size", 1)));
        McpReply second = await client.CallAsync(HistoryTool, Args(("page_size", 1), ("continuation", Continuation(first))));

        // Assert
        Assert.Equal(Started, Assert.Single(RawRecords(first)));
        Assert.Equal(Interrupted, Assert.Single(RawRecords(second)));
        Assert.Equal(JsonValueKind.Null, second.Structured!.Value.GetProperty("continuation").ValueKind);
    }

    /// <summary>An <c>episode</c> record gives its feed id before the development mark; a record that has none leaves the field out.</summary>
    [Fact]
    public async Task History_EpisodeRecords_GiveTheFeedIdOnlyWhenStoredAsync()
    {
        // Arrange
        const string WithFeedId = """{"programme_id":"2026-12-24","entry_index":5,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:20:00+00:00","outcome":"played","reason":null,"feed_id":"invented-show","development":false}""";
        const string WithoutFeedId = """{"programme_id":"2026-12-24","entry_index":6,"event":"ended","kind":"episode","ref_ids":["https://podcast.example/episodes/1"],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:30:00+00:00","outcome":"played","reason":null,"development":false}""";
        string[] refIds = ["https://podcast.example/episodes/1"];
        AsRunEntry[] log =
        [
            new("2026-12-24", 5, AsRunEvent.Ended, EntryKind.Episode, refIds, At(24, 7, 0, 0), At(24, 7, 20, 0), AsRunOutcome.Played, null, "invented-show"),
            new("2026-12-24", 6, AsRunEvent.Ended, EntryKind.Episode, refIds, At(24, 7, 0, 0), At(24, 7, 30, 0), AsRunOutcome.Played, null),
        ];
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(At(24, 12, 0, 0)), root => StationRig.RecordsAsync(root, log));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, null);

        // Assert
        Assert.Equal([WithFeedId, WithoutFeedId], RawRecords(reply));
    }

    /// <summary>The record of a fill entry gives its mark and a silence its length, both before the development mark.</summary>
    [Fact]
    public async Task History_FillAndSilenceRecords_GiveTheirFieldsAsync()
    {
        // Arrange
        const string OfFill = """{"programme_id":"2026-12-24","entry_index":100001,"event":"ended","kind":"link","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:20:00+00:00","outcome":"played","reason":null,"fill":true,"development":false}""";
        const string Silence = """{"programme_id":"2026-12-24","entry_index":null,"event":"silence","kind":"programme","ref_ids":[],"scheduled_at":"2026-12-24T07:00:00+00:00","at":"2026-12-24T07:30:00+00:00","outcome":null,"reason":"nothing_fits","seconds":84.2,"development":false}""";
        AsRunEntry[] log =
        [
            new("2026-12-24", 100_001, AsRunEvent.Ended, EntryKind.Link, [], At(24, 7, 0, 0), At(24, 7, 20, 0), AsRunOutcome.Played, null, Fill: true),
            new("2026-12-24", null, AsRunEvent.Silence, EntryKind.Programme, [], At(24, 7, 0, 0), At(24, 7, 30, 0), null, AsRunReason.NothingFits, Seconds: 84.2),
        ];
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(At(24, 12, 0, 0)), root => StationRig.RecordsAsync(root, log));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, null);

        // Assert
        Assert.Equal([OfFill, Silence], RawRecords(reply));
    }

    /// <summary>Each reply holds what the log holds for the same filter, field by field.</summary>
    /// <param name="filter">The filter: none, a programme or a range.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("programme")]
    [InlineData("range")]
    public async Task History_EachFilter_EqualsTheInProcessReaderAsync(string filter)
    {
        // Arrange
        using DirectorTestHost host = await StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        DateTimeOffset from = At(14, 7, 0, 5);
        DateTimeOffset to = At(15, 9, 0, 0);
        (IReadOnlyDictionary<string, object?>? arguments, Func<AsRunEntry, bool> match) = filter switch
        {
            "programme" => (Args(("programme_id", "2026-12-15.1")), r => r.ProgrammeId == "2026-12-15.1"),
            "range" => (Args(("from", "2026-12-14T07:00:05+00:00"), ("to", "2026-12-15T09:00:00+00:00")), r => r.At >= from && r.At < to),
            _ => ((IReadOnlyDictionary<string, object?>?)null, (Func<AsRunEntry, bool>)(_ => true)),
        };

        // Act
        McpReply reply = await client.CallAsync(HistoryTool, arguments);

        // Assert
        string[] expected = [.. JsonLines.Read<AsRunEntry>(new StateRootPaths(host.StateRoot).AsRun, NullLogger.Instance).Where(match).Select(r => JsonSerializer.Serialize(r, RecordJson.Options))];
        string[] actual =
        [
            .. reply.Structured!.Value.GetProperty("records").EnumerateArray()
                .Select(r => JsonSerializer.Serialize(r.Deserialize<AsRunEntry>(RecordJson.Options), RecordJson.Options)),
        ];
        Assert.NotEmpty(expected);
        Assert.Equal(expected, actual);
    }

    /// <summary>A history record has every field of the stored as-run record, in its order, and the development mark last.</summary>
    [Fact]
    public void HistoryRecord_Fields_AreTheAsRunEntryFieldsAndDevelopment()
    {
        // Arrange
        string[] stored = [.. typeof(AsRunEntry).GetConstructors().Single().GetParameters().Select(p => p.Name!)];

        // Act
        string[] fields = [.. typeof(HistoryRecord).GetConstructors().Single().GetParameters().Select(p => p.Name!)];

        // Assert
        Assert.Equal([.. stored, "Development"], fields);
    }

    private static DateTimeOffset At(int day, int hour, int minute, int second) => new(2026, 12, day, hour, minute, second, TimeSpan.Zero);

    private static Dictionary<string, object?> Args(params (string Name, object? Value)[] arguments) =>
        arguments.ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal);

    private static (string, int?)[] Keys(McpReply reply)
    {
        Assert.False(reply.IsError);
        return
        [
            .. reply.Structured!.Value.GetProperty("records").EnumerateArray().Select(r => (
                r.GetProperty("programme_id").GetString()!,
                r.GetProperty("entry_index").ValueKind == JsonValueKind.Null ? (int?)null : r.GetProperty("entry_index").GetInt32())),
        ];
    }

    // The text block keeps the server's bytes; the transport escapes "+" in the structured content.
    private static string[] RawRecords(McpReply reply)
    {
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        return [.. text.RootElement.GetProperty("records").EnumerateArray().Select(r => r.GetRawText())];
    }

    private static string Continuation(McpReply reply) => reply.Structured!.Value.GetProperty("continuation").GetString()!;

    private static Task<DirectorTestHost> StartAsync() =>
        StationRig.StartAsync(new FakeTimeProvider(At(15, 12, 0, 0)), root => StationRig.RecordsAsync(root, s_log), adjust: values => PlayoutRig.SetBlocks(values, "22:00"));
}
