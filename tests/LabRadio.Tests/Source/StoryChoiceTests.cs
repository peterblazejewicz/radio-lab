// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>
/// Tests for the choice of the stories, alone: whether a feed may be used, the items that a check dropped, the order and the limit of the
/// stories, and the headlines that fill the list up.
/// </summary>
public sealed class StoryChoiceTests : IDisposable
{
    private const string FirstFeedId = "mainichi-en";
    private const string FirstHost = "feed.example";
    private const string Http403 = "http_403";
    private const string Http451 = "http_451";
    private const string Scheduled = "2026-12-13";
    private const string Development = "2026-12-13.1";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-story-choice-").FullName;
    private readonly IOptions<FeedListSettings> _feeds;

    /// <summary>Initializes a new instance of the <see cref="StoryChoiceTests"/> class.</summary>
    public StoryChoiceTests() => this._feeds = TestSettings.FeedList(TestSettings.Configuration(this._stateRoot), new FakeTimeProvider(s_now));

    private FeedDefinition FirstFeed => this._feeds.Value.Feeds[0];

    private FeedDefinition SecondFeed => this._feeds.Value.Feeds[1];

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A feed that is off may not be used in a scheduled programme, but in a development run. A feed whose host is stopped may be used in
    /// neither. When both apply, the off flag is the reason.
    /// </summary>
    /// <param name="enabled">The flag of the feed; null for a feed without one.</param>
    /// <param name="stopReason">Why its host is stopped; null for a host that is not.</param>
    /// <param name="development">Whether the choice is for a development run.</param>
    /// <param name="expected">The reason; null when the feed may be used.</param>
    [Theory]
    [InlineData(null, null, false, null)]
    [InlineData(true, null, false, null)]
    [InlineData(false, null, false, "disabled")]
    [InlineData(false, null, true, null)]
    [InlineData(null, Http403, false, "stopped http_403")]
    [InlineData(true, Http451, true, "stopped http_451")]
    [InlineData(false, Http403, false, "disabled")]
    [InlineData(false, Http403, true, "stopped http_403")]
    public async Task SkipReasonAsync_FlagAndStop_DecideWhetherTheFeedMayBeUsedAsync(bool? enabled, string? stopReason, bool development, string? expected)
    {
        // Arrange
        await new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(
            FetchState.New(FirstHost, s_now, TimeSpan.FromHours(3)) with { StopReason = stopReason },
            TestContext.Current.CancellationToken);

        // Act
        string? reason = await this.Create().SkipReasonAsync(this.FirstFeed with { Enabled = enabled }, development, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, reason);
    }

    /// <summary>
    /// The first feed is stopped and has a reason, the second one is free and has none; the choice from the second one has its id and its
    /// stories, the newest first.
    /// </summary>
    [Fact]
    [Skill("choose_stories", typeof(StoryChoice))]
    public async Task SkipReasonAndChoose_FirstFeedStopped_FreeTheSecondFeedAndOrderItsStoriesAsync()
    {
        // Arrange
        await new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(
            FetchState.New(FirstHost, s_now, TimeSpan.FromHours(3)) with { StopReason = Http403 },
            TestContext.Current.CancellationToken);
        StoryChoice choice = this.Create();
        FeedItem[] usable = [Item("older", publishedHours: -3) with { FeedId = this.SecondFeed.Id }, Item("newer", publishedHours: -1) with { FeedId = this.SecondFeed.Id }];

        // Act
        string? first = await choice.SkipReasonAsync(this.FirstFeed, development: false, TestContext.Current.CancellationToken);
        string? second = await choice.SkipReasonAsync(this.SecondFeed, development: false, TestContext.Current.CancellationToken);
        (SelectedItems selected, _) = choice.Choose(this.SecondFeed, usable, development: false);

        // Assert
        Assert.Equal(("stopped http_403", null), (first, second));
        Assert.Equal("nippon-en", selected.FeedId);
        Assert.Equal(["newer", "older"], selected.Items.Select(i => i.ItemId));
    }

    /// <summary>
    /// The stories have the id of their feed and go by time, the newest first: by publication, or by the fetch when there is no
    /// publication time or when it is later than the fetch. Two of the same time keep their order.
    /// </summary>
    [Fact]
    public void Choose_UsableItems_OrdersThemNewestFirst()
    {
        // Arrange
        FeedItem[] usable =
        [
            Item("four-hours", publishedHours: -4),
            Item("two-hours", publishedHours: -2),
            Item("four-hours-too", publishedHours: -4),
            Item("no-date") with { PublishedAt = null, FetchedAt = s_now.AddHours(-1) },
            Item("future") with { PublishedAt = s_now.AddHours(5), FetchedAt = s_now.AddHours(-3) },
        ];

        // Act
        (SelectedItems selected, _) = this.Create().Choose(this.FirstFeed, usable, development: false);

        // Assert
        Assert.Equal(FirstFeedId, selected.FeedId);
        Assert.Equal(["no-date", "two-hours", "future", "four-hours", "four-hours-too"], selected.Items.Select(i => i.ItemId));
        Assert.Empty(selected.FromJapanese);
    }

    /// <summary>In a development run the stories that no run has played go first; in a scheduled programme only the time counts.</summary>
    /// <param name="development">Whether the choice is for a development run.</param>
    /// <param name="expected">The ids in order.</param>
    [Theory]
    [InlineData(true, "older oldest scheduled development")]
    [InlineData(false, "scheduled development older oldest")]
    public async Task Choose_PlayedItems_GoLastInADevelopmentRunAsync(bool development, string expected)
    {
        // Arrange
        await this.PlayedAsync(Scheduled, "scheduled", hoursAgo: 40);
        await this.PlayedAsync(Development, "development", hoursAgo: 40);
        FeedItem[] usable =
        [
            Item("scheduled", publishedHours: -1),
            Item("development", publishedHours: -2),
            Item("oldest", publishedHours: -4),
            Item("older", publishedHours: -3),
        ];

        // Act
        (SelectedItems selected, _) = this.Create().Choose(this.FirstFeed, usable, development);

        // Assert
        Assert.Equal(expected.Split(' '), selected.Items.Select(i => i.ItemId));
    }

    /// <summary>Of more than eight items the eight newest are chosen; the count has the item without a place too.</summary>
    [Fact]
    public void Choose_NineItems_TakesTheEightNewest()
    {
        // Arrange
        FeedItem[] items = [.. Enumerable.Range(1, 9).Reverse().Select(n => Item($"n{n}", publishedHours: -n))];

        // Act
        (SelectedItems selected, int usable) = this.Create().Choose(this.FirstFeed, items, development: false);

        // Assert
        Assert.Equal(["n1", "n2", "n3", "n4", "n5", "n6", "n7", "n8"], selected.Items.Select(i => i.ItemId));
        Assert.Equal(9, usable);
    }

    /// <summary>
    /// An item whose text a check dropped is not chosen again, whichever run the check was in and whichever run chooses. One that passed the
    /// check and was lost after it, and one that was lost before its check, can be chosen again.
    /// </summary>
    /// <param name="programmeId">The programme of the check; null when no check has seen the item.</param>
    /// <param name="verdict">The verdict of the check.</param>
    /// <param name="development">Whether the choice is for a development run.</param>
    /// <param name="isChosen">Whether the item is chosen.</param>
    [Theory]
    [Skill("choose_stories", typeof(StoryChoice))]
    [InlineData(Scheduled, GateVerdict.Drop, false, false)]
    [InlineData(Development, GateVerdict.Drop, false, false)]
    [InlineData(Scheduled, GateVerdict.Drop, true, false)]
    [InlineData(Scheduled, GateVerdict.Pass, false, true)]
    [InlineData(null, GateVerdict.Pass, false, true)]
    public async Task Choose_ItemOfAnEarlierRun_IsLeftOutOnlyWhenACheckDroppedItAsync(string? programmeId, GateVerdict verdict, bool development, bool isChosen)
    {
        // Arrange
        if (programmeId is not null)
        {
            await TestSelect.CheckedAsync(this._stateRoot, programmeId, "earlier", verdict);
        }

        // Act
        (SelectedItems selected, int usable) = this.Create().Choose(this.FirstFeed, [Item("earlier", publishedHours: -1), Item("new", publishedHours: -2)], development);

        // Assert
        Assert.Equal(isChosen ? ["earlier", "new"] : ["new"], selected.Items.Select(i => i.ItemId));
        Assert.Equal(isChosen ? 2 : 1, usable);
    }

    /// <summary>A dropped item takes no place: of nine items without the newest one, which was dropped, the other eight are chosen.</summary>
    [Fact]
    public async Task Choose_NewestOfNineItemsDropped_TakesTheOtherEightAsync()
    {
        // Arrange
        await TestSelect.CheckedAsync(this._stateRoot, Scheduled, "n1", GateVerdict.Drop);
        FeedItem[] items = [.. Enumerable.Range(1, 9).Select(n => Item($"n{n}", publishedHours: -n))];

        // Act
        (SelectedItems selected, int usable) = this.Create().Choose(this.FirstFeed, items, development: false);

        // Assert
        Assert.Equal(["n2", "n3", "n4", "n5", "n6", "n7", "n8", "n9"], selected.Items.Select(i => i.ItemId));
        Assert.Equal(8, usable);
    }

    /// <summary>A feed whose items were all dropped is not chosen, like one without a usable item.</summary>
    [Fact]
    public async Task Choose_EveryItemDropped_GivesNoFeedAsync()
    {
        // Arrange
        await TestSelect.CheckedAsync(this._stateRoot, Scheduled, "a", GateVerdict.Drop);
        await TestSelect.CheckedAsync(this._stateRoot, Scheduled, "b", GateVerdict.Drop);

        // Act
        (SelectedItems selected, int usable) = this.Create().Choose(this.FirstFeed, [Item("a"), Item("b")], development: false);

        // Assert
        Assert.Null(selected.FeedId);
        Assert.Empty(selected.Items);
        Assert.Equal(0, usable);
    }

    /// <summary>A feed without a usable item is not chosen.</summary>
    [Fact]
    public void Choose_NoUsableItem_GivesNoFeed()
    {
        // Arrange & Act
        (SelectedItems selected, _) = this.Create().Choose(this.FirstFeed, [], development: false);

        // Assert
        Assert.Null(selected.FeedId);
        Assert.Empty(selected.Items);
    }

    /// <summary>
    /// Headlines fill the list up to eight, the stories included, the newest first; the stories stay as they are. The count has the
    /// headlines without a place too.
    /// </summary>
    /// <param name="stories">The number of stories.</param>
    /// <param name="expected">The number of headlines that get a place.</param>
    [Theory]
    [InlineData(1, 7)]
    [InlineData(6, 2)]
    [InlineData(8, 0)]
    public async Task FillUpAsync_MoreHeadlinesThanPlaces_FillsUpToEightAsync(int stories, int expected)
    {
        // Arrange
        SelectedItems chosen = Chosen([.. Enumerable.Repeat("Ferry service resumes", stories)]);
        FeedItem[] headlines = [.. Enumerable.Range(1, 9).Reverse().Select(n => Item($"ja{n}", "図書館が開館", publishedHours: -n))];

        // Act
        (SelectedItems selected, int usable) = await this.FillUpAsync(chosen, headlines);

        // Assert
        Assert.Equal((FirstFeedId, chosen.Items), (selected.FeedId, selected.Items));
        Assert.Equal(Enumerable.Range(1, expected).Select(n => $"ja{n}"), selected.FromJapanese.Select(i => i.ItemId));
        Assert.Equal(9, usable);
    }

    /// <summary>
    /// A headline whose text a check dropped, in a scheduled programme or in a development run, takes no place in either: the next one gets it.
    /// </summary>
    /// <param name="checkedIn">The programme of the check.</param>
    /// <param name="development">Whether the choice is for a development run.</param>
    [Theory]
    [InlineData(Scheduled, false)]
    [InlineData(Development, false)]
    [InlineData(Scheduled, true)]
    public async Task FillUpAsync_DroppedHeadline_LeavesItsPlaceToTheNextOneAsync(string checkedIn, bool development)
    {
        // Arrange
        await TestSelect.CheckedAsync(this._stateRoot, checkedIn, "ja1", GateVerdict.Drop);
        FeedItem[] headlines = [.. Enumerable.Range(1, 4).Select(n => Item($"ja{n}", "図書館が開館", publishedHours: -n))];

        // Act
        (SelectedItems selected, int usable) = await this.FillUpAsync(Chosen([.. Enumerable.Repeat("Ferry service resumes", 6)]), headlines, development);

        // Assert
        Assert.Equal(["ja2", "ja3"], selected.FromJapanese.Select(i => i.ItemId));
        Assert.Equal(3, usable);
    }

    /// <summary>In a development run the headlines that no run has played go first.</summary>
    [Fact]
    public async Task FillUpAsync_PlayedHeadlineInADevelopmentRun_GoesLastAsync()
    {
        // Arrange
        await this.PlayedAsync(Scheduled, "played", hoursAgo: 60);
        FeedItem[] headlines = [Item("played", "図書館が開館", publishedHours: -1), Item("new", "美術館が開館", publishedHours: -2)];

        // Act
        (SelectedItems selected, _) = await this.FillUpAsync(Chosen("Ferry service resumes"), headlines, development: true);

        // Assert
        Assert.Equal(["new", "played"], selected.FromJapanese.Select(i => i.ItemId));
    }

    /// <summary>
    /// A headline that shares a number, a clock time or a name with a chosen story may be the same story and is left out. A name counts in
    /// each of its forms and without the kind of place at its end; a number of another kind, a number that is only a word, and the kind of
    /// place alone do not count.
    /// </summary>
    /// <param name="story">The title of the second story.</param>
    /// <param name="headline">The headline.</param>
    /// <param name="isKept">Whether the headline is kept.</param>
    [Theory]
    [InlineData("Library lends 340 books", "図書館が本340冊を貸し出し", false)]
    [InlineData("Library lends 350 books", "図書館が本340冊を貸し出し", true)]
    [InlineData("Library opens at 3 p.m.", "図書館が午後3時に開館", false)]
    [InlineData("Library lends 900 books", "図書館が午後3時に開館", true)]
    [InlineData("One library reopens", "図書館1館が再開", true)]
    [InlineData("Library in Kyoto reopens", "京都の図書館が再開", false)]
    [InlineData("Library in Osaka reopens", "京都の図書館が再開", true)]
    [InlineData("Library in Ishikawa Prefecture reopens", "石川県の図書館が再開", false)]
    [InlineData("Library in Ishikawa reopens", "石川県の図書館が再開", false)]
    [InlineData("Prefecture reopens library", "石川県の図書館が再開", true)]
    [InlineData("Library near Kashiwazaki-Kariwa reopens", "柏崎刈羽原発の図書館が再開", false)]
    [InlineData("U.S. opens library", "米国が図書館を開館", false)]
    [InlineData("States united on library", "米国が図書館を開館", true)]
    public async Task FillUpAsync_HeadlineOfAChosenStory_IsLeftOutAsync(string story, string headline, bool isKept)
    {
        // Arrange
        SelectedItems chosen = Chosen("Ferry service resumes", story);

        // Act
        (SelectedItems selected, int usable) = await this.FillUpAsync(chosen, [Item("ja", headline)]);

        // Assert
        Assert.Equal(isKept ? 1 : 0, usable);
        Assert.Equal(isKept ? [headline] : Array.Empty<string>(), selected.FromJapanese.Select(i => i.Title));
    }

    /// <summary>
    /// A headline of a story that a scheduled programme played in the last 48 hours is left out, whichever news feed the story came from.
    /// An earlier airing, one of a development run, and a stored story that has not aired do not count.
    /// </summary>
    /// <param name="secondFeed">Whether the story is one of the second news feed.</param>
    /// <param name="programmeId">The programme that played it; null for none.</param>
    /// <param name="hoursAgo">The time since then.</param>
    /// <param name="isKept">Whether the headline is kept.</param>
    [Theory]
    [InlineData(false, Scheduled, 47, false)]
    [InlineData(true, Scheduled, 47, false)]
    [InlineData(false, Scheduled, 48, false)]
    [InlineData(false, Scheduled, 49, true)]
    [InlineData(false, Development, 47, true)]
    [InlineData(false, null, 0, true)]
    public async Task FillUpAsync_HeadlineOfAStoryThatAired_IsLeftOutFor48HoursAsync(bool secondFeed, string? programmeId, int hoursAgo, bool isKept)
    {
        // Arrange
        await AtomicFile.WriteJsonAsync(
            new StateRootPaths(this._stateRoot).Items((secondFeed ? this.SecondFeed : this.FirstFeed).Id),
            new ItemStore.StoreFile([Item("aired", "Library lends 340 books")]),
            TestContext.Current.CancellationToken);
        if (programmeId is not null)
        {
            await this.PlayedAsync(programmeId, "aired", hoursAgo);
        }

        // Act
        (SelectedItems selected, int usable) = await this.FillUpAsync(Chosen("Ferry service resumes"), [Item("ja", "図書館が本340冊を貸し出し")]);

        // Assert
        Assert.Equal(isKept ? 1 : 0, usable);
        Assert.Equal(isKept ? 1 : 0, selected.FromJapanese.Count);
    }

    private static FeedItem Item(string id, string title = "Ferry service resumes", int publishedHours = -1) =>
        new(id, FirstFeedId, "Harbor Daily", title, "An invented lead.", s_now.AddHours(publishedHours), s_now, "https://feed.example/" + id);

    private static SelectedItems Chosen(params string[] titles) => new([.. titles.Select((title, n) => Item($"en{n}", title))], FirstFeedId);

    private StoryChoice Create() => TestSelect.CreateChoice(this._stateRoot, new FakeTimeProvider(s_now), this._feeds);

    private Task<(SelectedItems Selected, int Usable)> FillUpAsync(SelectedItems chosen, FeedItem[] headlines, bool development = false) =>
        this.Create().FillUpAsync(chosen, headlines, development, s_now, TestContext.Current.CancellationToken);

    private Task PlayedAsync(string programmeId, string itemId, int hoursAgo) =>
        StateSeed.PlayedItemAsync(this._stateRoot, programmeId, itemId, s_now.AddHours(-hoursAgo));
}
