// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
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

namespace LabRadio.Tests.Station;

/// <summary>
/// The contract of <c>GET /control/status</c>: every field name and its nesting, the enum and time forms, as literals; whom the route refuses;
/// and what it answers when a part cannot be read.
/// </summary>
public sealed class StatusContractTests
{
    private const string DatedFeedId = "radio-podcast-en";
    private const string DevelopmentRun = "2026-12-15.1";

    /// <summary>The bytes of each stored file: ten of the header of the tag, one of its text and 208 for each of the four frames.</summary>
    private const int FileBytes = 843;
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_enclosure = new("https://media.example/episodes/1.mp3?token=invented");
    private static readonly FeedDefinition s_showA = DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null };
    private static readonly FeedDefinition s_showB = DirectorTestHost.Show("show-b") with { Kind = ShowKind.Lasting, MaxItemAge = null };

    /// <summary>
    /// A reply with every part filled (a block on air with a segment summary, a feed with gate rows) has exactly the field names of the
    /// contract at each level, in order, snake_case enums and UTC times with <c>+00:00</c>.
    /// </summary>
    [Fact]
    public async Task Status_EveryPartFilled_HasTheContractFieldNamesAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartFilledAsync();

        // Act
        JsonElement status = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal(["schema_version", "broadcast", "day", "playout", "health", "gate_drops", "archive", "shows"], Names(status));
        Assert.Equal(6, status.GetProperty("schema_version").GetInt32());
        Assert.Equal("""{"state":"on_air","since":null,"running":[],"development_run":null}""", status.GetProperty("broadcast").GetRawText());
        Assert.Equal(
            """{"date":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","end_at":"2026-12-15T22:00:00+00:00","on_air":"2026-12-15T0700","next_start_at":"2026-12-16T07:00:00+00:00","filled_seconds":0,"silent_seconds":0,"blocks":["""
            + """{"id":"2026-12-15T0700","start_at":"2026-12-15T07:00:00+00:00","end_at":"2026-12-15T22:00:00+00:00","news":true,"pairs":true,"shows":["radio-podcast-en"],"repeats":null,"state":"on_air","reason":null,"filled_seconds":0,"segments":"""
            + """[{"kind":"news","status":"ready","reason":null},{"kind":"pairs","status":"omitted","reason":"no_candidates"},{"kind":"podcast","status":"omitted","reason":"episode_too_long"}]}]}""",
            status.GetProperty("day").GetRawText());
        JsonElement playout = status.GetProperty("playout");
        Assert.Equal(["state", "entry_index", "kind", "unit"], Names(playout));
        Assert.Equal("news_item", playout.GetProperty("kind").GetString());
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

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal((6 * FileBytes) + 1000, reply.GetProperty("archive").GetProperty("used_bytes").GetInt64());
        Assert.Equal("""{"used_bytes":6058,"limit_bytes":10737418240,"episodes":6,"stock_hours":2.7}""", reply.GetProperty("archive").GetRawText());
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

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal(
            """[{"feed_id":"radio-podcast-en","kind":"dated","has_played":true,"last_aired_at":"2026-12-11T06:00:00+00:00","lost_episodes":0},"""
            + """{"feed_id":"show-a","kind":"lasting","has_played":true,"last_aired_at":"2026-12-12T06:00:00+00:00","lost_episodes":2},"""
            + """{"feed_id":"show-b","kind":"lasting","has_played":true,"last_aired_at":null,"lost_episodes":0}]""",
            reply.GetProperty("shows").GetRawText());
    }

    /// <summary>An episode whose request brought no file is counted from the next status on; one that was never requested is not.</summary>
    [Fact]
    public async Task Status_RequestWithoutFile_CountsALostEpisodeAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        JsonElement before = await StationRig.StatusAsync(host);
        await host.Services.GetRequiredService<EpisodeStore>().MarkRequestedAsync("show-b", EpisodeStoreSeed.EpisodeId(2), s_enclosure.ToString(), s_now, TestContext.Current.CancellationToken);

        // Act
        JsonElement after = await StationRig.StatusAsync(host);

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
        JsonElement before = await StationRig.StatusAsync(host);
        await EpisodeStoreSeed.AsRunShowAsync(host.StateRoot, DevelopmentRun, s_now, "show-b", EpisodeStoreSeed.EpisodeId(1));

        // Act
        JsonElement after = await StationRig.StatusAsync(host);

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
        string store = new StateRootPaths(host.StateRoot).EpisodeStore(feedId);
        if (!isLocked)
        {
            await File.WriteAllTextAsync(store, "{", TestContext.Current.CancellationToken);
        }

        using FileStream? held = isLocked ? new(store, FileMode.Open, FileAccess.Read, FileShare.None) : null;

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"used_bytes":5058,"limit_bytes":10737418240,"episodes":6,"stock_hours":""" + stockHours + "}", reply.GetProperty("archive").GetRawText());
        JsonElement[] shows = [.. reply.GetProperty("shows").EnumerateArray()];
        Assert.Equal([DatedFeedId, "show-a", "show-b"], shows.Select(s => s.GetProperty("feed_id").GetString()));
        Assert.Equal(feedId, Assert.Single(shows, s => s.GetProperty("lost_episodes").ValueKind == JsonValueKind.Null).GetProperty("feed_id").GetString());
    }

    /// <summary>While the episodes folder cannot be listed, its size, its number of episodes and the stock hours are null, and the shows are there.</summary>
    [Fact]
    public async Task Status_EpisodesFolderUnreadable_GivesNullForWhatItHoldsAsync()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        string folder = new StateRootPaths(host.StateRoot).Episodes;
        using DeniedAccess denied = DeniedAccess.To(folder, DeniedRight.ListFolder);
        Assert.SkipWhen(DeniedAccess.CanList(folder), "This account lists the folder despite the removed permission (root, or the backup privilege of an elevated Git Bash).");

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"used_bytes":null,"limit_bytes":10737418240,"episodes":null,"stock_hours":null}""", reply.GetProperty("archive").GetRawText());
        Assert.Equal(3, reply.GetProperty("shows").GetArrayLength());
    }

    /// <summary>With no episodes folder and no store, as before the first feed read, the archive is empty and no show has played.</summary>
    [Fact]
    public async Task Status_NoEpisodesFolder_GivesAnEmptyArchiveAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(StationRig.SpeechPlaceholder, new FakeAudioPlayer(), new FakeTimeProvider(s_now));

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"used_bytes":0,"limit_bytes":10737418240,"episodes":0,"stock_hours":0}""", reply.GetProperty("archive").GetRawText());
        Assert.Equal("""[{"feed_id":"radio-podcast-en","kind":"dated","has_played":false,"last_aired_at":null,"lost_episodes":0}]""", reply.GetProperty("shows").GetRawText());
    }

    /// <summary>While the as-run log cannot be read, which tells of the blocks too, the route gives 500 without a body.</summary>
    [Fact]
    public async Task Status_AsRunLogUnreadable_Gives500Async()
    {
        // Arrange
        using DirectorTestHost host = await StartWithShowsAsync();
        using FileStream held = new(new StateRootPaths(host.StateRoot).AsRun, FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, StationRig.StatusRoute, cookie: null, HostTestConfig.ControlToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Only the control token from a loopback address gets the status: another remote address and a missing one give 403; no credential, a wrong
    /// token, the cookie of a sign-in and the read-only token give 401. A refused call has no body and asks no other host; a 403 writes one line.
    /// </summary>
    /// <param name="caller">The caller.</param>
    /// <param name="expected">The expected status code.</param>
    [Theory]
    [InlineData("remote_address", HttpStatusCode.Forbidden)]
    [InlineData("missing_address", HttpStatusCode.Forbidden)]
    [InlineData("no_credential", HttpStatusCode.Unauthorized)]
    [InlineData("wrong_token", HttpStatusCode.Unauthorized)]
    [InlineData("sign_in_cookie", HttpStatusCode.Unauthorized)]
    [InlineData("read_only_token", HttpStatusCode.Unauthorized)]
    public async Task Status_OtherCaller_IsRefusedBeforeAnythingIsReadAsync(string caller, HttpStatusCode expected)
    {
        // Arrange
        using FakeWriterServer writer = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken);
        using DirectorTestHost host = await LanPageRig.StartAsync(adjust: values => values[WriterClientSettings.BaseUrlKey] = writer.BaseUrl.ToString());
        string? cookie = caller == "sign_in_cookie" ? await LanPageRig.CookieAsync(host) : null;
        string? bearer = caller switch
        {
            "remote_address" or "missing_address" => HostTestConfig.ControlToken,
            "wrong_token" => "wrong-token-wrong-token-wrong-token-0",
            "read_only_token" => DirectorTestHost.ReadOnlyToken,
            _ => null,
        };
        IPAddress? loopback = host.RemoteAddress;
        host.RemoteAddress = caller switch
        {
            "remote_address" => IPAddress.Parse("192.0.2.10"),
            "missing_address" => null,
            _ => loopback,
        };

        // Act
        using HttpResponseMessage refused = await LanPageRig.SendAsync(host, StationRig.StatusRoute, cookie, bearer);
        int asked = writer.HealthRequests.Count;
        host.RemoteAddress = loopback;
        await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal(expected, refused.StatusCode);
        Assert.Empty(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal((0, 1), (asked, writer.HealthRequests.Count));
        Assert.Equal(expected == HttpStatusCode.Forbidden ? 1 : 0, host.Logs.Messages.Count(m => m == "Route /control/status: not from this machine; request refused."));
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
        string[] before = Contents(paths);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        Assert.Equal("""{"used_bytes":2102210,"limit_bytes":2097152,"episodes":6,"stock_hours":2.7}""", reply.GetProperty("archive").GetRawText());
        Assert.Equal(before, Contents(paths));
    }

    private static string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    private static JsonElement ShowB(JsonElement reply) =>
        Assert.Single(reply.GetProperty("shows").EnumerateArray(), s => s.GetProperty("feed_id").GetString() == "show-b");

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
