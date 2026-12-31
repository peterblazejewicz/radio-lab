// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>
/// Tests for the filter of the stored items, alone: repeats, the age limit, aired items and wire copy of a news feed, and the first
/// three for Japanese headlines.
/// </summary>
public sealed class ItemFilterTests : IDisposable
{
    private const string FeedId = "harbor-news";
    private const string Scheduled = "2026-12-14";
    private const string Development = "2026-12-14.1";
    private const string OwnCredit = "Harbor Daily";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_maxItemAge = TimeSpan.FromHours(30);
    private static readonly HashSet<string> s_noneHeld = [];
    private static readonly FeedDefinition s_feed = new()
    {
        Id = FeedId,
        Url = new Uri("https://feed.example/rss"),
        SourceName = OwnCredit,
        Role = FeedRole.News,
        MaxItemAge = s_maxItemAge,
    };

    private static readonly FeedDefinition s_wireDropFeed = s_feed with { WireDrop = true, OwnCredit = OwnCredit };
    private static readonly FeedDefinition s_japaneseFeed = s_feed with { Id = "harbor-ja", Role = FeedRole.NewsJapanese };
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-item-filter-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A repeat, an old item, an aired one and wire copy are left out. The result has the number of stored items and the usable ones,
    /// unchanged and in store order.
    /// </summary>
    [Fact]
    [Skill("filter_items", typeof(ItemFilter))]
    public async Task ReadNewsAsync_StoredItems_CountsAllAndKeepsTheUsableOnesAsync()
    {
        // Arrange
        FeedItem older = Item("older", publishedHours: -5);
        FeedItem newer = Item("newer", publishedHours: -1);
        await this.StoreAsync(older, Item("older", "Second copy"), Item("old", publishedHours: -31), Item("aired"), Item("wire", "Port talks resume (AP)"), newer);
        await this.PlayedAsync(Scheduled, "aired");

        // Act
        (int stored, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_wireDropFeed);

        // Assert
        Assert.Equal(6, stored);
        Assert.Equal([older, newer], kept);
    }

    /// <summary>A feed without a store has no items.</summary>
    [Fact]
    public async Task ReadNewsAsync_NoStore_GivesNoItemsAsync()
    {
        // Arrange & Act
        (int stored, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_feed);

        // Assert
        Assert.Equal(0, stored);
        Assert.Empty(kept);
    }

    /// <summary>Of the items with one id the first is kept.</summary>
    [Fact]
    public async Task ReadNewsAsync_RepeatedId_KeepsTheFirstCopyAsync()
    {
        // Arrange
        await this.StoreAsync(Item("a", "First title"), Item("a", "Second title"), Item("b", "Third title"));

        // Act
        (int stored, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_feed);

        // Assert
        Assert.Equal(3, stored);
        Assert.Equal(["First title", "Third title"], kept.Select(i => i.Title));
    }

    /// <summary>
    /// An item at the age limit of its feed is kept, one a tick older is left out. The age counts from the publication, or from the fetch
    /// when there is no publication time or when it is later than the fetch.
    /// </summary>
    [Fact]
    public async Task ReadNewsAsync_ItemsAtTheAgeLimit_LeavesOutTheOlderOnesAsync()
    {
        // Arrange
        DateTimeOffset atLimit = s_now - s_maxItemAge;
        DateTimeOffset over = atLimit - TimeSpan.FromTicks(1);
        await this.StoreAsync(
            Dated("published-at-limit", atLimit, s_now),
            Dated("published-over", over, s_now),
            Dated("fetched-at-limit", null, atLimit),
            Dated("fetched-over", null, over),
            Dated("future-at-limit", s_now, atLimit),
            Dated("future-over", s_now, over));

        // Act
        (_, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_feed);

        // Assert
        Assert.Equal(["published-at-limit", "fetched-at-limit", "future-at-limit"], kept.Select(i => i.ItemId));
    }

    /// <summary>
    /// For a scheduled programme an item that a scheduled programme played is left out, and one that only a development run played is
    /// kept. A development run keeps both.
    /// </summary>
    /// <param name="development">Whether the items are for a development run.</param>
    /// <param name="expected">The ids that are kept.</param>
    [Theory]
    [InlineData(false, "new development")]
    [InlineData(true, "new scheduled development")]
    public async Task ReadNewsAsync_AiredItems_AreLeftOutOfAScheduledProgrammeOnlyAsync(bool development, string expected)
    {
        // Arrange
        await this.StoreAsync(Item("new"), Item("scheduled"), Item("development"));
        await this.PlayedAsync(Scheduled, "scheduled");
        await this.PlayedAsync(Development, "development");

        // Act
        (_, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_feed, development);

        // Assert
        Assert.Equal(expected.Split(' '), kept.Select(i => i.ItemId));
    }

    /// <summary>
    /// Wire copy: a dateline of the lead that names a wire service, or that has a bracketed credit other than the feed's own. The dateline
    /// ends at the first dash.
    /// </summary>
    /// <param name="lead">The lead.</param>
    /// <param name="isKept">Whether the item is kept.</param>
    [Theory]
    [InlineData("HARBORTON (Kyodo) -- Ferry service resumed", false)]
    [InlineData("HARBORTON (Jiji Press) — Ferry service resumed", false)]
    [InlineData("HARBORTON (AP) – Ferry service resumed", false)]
    [InlineData("HARBORTON (Xinhua) - Ferry service resumed", false)]
    [InlineData("reuters -- Ferry service resumed", false)]
    [InlineData("HARBORTON (Island Weekly) -- Ferry service resumed", false)]
    [InlineData("HARBORTON (Harbor Daily) -- Ferry service resumed", true)]
    [InlineData("HARBORTON (Harbor Daily) (Island Weekly) -- Ferry service resumed", false)]
    [InlineData("HARBORTON -- Ferry service resumed", true)]
    [InlineData("HARBORTON -- The ferry line (AP partner) said -- on Tuesday", true)]
    [InlineData("HARBORTON -- The ferry line (AP partner) said — on Tuesday", true)]
    [InlineData("APEC ministers -- in a statement -- said", true)]
    [InlineData("Ferry service resumed, Kyodo said", true)]
    [InlineData("", true)]
    public async Task ReadNewsAsync_LeadOfWireCopy_LeavesTheItemOutAsync(string lead, bool isKept)
    {
        // Arrange
        await this.StoreAsync(Item("a") with { Lead = lead });

        // Act
        (int stored, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_wireDropFeed);

        // Assert
        Assert.Equal((1, isKept ? 1 : 0), (stored, kept.Count));
    }

    /// <summary>Wire copy: a title whose dateline or bracketed credit names a wire service; other brackets are no credit.</summary>
    /// <param name="title">The title.</param>
    /// <param name="isKept">Whether the item is kept.</param>
    [Theory]
    [InlineData("Port talks resume (AP)", false)]
    [InlineData("Yonhap -- Port talks resume", false)]
    [InlineData("Port talks resume (update)", true)]
    [InlineData("Harborton -- AP club meets", true)]
    [InlineData("APEC ministers meet", true)]
    public async Task ReadNewsAsync_TitleOfWireCopy_LeavesTheItemOutAsync(string title, bool isKept)
    {
        // Arrange
        await this.StoreAsync(Item("a", title));

        // Act
        (int stored, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_wireDropFeed);

        // Assert
        Assert.Equal((1, isKept ? 1 : 0), (stored, kept.Count));
    }

    /// <summary>Of a feed that does not drop wire copy, an item with the credit of a wire service is kept.</summary>
    [Fact]
    public async Task ReadNewsAsync_FeedWithoutWireDrop_KeepsWireCopyAsync()
    {
        // Arrange
        await this.StoreAsync(Item("a", "Port talks resume (AP)") with { Lead = "HARBORTON (Kyodo) -- Ferry service resumed" });

        // Act
        (_, IReadOnlyList<FeedItem> kept) = await this.ReadAsync(s_feed);

        // Assert
        Assert.Single(kept);
    }

    /// <summary>
    /// Of Japanese headlines a repeated id, one over the age limit and one that aired are left out; the limit itself is still kept, and so
    /// is a headline with the credit of a wire service. The others stay unchanged and in order.
    /// </summary>
    [Fact]
    public async Task KeepUsable_Headlines_LeavesOutRepeatsOldAndAiredOnesAsync()
    {
        // Arrange
        DateTimeOffset atLimit = s_now - s_maxItemAge;
        FeedItem[] headlines =
        [
            Item("a", "図書館が開館"),
            Item("a", "図書館が閉館"),
            Dated("at-limit", atLimit, s_now),
            Dated("over", atLimit - TimeSpan.FromTicks(1), s_now),
            Item("aired"),
            Item("credit", "港で会談 (AP)"),
        ];
        await this.PlayedAsync(Scheduled, "aired");

        // Act
        IReadOnlyList<FeedItem> kept = this.Create().KeepUsable(s_japaneseFeed, headlines, s_noneHeld, development: false, s_now);

        // Assert
        Assert.Equal([headlines[0], headlines[2], headlines[5]], kept);
    }

    /// <summary>
    /// An item that another programme holds is left out, as news and as a Japanese headline, and also of a development run, which leaves out
    /// no aired one.
    /// </summary>
    /// <param name="development">Whether the items are for a development run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadNewsAsync_HeldItem_IsLeftOutOfEveryRunAsync(bool development)
    {
        // Arrange
        FeedItem[] items = [Item("held"), Item("free")];
        await this.StoreAsync(items);
        HashSet<string> held = ["held", "of-another-feed"];

        // Act
        (int stored, IReadOnlyList<FeedItem> news) = await this.Create().ReadNewsAsync(s_feed, held, development, s_now, TestContext.Current.CancellationToken);
        IReadOnlyList<FeedItem> headlines = this.Create().KeepUsable(s_japaneseFeed, items, held, development, s_now);

        // Assert
        Assert.Equal(2, stored);
        Assert.Equal(["free"], news.Select(i => i.ItemId));
        Assert.Equal(["free"], headlines.Select(i => i.ItemId));
    }

    /// <summary>A development run keeps a headline that has aired. It does not need the as-run log, which cannot be opened here.</summary>
    [Fact]
    public async Task KeepUsable_AiredHeadlineInADevelopmentRun_IsKeptAsync()
    {
        // Arrange
        await this.PlayedAsync(Scheduled, "aired");
        using FileStream held = new(new StateRootPaths(this._stateRoot).AsRun, FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        IReadOnlyList<FeedItem> kept = this.Create().KeepUsable(s_japaneseFeed, [Item("aired")], s_noneHeld, development: true, s_now);

        // Assert
        Assert.Single(kept);
    }

    private static FeedItem Item(string id, string title = "Ferry service resumes", int publishedHours = -1) =>
        new(id, FeedId, OwnCredit, title, "An invented lead.", s_now.AddHours(publishedHours), s_now, "https://feed.example/" + id);

    private static FeedItem Dated(string id, DateTimeOffset? published, DateTimeOffset fetched) => Item(id) with { PublishedAt = published, FetchedAt = fetched };

    private ItemFilter Create() => new(
        TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_now), NullLogger<ItemStore>.Instance),
        new AsRunIndex(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), NullLogger<AsRunIndex>.Instance),
        GateData.LoadWireCredits());

    private Task<(int Stored, IReadOnlyList<FeedItem> Kept)> ReadAsync(FeedDefinition feed, bool development = false) =>
        this.Create().ReadNewsAsync(feed, s_noneHeld, development, s_now, TestContext.Current.CancellationToken);

    private Task StoreAsync(params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(FeedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);

    private Task PlayedAsync(string programmeId, string itemId) =>
        JsonLines.AppendAsync(
            new StateRootPaths(this._stateRoot).AsRun,
            new AsRunEntry(programmeId, 3, AsRunEvent.Ended, EntryKind.NewsItem, [itemId], s_now.AddDays(-1), s_now.AddDays(-1), AsRunOutcome.Played, null),
            TestContext.Current.CancellationToken);
}
