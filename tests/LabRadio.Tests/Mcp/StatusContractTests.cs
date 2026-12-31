// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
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
    private const string InvalidFilterReply = """{"schema_version":5,"error":"invalid_filter"}""";
    private const string InternalErrorReply = """{"schema_version":5,"error":"internal_error"}""";
    private const string DatedFeedId = "radio-podcast-en";
    private const string DevelopmentRun = "2026-12-15.1";

    /// <summary>The bytes of each stored file: ten of the header of the tag, one of its text and 208 for each of the four frames.</summary>
    private const int FileBytes = 843;
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_enclosure = new("https://media.example/episodes/1.mp3?token=invented");
    private static readonly FeedDefinition s_showA = DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null };
    private static readonly FeedDefinition s_showB = DirectorTestHost.Show("show-b") with { Kind = ShowKind.Lasting, MaxItemAge = null };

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
        Assert.Equal(["schema_version", "programme", "playout", "mute", "health", "gate_drops", "archive", "shows"], Names(status));
        Assert.Equal(5, status.GetProperty("schema_version").GetInt32());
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
        Assert.Equal(["speech", "writer", "model_server", "translator", "translator_model_server", "feeds", "enclosure_hosts"], Names(health));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (health.GetProperty("translator").ValueKind, health.GetProperty("translator_model_server").ValueKind));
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
        Assert.Equal(["number", "name", "overlap", "empty", "japanese_text", "institution"], Names(drops.GetProperty("feeds")[0].GetProperty("drops")));
        Assert.Equal(["used_bytes", "limit_bytes", "episodes", "stock_hours"], Names(status.GetProperty("archive")));
        Assert.Equal(["feed_id", "kind", "has_played", "last_aired_at", "lost_episodes"], Names(status.GetProperty("shows")[0]));
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        Assert.True(JsonElement.DeepEquals(status, text.RootElement));
    }

    /// <summary>
    /// The archive has the bytes of every episode file with the part file, the limit of the settings, the number of episode files without
    /// the part file, and the hours, to one decimal, of the stored episodes of lasting shows that did not air and did not fail twice:
    /// 5400 s and, after one failed play, 1800 s of the first show and 2400 s of the second.
    /// </summary>
    [Fact]
    public async Task Status_FilledArchive_GivesSizeLimitEpisodesAndStockHoursAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        await File.WriteAllBytesAsync(new StateRootPaths(host.StateRoot).EpisodePart("invented"), new byte[1000], TestContext.Current.CancellationToken);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal((6 * FileBytes) + 1000, reply.Structured!.Value.GetProperty("archive").GetProperty("used_bytes").GetInt64());
        Assert.Equal("""{"used_bytes":6058,"limit_bytes":10737418240,"episodes":6,"stock_hours":2.7}""", Raw(reply, "archive"));
    }

    /// <summary>
    /// The shows come in the order of the feed list with their last airing in a scheduled programme, whether any run played them, and
    /// their lost episodes, which were requested and have no file record; an episode whose file was removed is not lost. A record with no
    /// feed id counts for the dated show, and a show that only a development run played has no airing.
    /// </summary>
    [Fact]
    public async Task Status_ConfiguredShows_GivesEachShowInListOrderAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        await EpisodeStoreSeed.AsRunShowAsync(host.StateRoot, DevelopmentRun, s_now, "show-b", EpisodeStoreSeed.EpisodeId(1));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal(
            """[{"feed_id":"radio-podcast-en","kind":"dated","has_played":true,"last_aired_at":"2026-12-11T06:00:00+00:00","lost_episodes":0},"""
            + """{"feed_id":"show-a","kind":"lasting","has_played":true,"last_aired_at":"2026-12-12T06:00:00+00:00","lost_episodes":2},"""
            + """{"feed_id":"show-b","kind":"lasting","has_played":true,"last_aired_at":null,"lost_episodes":0}]""",
            Raw(reply, "shows"));
    }

    /// <summary>An episode whose request brought no file is counted from the next status on; one that was never requested is not.</summary>
    [Fact]
    public async Task Status_RequestWithoutFile_CountsALostEpisodeAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        McpReply before = await client.CallAsync("status");
        await host.Services.GetRequiredService<EpisodeStore>().MarkRequestedAsync("show-b", EpisodeStoreSeed.EpisodeId(2), s_enclosure.ToString(), s_now, TestContext.Current.CancellationToken);

        // Act
        McpReply after = await client.CallAsync("status");

        // Assert
        Assert.Equal(0, ShowB(before).GetProperty("lost_episodes").GetInt32());
        Assert.Equal(1, ShowB(after).GetProperty("lost_episodes").GetInt32());
    }

    /// <summary>A show has not played until a development run played one of its episodes; that play is no airing.</summary>
    [Fact]
    public async Task Status_DevelopmentRunPlaysAShow_HasPlayedBecomesTrueAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        McpReply before = await client.CallAsync("status");
        await EpisodeStoreSeed.AsRunShowAsync(host.StateRoot, DevelopmentRun, s_now, "show-b", EpisodeStoreSeed.EpisodeId(1));

        // Act
        McpReply after = await client.CallAsync("status");

        // Assert
        Assert.False(ShowB(before).GetProperty("has_played").GetBoolean());
        Assert.True(ShowB(after).GetProperty("has_played").GetBoolean());
        Assert.Equal(JsonValueKind.Null, ShowB(after).GetProperty("last_aired_at").ValueKind);
    }

    /// <summary>
    /// While the store of a show cannot be read, its lost episodes are null and the rest of the reply is there. The stock hours are null
    /// too when it is a lasting show; a dated show has no part in them.
    /// </summary>
    /// <param name="feedId">The show.</param>
    /// <param name="isLocked">Whether the store file is held open; otherwise it is malformed.</param>
    /// <param name="stockHours">The stock hours as JSON.</param>
    [Theory]
    [InlineData("show-b", false, "null")]
    [InlineData("show-b", true, "null")]
    [InlineData(DatedFeedId, false, "2.7")]
    [InlineData(DatedFeedId, true, "2.7")]
    public async Task Status_StoreUnreadable_GivesNullForWhatItHoldsAsync(string feedId, bool isLocked, string stockHours)
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        string store = new StateRootPaths(host.StateRoot).EpisodeStore(feedId);
        if (!isLocked)
        {
            await File.WriteAllTextAsync(store, "{", TestContext.Current.CancellationToken);
        }

        using FileStream? held = isLocked ? new(store, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("""{"used_bytes":5058,"limit_bytes":10737418240,"episodes":6,"stock_hours":""" + stockHours + "}", Raw(reply, "archive"));
        JsonElement[] shows = [.. reply.Structured!.Value.GetProperty("shows").EnumerateArray()];
        Assert.Equal([DatedFeedId, "show-a", "show-b"], shows.Select(s => s.GetProperty("feed_id").GetString()));
        Assert.Equal(feedId, Assert.Single(shows, s => s.GetProperty("lost_episodes").ValueKind == JsonValueKind.Null).GetProperty("feed_id").GetString());
    }

    /// <summary>While the episodes folder cannot be listed, its size, its number of episodes and the stock hours are null, and the shows are there.</summary>
    [Fact]
    public async Task Status_EpisodesFolderUnreadable_GivesNullForWhatItHoldsAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        string folder = new StateRootPaths(host.StateRoot).Episodes;
        using UnlistedFolder denied = UnlistedFolder.Of(folder);
        Assert.SkipWhen(UnlistedFolder.CanList(folder), "This account lists the folder despite the removed permission (root, or the backup privilege of an elevated Git Bash).");

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal("""{"used_bytes":null,"limit_bytes":10737418240,"episodes":null,"stock_hours":null}""", Raw(reply, "archive"));
        Assert.Equal(3, reply.Structured!.Value.GetProperty("shows").GetArrayLength());
    }

    /// <summary>With no episodes folder and no store, as before the first feed read, the archive is empty and no show has played.</summary>
    [Fact]
    public async Task Status_NoEpisodesFolder_GivesAnEmptyArchiveAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(StationRig.SpeechPlaceholder, new FakeAudioPlayer(), new FakeTimeProvider(s_now));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"used_bytes":0,"limit_bytes":10737418240,"episodes":0,"stock_hours":0}""", Raw(reply, "archive"));
        Assert.Equal("""[{"feed_id":"radio-podcast-en","kind":"dated","has_played":false,"last_aired_at":null,"lost_episodes":0}]""", Raw(reply, "shows"));
    }

    /// <summary>While the as-run log cannot be read, the reply is the error form, as for the programme, which comes from the log too.</summary>
    [Fact]
    public async Task Status_AsRunLogUnreadable_GivesInternalErrorAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        using FileStream held = new(new StateRootPaths(host.StateRoot).AsRun, FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.True(reply.IsError);
        Assert.Equal(InternalErrorReply, reply.Text);
    }

    /// <summary>A status of an archive over its limit gives both values and changes no episode file and no store.</summary>
    [Fact]
    public async Task Status_ArchiveOverItsLimit_ChangesNothingOnDiskAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync(values =>
        {
            values[PodcastSettings.MaxEnclosureBytesKey] = "1048576";
            values[ArchiveSettings.MaxBytesKey] = "2097152";
        });
        StateRootPaths paths = new(host.StateRoot);
        await File.WriteAllBytesAsync(paths.EpisodePart("invented"), new byte[2097152], TestContext.Current.CancellationToken);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        string[] before = Contents(paths);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.Equal("""{"used_bytes":2102210,"limit_bytes":2097152,"episodes":6,"stock_hours":2.7}""", Raw(reply, "archive"));
        Assert.Equal(before, Contents(paths));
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
        Assert.Equal(["schema_version", "programme", "playout", "mute", "health", "gate_drops", "archive", "shows"], Names(schema.GetProperty("properties")));
    }

    /// <summary>A tool error is the structured content <c>{"schema_version":5,"error":"&lt;code&gt;"}</c> and nothing else.</summary>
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

    // The text block keeps the server's bytes; the transport escapes "+" in the structured content.
    private static string Raw(McpReply reply, string field)
    {
        using JsonDocument text = JsonDocument.Parse(reply.Text);
        return text.RootElement.GetProperty(field).GetRawText();
    }

    private static JsonElement ShowB(McpReply reply) =>
        Assert.Single(reply.Structured!.Value.GetProperty("shows").EnumerateArray(), s => s.GetProperty("feed_id").GetString() == "show-b");

    /// <summary>The name and the SHA-256 of each episode file, part file and episode store.</summary>
    private static string[] Contents(StateRootPaths paths) =>
    [
        .. Directory.EnumerateFiles(paths.Episodes)
            .Concat(new[] { DatedFeedId, "show-a", "show-b" }.Select(paths.EpisodeStore))
            .Order(StringComparer.Ordinal)
            .Select(f => f + " " + GeneratedMp3.Sha256(File.ReadAllBytes(f))),
    ];

    /// <summary>
    /// Starts a host before the preparation with the dated show and after it two lasting shows. The dated show has one stored episode and
    /// aired another in a programme whose record has no feed id. The first lasting show has one new stored episode, one that aired twice, one
    /// that failed twice, one that failed once, one never requested, two lost and one whose file was removed. The second has a new stored
    /// episode, with the id of the aired one of the first, and one never requested. Playout, which reads the as-run log too, has looked and
    /// waits.
    /// </summary>
    private static async Task<DirectorTestHost> StartWithShowsAsync(Action<IDictionary<string, string?>>? adjust = null)
    {
        DirectorTestHost host = await StationRig.StartAsync(
            new TrackingTimeProvider(s_now),
            async root =>
            {
                await EpisodeStoreSeed.WriteAsync(root, Stored(root, 1, "a", 7200)).ConfigureAwait(false);
                await EpisodeStoreSeed.WriteShowAsync(
                    root,
                    "show-a",
                    Stored(root, 2, "b", 5400),
                    Stored(root, 1, "c", 3600),
                    Stored(root, 3, "d", 3600),
                    Stored(root, 4, "e", 1800),
                    Known(root, 5),
                    Known(root, 6) with { RequestedAt = s_now },
                    Known(root, 7) with { RequestedAt = s_now },
                    Known(root, 8) with { RequestedAt = s_now, Sha256 = new string('f', 64), Seconds = 3600 }).ConfigureAwait(false);
                await EpisodeStoreSeed.WriteShowAsync(root, "show-b", Stored(root, 1, "g", 2400), Known(root, 2)).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-11", s_now.AddDays(-4), feedId: null, EpisodeStoreSeed.EpisodeId(9)).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-12", s_now.AddDays(-3), "show-a", EpisodeStoreSeed.EpisodeId(1)).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-10", s_now.AddDays(-5), "show-a", EpisodeStoreSeed.EpisodeId(1)).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-13", s_now.AddDays(-2), "show-a", EpisodeStoreSeed.EpisodeId(3), AsRunOutcome.Failed).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-14", s_now.AddDays(-1), "show-a", EpisodeStoreSeed.EpisodeId(3), AsRunOutcome.Failed).ConfigureAwait(false);
                await EpisodeStoreSeed.AsRunShowAsync(root, "2026-12-14", s_now.AddDays(-1), "show-a", EpisodeStoreSeed.EpisodeId(4), AsRunOutcome.Failed, index: 1).ConfigureAwait(false);
            },
            adjust: values =>
            {
                DirectorTestHost.AddShow(values, 2, DirectorTestHost.PodcastShow);
                DirectorTestHost.AddShow(values, 3, s_showA);
                DirectorTestHost.AddShow(values, 4, s_showB);
                values[TimetableSettings.ShowKey(0, 0)] = s_showA.Id;
                adjust?.Invoke(values);
            }).ConfigureAwait(false);
        await StationRig.PlayoutIdleAsync(host).ConfigureAwait(false);
        return host;
    }

    private static EpisodeRecord Known(string root, int number) => EpisodeStoreSeed.Episode(root, number, s_enclosure, s_now);

    /// <summary>An episode with a stored file of its own, made distinct by a tag of one character, and the given seconds.</summary>
    private static EpisodeRecord Stored(string root, int number, string tag, double seconds) =>
        EpisodeStoreSeed.Episode(root, number, s_enclosure, s_now, storedFrames: 4, tag: tag) with { Seconds = seconds };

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
