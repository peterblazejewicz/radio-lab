// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;

namespace LabRadio.Tests.Mcp;

/// <summary>The contract of the <c>status</c> reply: every field name and its nesting, the enum and time forms, and the error form, as literals.</summary>
public sealed class StatusContractTests
{
    private const string InvalidFilterReply = """{"schema_version":3,"error":"invalid_filter"}""";

    /// <summary>
    /// A reply with every part filled (a programme airing with a segment summary, a feed with gate rows) has exactly the field names of
    /// the contract at each level, in order, snake_case enums and UTC times with <c>+00:00</c>.
    /// </summary>
    [Fact]
    public async Task Status_EveryPartFilled_HasTheContractFieldNamesAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartFilledAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.False(reply.IsError);
        JsonElement status = reply.Structured!.Value;
        Assert.Equal(["schema_version", "programme", "playout", "mute", "health", "gate_drops"], Names(status));
        Assert.Equal(3, status.GetProperty("schema_version").GetInt32());
        JsonElement programme = status.GetProperty("programme");
        Assert.Equal(["programme_id", "development", "start_at", "hard_out_at", "phase", "skip_reason", "segments"], Names(programme));
        Assert.Equal("2026-12-15T07:00:00+00:00", programme.GetProperty("start_at").GetString());
        Assert.Equal("2026-12-15T08:00:00+00:00", programme.GetProperty("hard_out_at").GetString());
        Assert.Equal("airing", programme.GetProperty("phase").GetString());
        JsonElement segment = programme.GetProperty("segments")[2];
        Assert.Equal(["kind", "status", "reason"], Names(segment));
        Assert.Equal("episode_too_long", segment.GetProperty("reason").GetString());
        JsonElement playout = status.GetProperty("playout");
        Assert.Equal(["state", "entry_index", "kind", "unit"], Names(playout));
        Assert.Equal("news_item", playout.GetProperty("kind").GetString());
        Assert.Equal(["on", "programme_id", "changed_at"], Names(status.GetProperty("mute")));
        JsonElement health = status.GetProperty("health");
        Assert.Equal(["speech", "writer", "model_server", "feeds", "enclosure_hosts"], Names(health));
        Assert.Equal(("unreachable", "unknown"), (health.GetProperty("writer").GetString(), health.GetProperty("model_server").GetString()));
        Assert.Equal(
            ["feed_id", "role", "enabled", "stopped", "stop_reason", "last_request_at", "last_outcome", "backoff_until", "requests_today", "daily_cap"],
            Names(health.GetProperty("feeds")[0]));
        Assert.Equal(
            ["feed_id", "index", "stopped", "stop_reason", "last_request_at", "last_outcome", "backoff_until", "requests_today", "daily_cap"],
            Names(health.GetProperty("enclosure_hosts")[0]));
        JsonElement drops = status.GetProperty("gate_drops");
        Assert.Equal(["window_days", "unparsable_lines", "feeds"], Names(drops));
        Assert.Equal(7, drops.GetProperty("window_days").GetInt32());
        Assert.Equal(["feed_id", "items_checked", "drops"], Names(drops.GetProperty("feeds")[0]));
        Assert.Equal(["number", "name", "overlap", "empty"], Names(drops.GetProperty("feeds")[0].GetProperty("drops")));
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        Assert.True(JsonElement.DeepEquals(status, text.RootElement));
    }

    /// <summary>The tool list gives <c>status</c> an output schema whose top-level properties are the reply's field names.</summary>
    [Fact]
    public async Task ListTools_Status_HasTheOutputSchemaOfTheReplyAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(StationRig.SpeechPlaceholder, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        Tool status = (await client.ListToolsAsync()).Single(t => t.Name == "status");

        // Assert
        JsonElement schema = Assert.NotNull(status.OutputSchema);
        Assert.Equal(["schema_version", "programme", "playout", "mute", "health", "gate_drops"], Names(schema.GetProperty("properties")));
    }

    /// <summary>A tool error is the structured content <c>{"schema_version":3,"error":"&lt;code&gt;"}</c> and nothing else.</summary>
    [Fact]
    public async Task History_InvalidRequest_GivesTheErrorFormOnlyAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(StationRig.SpeechPlaceholder, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["programme_id"] = "2026-12-15", ["from"] = "2026-12-15T00:00:00+00:00" };

        // Act
        McpReply reply = await client.CallAsync("history", arguments);

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(InvalidFilterReply, reply.Structured!.Value.GetRawText());
        Assert.Equal(InvalidFilterReply, reply.Text);
    }

    private static string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    /// <summary>
    /// Starts a host that airs entry 4 of the standard programme, with a segment summary of the programme and one gate row of the first
    /// news feed an hour before now; its writer host refuses the connection.
    /// </summary>
    private static Task<DirectorTestHost> StartFilledAsync() =>
        StationRig.StartAiringAsync(new FakeAudioPlayer(), new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 4, async root =>
        {
            StateRootPaths paths = new(root);
            SegmentSummary summary = new(
                PlayoutRig.ProgrammeId,
                [
                    new(SegmentKind.News, SegmentStatus.Ready, null, null),
                    new(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, null),
                    new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong, null),
                ]);
            await new SegmentSummaryStore(paths).WriteAsync(summary, TestContext.Current.CancellationToken).ConfigureAwait(false);
            GateResult row = new("item-1", GateVerdict.Drop, GateRule.Number, "12", 0, PlayoutRig.ProgrammeId, DirectorTestHost.MainichiFeedId, PlayoutRig.StartAt - TimeSpan.FromHours(1));
            await JsonLines.AppendAsync(paths.GateResults, row, TestContext.Current.CancellationToken).ConfigureAwait(false);
        },
        values => values[WriterClientSettings.BaseUrlKey] = FakeSpeechServer.ClosedPortUrl().ToString());
}
