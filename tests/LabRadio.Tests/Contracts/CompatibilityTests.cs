// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Contracts;

/// <summary>
/// State files written by earlier builds read unchanged: the as-run log, the item store and the host fetch state.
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

    private const string ItemStoreJson = """{"items":[{"item_id":"https://news.example/articles/1","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Invented title","lead":"Invented lead.","published_at":"2026-12-15T06:30:00+00:00","fetched_at":"2026-12-15T06:45:00+00:00","url":"https://news.example/articles/1#top"},{"item_id":"https://news.example/articles/2","feed_id":"mainichi-en","source_name":"The Mainichi","title":"Second invented title","lead":"","published_at":null,"fetched_at":"2026-12-15T06:46:00+00:00","url":"https://news.example/articles/2"}]}""";

    private const string M1HostFile = """{"host":"HOST","stop_reason":"http_403","next_fetch_at":"2026-12-15T09:00:00+00:00","current_interval":21600,"feed_floor":3600,"request_day":"2026-12-15","request_count":7,"robots":{"fetched_at":"2026-12-15T05:00:00+00:00","status":"rules","body":"User-agent: *\nAllow: /\n"},"validators":{"https://feed.example/rss":{"etag":"\"v1\"","last_modified":"Mon, 14 Dec 2026 23:00:00 GMT"}}}""";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-compat-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A second-build as-run log reads with every record (eight lines, the programme-level <c>content_omitted</c> and
    /// <c>news_omitted</c> lines included), and the played, aired and pair-airing sets have the second-build values.
    /// </summary>
    [Fact]
    public async Task AsRunReader_SecondBuildLog_ReadsEveryRecordAndGivesTheSecondBuildSetsAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        await File.WriteAllTextAsync(paths.AsRun, AsRunLines, TestContext.Current.CancellationToken);
        AsRunReader reader = new(paths, NullLogger<AsRunReader>.Instance);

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
    public async Task AsRunReader_FourthBuildLog_GivesTheFourthBuildAnswersAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.AsRun)!);
        await File.WriteAllTextAsync(paths.AsRun, FourthBuildAsRunLines, TestContext.Current.CancellationToken);
        AsRunReader reader = new(paths, NullLogger<AsRunReader>.Instance);
        RunningOrder order = new(
            "2026-12-23",
            new DateTimeOffset(2026, 12, 23, 7, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
            [.. Enumerable.Range(0, 4).Select(i => PlayoutRig.Entry(i, i, EntryKind.NewsItem, 10, 0))]);

        // Act
        IReadOnlyList<AsRunEntry> aired = reader.RecordsOf("2026-12-23");
        IReadOnlyList<AsRunEntry> skipped = reader.RecordsOf("2026-12-22");

        // Assert
        Assert.Equal(5, reader.Records().Count);
        Assert.Equal(["https://news.example/articles/7"], reader.AiredItemIds());
        Assert.Equal([("9000007", 1)], reader.PairAirings(scheduledOnly: true).Select(a => (a.Key, a.Value)));
        Assert.Equal(["episode-7"], reader.AiredEpisodeIds());
        Assert.Equal(["2026-12-22"], reader.TerminalProgrammes());
        Assert.True(AsRunReader.HasEnded(aired, order));
        Assert.True(AsRunReader.HasEnded(skipped, order: null));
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
}
