// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// The feed choice of <c>Select</c>: the news feeds in list order, the first one with a usable item wins, a stopped source and
/// the off flag of the fallback feed in a scheduled programme skip a feed, and a list never holds items of two feeds.
/// </summary>
public sealed class SelectFeedChoiceTests : IDisposable
{
    private const string MainichiFeedId = "mainichi-en";
    private const string NipponFeedId = "nippon-en";
    private const string MainichiHost = "feed.example";
    private const string NipponHost = "news.example";
    private const string JapaneseFeedId = "mainichi-ja";
    private const string Politics = "010";
    private const string Http403 = "http_403";
    private const string Http451 = "http_451";
    private const string ScheduledId = "2026-12-15";
    private const string DevelopmentId = "2026-12-15.1";
    private const string WireLead = "HARBORTON (Kyodo) -- Ferry service resumed on";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private static readonly PrepareProgramme s_start = new(ScheduledId, new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), SpeechReady: true);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-select-feed-").FullName;
    private readonly ListLoggerProvider _logs = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        this._logs.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>Mainichi with usable own items is chosen, and the nippon.com items are not sent.</summary>
    [Fact]
    [Skill("choose_stories", typeof(SelectExecutor))]
    public async Task HandleAsync_MainichiHasOwnItems_SendsMainichiItemsOnlyAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1), Mainichi("own-2", "Own two", -2));
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(MainichiFeedId, selected.FeedId);
        Assert.Equal(["Own one", "Own two"], selected.Items.Select(i => i.Title));
        Assert.All(selected.Items, i => Assert.Equal(MainichiFeedId, i.FeedId));
    }

    /// <summary>Mainichi with only wire copy gives the nippon.com items.</summary>
    [Fact]
    public async Task HandleAsync_MainichiHasOnlyWireCopy_SendsNipponItemsAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("wire-1", "Wire one", -1, WireLead), Mainichi("wire-2", "Wire two (Reuters)", -2));
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(NipponFeedId, selected.FeedId);
        Assert.Equal(["Nippon one", "Nippon two"], selected.Items.Select(i => i.Title));
        Assert.All(selected.Items, i => Assert.Equal(NipponFeedId, i.FeedId));
    }

    /// <summary>A stopped Mainichi source gives the nippon.com items, also when the Mainichi store holds own items.</summary>
    /// <param name="stopReason">The stop reason of the Mainichi host.</param>
    [Theory]
    [InlineData(Http403)]
    [InlineData(Http451)]
    public async Task HandleAsync_MainichiStopped_SendsNipponItemsAsync(string stopReason)
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        await this.StopAsync(MainichiHost, stopReason);
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(NipponFeedId, selected.FeedId);
        Assert.Equal(["Nippon one", "Nippon two"], selected.Items.Select(i => i.Title));
    }

    /// <summary>Both feeds empty, both stopped, or Mainichi empty with nippon.com stopped: an empty list with no feed id.</summary>
    /// <param name="mainichiItems">Whether the Mainichi store holds an own item.</param>
    /// <param name="mainichiStopped">Whether the Mainichi host is stopped.</param>
    /// <param name="nipponItems">Whether the nippon.com store holds an item.</param>
    /// <param name="nipponStopped">Whether the nippon.com host is stopped.</param>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, true)]
    public async Task HandleAsync_NoFeedUsable_SendsAnEmptyListWithNoFeedIdAsync(bool mainichiItems, bool mainichiStopped, bool nipponItems, bool nipponStopped)
    {
        // Arrange
        if (mainichiItems)
        {
            await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        }

        if (mainichiStopped)
        {
            await this.StopAsync(MainichiHost, Http403);
        }

        if (nipponItems)
        {
            await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1));
        }

        if (nipponStopped)
        {
            await this.StopAsync(NipponHost, Http451);
        }

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Empty(selected.Items);
        Assert.Null(selected.FeedId);
    }

    /// <summary>
    /// Over every combination of a Mainichi store (empty, own items, only wire copy, stopped) and a nippon.com store (empty,
    /// items, stopped), the list holds the items of one feed only, the one its feed id names.
    /// </summary>
    /// <param name="mainichi">The Mainichi store: empty, own, wire or stopped.</param>
    /// <param name="nippon">The nippon.com store: empty, items or stopped.</param>
    /// <param name="feedId">The expected feed id; null for an empty list.</param>
    /// <param name="count">The expected item count.</param>
    [Theory]
    [InlineData("empty", "empty", null, 0)]
    [InlineData("empty", "items", NipponFeedId, 3)]
    [InlineData("empty", "stopped", null, 0)]
    [InlineData("own", "empty", MainichiFeedId, 2)]
    [InlineData("own", "items", MainichiFeedId, 2)]
    [InlineData("own", "stopped", MainichiFeedId, 2)]
    [InlineData("wire", "empty", null, 0)]
    [InlineData("wire", "items", NipponFeedId, 3)]
    [InlineData("wire", "stopped", null, 0)]
    [InlineData("stopped", "empty", null, 0)]
    [InlineData("stopped", "items", NipponFeedId, 3)]
    [InlineData("stopped", "stopped", null, 0)]
    public async Task HandleAsync_StoreCombination_NeverMixesFeedsAsync(string mainichi, string nippon, string? feedId, int count)
    {
        // Arrange
        FeedItem[] mainichiItems = mainichi == "wire"
            ? [Mainichi("wire-1", "Wire one", -1, WireLead)]
            : [Mainichi("own-1", "Own one", -1), Mainichi("own-2", "Own two", -2), Mainichi("wire-1", "Wire one", -3, WireLead)];
        if (mainichi != "empty")
        {
            await this.StoreAsync(MainichiFeedId, mainichiItems);
        }

        if (mainichi == "stopped")
        {
            await this.StopAsync(MainichiHost, Http403);
        }

        if (nippon != "empty")
        {
            await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2), Nippon("n-3", "Nippon three", -3));
        }

        if (nippon == "stopped")
        {
            await this.StopAsync(NipponHost, Http451);
        }

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(feedId, selected.FeedId);
        Assert.Equal(count, selected.Items.Count);
        Assert.All(selected.Items, i => Assert.Equal(feedId, i.FeedId));
    }

    /// <summary>
    /// The nippon.com list takes that feed's own filters: a repeat is sent once, its 7-day age limit keeps a 3-day-old item that
    /// the Mainichi limit of 36 h would drop and drops an 8-day-old one, an aired item is dropped, and with its wire drop off a
    /// wire-credited item is kept.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NipponChosen_AppliesItsOwnFiltersAsync()
    {
        // Arrange
        await this.StoreAsync(
            NipponFeedId,
            Nippon("repeat", "Repeat, first copy", -1),
            Nippon("repeat", "Repeat, second copy", -1),
            Nippon("wire", "Wire-credited item", -2, WireLead),
            Nippon("three-days", "Three days old", -72),
            Nippon("eight-days", "Eight days old", -192),
            Nippon("aired", "Aired before", -3));
        await JsonLines.AppendAsync(new StateRootPaths(this._stateRoot).AsRun, Record("2026-12-14", "https://news.example/aired"), TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(NipponFeedId, selected.FeedId);
        Assert.Equal(["Repeat, first copy", "Wire-credited item", "Three days old"], selected.Items.Select(i => i.Title));
    }

    /// <summary>
    /// With its wire drop on, the nippon.com list takes that feed's own credit: its own bracketed credit is kept, and the
    /// Mainichi credit and a wire credit are dropped.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NipponWithWireDrop_AppliesItsOwnCreditAsync()
    {
        // Arrange
        await this.StoreAsync(
            NipponFeedId,
            Nippon("own", "Own credit", -1, "HARBORTON (Nippon) -- Ferry service resumed on"),
            Nippon("mainichi", "Mainichi credit", -2, "HARBORTON (Mainichi) -- Ferry service resumed on"),
            Nippon("wire", "Wire credit", -3, WireLead));

        // Act
        SelectedItems selected = await this.SelectAsync(
            s_start,
            v =>
            {
                v[FeedListSettings.Key(1, FeedListSettings.WireDropField)] = "true";
                v[FeedListSettings.Key(1, FeedListSettings.OwnCreditField)] = "Nippon";
            });

        // Assert
        Assert.Equal(NipponFeedId, selected.FeedId);
        Assert.Equal(["Own credit"], selected.Items.Select(i => i.Title));
    }

    /// <summary>The Mainichi list keeps its own filters while nippon.com is configured: an item over its 36 h limit is dropped.</summary>
    [Fact]
    public async Task HandleAsync_MainichiChosen_AppliesItsOwnAgeLimitAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("fresh", "Fresh", -1), Mainichi("three-days", "Three days old", -72));
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(MainichiFeedId, selected.FeedId);
        Assert.Equal(["Fresh"], selected.Items.Select(i => i.Title));
    }

    /// <summary>With the nippon.com flag off and Mainichi empty, a scheduled programme gets an empty list: 0 nippon.com items.</summary>
    [Fact]
    public async Task HandleAsync_NipponDisabledInScheduledProgramme_SendsAnEmptyListAsync()
    {
        // Arrange
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2));

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, Disabled);

        // Assert
        Assert.Empty(selected.Items);
        Assert.Null(selected.FeedId);
    }

    /// <summary>With the nippon.com flag off and Mainichi empty, a development run gets the nippon.com items.</summary>
    [Fact]
    public async Task HandleAsync_NipponDisabledInDevelopmentRun_SendsNipponItemsAsync()
    {
        // Arrange
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2));

        // Act
        SelectedItems selected = await this.SelectAsync(s_start with { ProgrammeId = DevelopmentId }, Disabled);

        // Assert
        Assert.Equal(NipponFeedId, selected.FeedId);
        Assert.Equal(["Nippon one", "Nippon two"], selected.Items.Select(i => i.Title));
    }

    /// <summary>In a scheduled programme the log line names the off flag of nippon.com and not the stop of its host, when both skip it.</summary>
    [Fact]
    public async Task HandleAsync_NipponDisabledAndStopped_LogsTheOffFlagAsync()
    {
        // Arrange
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1));
        await this.StopAsync(NipponHost, Http403);

        // Act
        await this.SelectAsync(s_start, Disabled);

        // Assert
        Assert.Equal(["Select chose no feed; mainichi-en: 0 stored, 0 usable; nippon-en: skipped, disabled."], this._logs.Messages);
    }

    /// <summary>The line on the choice is a warning when no feed is chosen, and information when one is.</summary>
    /// <param name="chosen">Whether a feed has a usable item.</param>
    /// <param name="level">The level of the line.</param>
    [Theory]
    [InlineData(false, LogLevel.Warning)]
    [InlineData(true, LogLevel.Information)]
    public async Task HandleAsync_FeedChosenOrNot_LogsTheLineAtItsLevelAsync(bool chosen, LogLevel level)
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, chosen ? [Mainichi("own-1", "Own one", -1)] : []);
        using ListLoggerProvider fromLevel = new(level);
        using ListLoggerProvider aboveLevel = new(level + 1);
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(fromLevel).AddProvider(aboveLevel));
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_now), logger: loggers.CreateLogger<SelectExecutor>());

        // Act
        await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith("Select chose ", Assert.Single(fromLevel.Messages), StringComparison.Ordinal);
        Assert.Empty(aboveLevel.Messages);
    }

    /// <summary>A choice of nippon.com after a stopped Mainichi logs one line with the chosen feed id, the counts and the skip cause.</summary>
    [Fact]
    public async Task HandleAsync_NipponChosenAfterStop_LogsOneLineAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        await this.StopAsync(MainichiHost, Http403);
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1), Nippon("n-2", "Nippon two", -2), Nippon("n-old", "Eight days old", -192));

        // Act
        await this.SelectAsync();

        // Assert
        Assert.Equal(["Select chose nippon-en; mainichi-en: skipped, stopped http_403; nippon-en: 3 stored, 2 usable."], this._logs.Messages);
    }

    /// <summary>No choice in a scheduled programme logs one line with the Mainichi counts and the off flag of nippon.com.</summary>
    [Fact]
    public async Task HandleAsync_NoFeedChosen_LogsOneLineAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("wire-1", "Wire one", -1, WireLead), Mainichi("wire-2", "Wire two (Reuters)", -2));
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1));

        // Act
        await this.SelectAsync(s_start, Disabled);

        // Assert
        Assert.Equal(["Select chose no feed; mainichi-en: 2 stored, 0 usable; nippon-en: skipped, disabled."], this._logs.Messages);
    }

    /// <summary>A choice of Mainichi logs one line with its counts; the feeds after it are not read.</summary>
    [Fact]
    public async Task HandleAsync_MainichiChosen_LogsOneLineAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1), Mainichi("wire-1", "Wire one", -2, WireLead));
        await this.StoreAsync(NipponFeedId, Nippon("n-1", "Nippon one", -1));

        // Act
        await this.SelectAsync();

        // Assert
        Assert.Equal(["Select chose mainichi-en; mainichi-en: 2 stored, 1 usable."], this._logs.Messages);
    }

    /// <summary>
    /// With the feed of Japanese headlines, its items of the allowed sections go beside the English items, newest first; an item of another
    /// section, and one with no section in its link, is left out. The log line has the counts.
    /// </summary>
    [Fact]
    [Skill("read_japanese_headlines", typeof(SelectExecutor))]
    public async Task HandleAsync_JapaneseFeed_SendsItemsOfAllowedSectionsAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        await this.StoreAsync(
            JapaneseFeedId,
            Japanese("politics", "市議会が閉会", -5),
            Japanese("society", "図書館が新装開館", -4, "040"),
            Japanese("sport", "新人選手が優勝", -3, "050"),
            Japanese("accident", "倉庫で火事", -2, "310"),
            Japanese("business", "新型車を発売", -1, "100"),
            Japanese("world", "外相が会談", -1, "030"),
            Japanese("no-section", "美術館が開館", -1) with { Url = "https://feed.example/articles/010" });

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal((MainichiFeedId, "Own one"), (selected.FeedId, Assert.Single(selected.Items).Title));
        Assert.Equal(["倉庫で火事", "新人選手が優勝", "図書館が新装開館", "市議会が閉会"], selected.FromJapanese.Select(i => i.Title));
        Assert.Equal(["Select chose mainichi-en; mainichi-en: 1 stored, 1 usable; mainichi-ja: 7 stored, 4 usable."], this._logs.Messages);
    }

    /// <summary>A repeat, an item over the feed's own 24 h age limit and an item that aired before are left out.</summary>
    [Fact]
    public async Task HandleAsync_JapaneseFeed_AppliesItsOwnFiltersAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        await this.StoreAsync(
            JapaneseFeedId,
            Japanese("repeat", "図書館が開館", -1),
            Japanese("repeat", "図書館が閉館", -1),
            Japanese("old", "美術館が開館", -25),
            Japanese("aired", "博物館が開館", -2));
        await this.AiredAsync(ScheduledId, "https://feed.example/aired", hoursAgo: 60);

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal(["図書館が開館"], selected.FromJapanese.Select(i => i.Title));
    }

    /// <summary>The items from Japanese fill the list up to 8 items, English ones included.</summary>
    /// <param name="english">The number of usable English items.</param>
    /// <param name="expected">The number of items from Japanese.</param>
    [Theory]
    [InlineData(1, 7)]
    [InlineData(6, 2)]
    [InlineData(8, 0)]
    [InlineData(9, 0)]
    public async Task HandleAsync_JapaneseFeed_FillsUpToEightItemsAsync(int english, int expected)
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, [.. Enumerable.Range(1, english).Select(n => Mainichi($"own-{n}", "Own item", -n))]);
        await this.StoreAsync(JapaneseFeedId, [.. Enumerable.Range(1, 9).Select(n => Japanese($"ja-{n}", "図書館が開館", -n))]);

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal(Enumerable.Range(1, expected).Select(n => $"https://feed.example/ja-{n}"), selected.FromJapanese.Select(i => i.ItemId));
    }

    /// <summary>
    /// A headline that shares a number, a clock time or a name of the table with an English item of the bulletin may be the same story and
    /// is left out; a short form of the name in the English title counts too.
    /// </summary>
    /// <param name="english">The title of the English item.</param>
    /// <param name="japanese">The headline.</param>
    /// <param name="kept">Whether the headline is kept.</param>
    [Theory]
    [InlineData("Library lends 340 books", "図書館が本340冊を貸し出し", false)]
    [InlineData("Library lends 340 books", "図書館が本三百四十冊を貸し出し", false)]
    [InlineData("Library lends 350 books", "図書館が本340冊を貸し出し", true)]
    [InlineData("Library to reopen in 2027", "図書館が27年に再開", false)]
    [InlineData("Library opens at 3 p.m.", "図書館が午後3時に開館", false)]
    [InlineData("Library lends 900 books", "図書館が午後3時に開館", true)]
    [InlineData("One library reopens", "図書館1館が再開", true)]
    [InlineData("Library in Kyoto reopens", "京都の図書館が再開", false)]
    [InlineData("Kyoto's old library reopens", "京都の図書館が再開", false)]
    [InlineData("Library in Osaka reopens", "京都の図書館が再開", true)]
    [InlineData("Library in Ishikawa reopens", "石川県の図書館が再開", false)]
    [InlineData("Library in Ishikawa Prefecture reopens", "石川県の図書館が再開", false)]
    [InlineData("Prefecture reopens library", "石川県の図書館が再開", true)]
    [InlineData("Library in Noto reopens", "能登半島の図書館が再開", false)]
    [InlineData("Library on Awaji reopens", "淡路島の図書館が再開", false)]
    [InlineData("Library on Senkaku reopens", "尖閣諸島の図書館が再開", false)]
    [InlineData("Library at Narita reopens", "成田空港の図書館が再開", false)]
    [InlineData("Library in Saitama reopens", "さいたま市の図書館が再開", false)]
    [InlineData("Library in Tohoku reopens", "東北地方の図書館が再開", false)]
    [InlineData("Library near Kashiwazaki-Kariwa reopens", "柏崎刈羽原発の図書館が再開", false)]
    [InlineData("Library near nuclear power plant reopens", "柏崎刈羽原発の図書館が再開", true)]
    [InlineData("Library ship nears Taiwan", "台湾海峡に図書館船", false)]
    [InlineData("Library ship in Pacific", "太平洋に図書館船", false)]
    [InlineData("Library ship in South China", "南シナ海に図書館船", false)]
    [InlineData("Library drills for Nankai quake", "南海トラフに備え図書館で訓練", false)]
    [InlineData("Library ship reaches Panama", "パナマ運河に図書館船", false)]
    [InlineData("Library in Chugoku reopens", "中国山地の図書館が再開", false)]
    [InlineData("Library bus tours Chugoku", "中国自動車道に図書館バス", false)]
    [InlineData("Library in Tokyo reopens", "首都圏の図書館が再開", false)]
    [InlineData("Library ship crosses strait", "台湾海峡に図書館船", true)]
    [InlineData("United States opens library", "米国が図書館を開館", false)]
    [InlineData("US opens library", "米国が図書館を開館", false)]
    [InlineData("U.S. opens library", "米国が図書館を開館", false)]
    [InlineData("Library opens to us all", "米国が図書館を開館", true)]
    [InlineData("States united on library", "米国が図書館を開館", true)]
    [InlineData("Library lends 999999999999999999999999999999 books", "図書館が本999999999999999999999999999999冊を貸し出し", true)]
    public async Task HandleAsync_JapaneseHeadline_IsLeftOutWhenItMayBeTheSameStoryAsync(string english, string japanese, bool kept)
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1), Mainichi("own-2", english, -2));
        await this.StoreAsync(JapaneseFeedId, Japanese("ja-1", japanese, -1));

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal(2, selected.Items.Count);
        Assert.Equal(kept ? [japanese] : Array.Empty<string>(), selected.FromJapanese.Select(i => i.Title));
    }

    /// <summary>
    /// The same story as an English item that a scheduled programme played in the last 48 h is left out, whichever news feed the item came
    /// from; an earlier airing and one of a development run do not count.
    /// </summary>
    /// <param name="programmeId">The programme that played the English item.</param>
    /// <param name="hoursAgo">The time since then.</param>
    /// <param name="nippon">Whether the item is one of nippon.com.</param>
    /// <param name="kept">Whether the headline is kept.</param>
    [Theory]
    [InlineData("2026-12-13", 47, false, false)]
    [InlineData("2026-12-13", 47, true, false)]
    [InlineData("2026-12-13", 49, false, true)]
    [InlineData("2026-12-13.1", 47, false, true)]
    public async Task HandleAsync_JapaneseHeadline_IsLeftOutWhenTheStoryAiredIn48HoursAsync(string programmeId, int hoursAgo, bool nippon, bool kept)
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1), Mainichi("aired", "Library lends 340 books", -50));
        await this.StoreAsync(NipponFeedId, Nippon("aired", "Library lends 340 books", -50));
        await this.StoreAsync(JapaneseFeedId, Japanese("ja-1", "図書館が本340冊を貸し出し", -1));
        await this.AiredAsync(programmeId, nippon ? "https://news.example/aired" : "https://feed.example/aired", hoursAgo);

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal(["Own one"], selected.Items.Select(i => i.Title));
        Assert.Equal(kept ? 1 : 0, selected.FromJapanese.Count);
    }

    /// <summary>
    /// The feed of Japanese headlines is no link of the fallback chain: with no usable item of the first news feed its items go neither
    /// alone nor beside those of nippon.com, and it is not read.
    /// </summary>
    /// <param name="nipponItems">The number of nippon.com items.</param>
    /// <param name="log">The log line.</param>
    [Theory]
    [InlineData(0, "Select chose no feed; mainichi-en: 0 stored, 0 usable; nippon-en: 0 stored, 0 usable.")]
    [InlineData(1, "Select chose nippon-en; mainichi-en: 0 stored, 0 usable; nippon-en: 1 stored, 1 usable.")]
    public async Task HandleAsync_NoMainichiItem_SendsNoItemFromJapaneseAsync(int nipponItems, string log)
    {
        // Arrange
        await this.StoreAsync(NipponFeedId, [.. Enumerable.Range(0, nipponItems).Select(n => Nippon($"n-{n}", "Nippon item", -1))]);
        await this.StoreAsync(JapaneseFeedId, Japanese("ja-1", "図書館が開館", -1));

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal(nipponItems, selected.Items.Count);
        Assert.Empty(selected.FromJapanese);
        Assert.Equal([log], this._logs.Messages);
    }

    /// <summary>Without the feed in the list its stored items are not read, and the log line is the one for the English items.</summary>
    [Fact]
    public async Task HandleAsync_NoJapaneseFeedConfigured_SendsNoItemFromJapaneseAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        await this.StoreAsync(JapaneseFeedId, Japanese("ja-1", "図書館が開館", -1));

        // Act
        SelectedItems selected = await this.SelectAsync();

        // Assert
        Assert.Equal(["Own one"], selected.Items.Select(i => i.Title));
        Assert.Empty(selected.FromJapanese);
        Assert.Equal(["Select chose mainichi-en; mainichi-en: 1 stored, 1 usable."], this._logs.Messages);
    }

    /// <summary>A store of the Japanese feed that cannot be opened costs its own items only.</summary>
    [Fact]
    public async Task HandleAsync_JapaneseStoreCannotBeOpened_KeepsTheEnglishItemsAsync()
    {
        // Arrange
        await this.StoreAsync(MainichiFeedId, Mainichi("own-1", "Own one", -1));
        Directory.CreateDirectory(new StateRootPaths(this._stateRoot).Items(JapaneseFeedId));

        // Act
        SelectedItems selected = await this.SelectAsync(s_start, WithJapaneseFeed);

        // Assert
        Assert.Equal((MainichiFeedId, 1), (selected.FeedId, selected.Items.Count));
        Assert.Empty(selected.FromJapanese);
    }

    private static void WithJapaneseFeed(Dictionary<string, string?> values) => DirectorTestHost.AddJapaneseFeed(values, 3);

    private static void Disabled(Dictionary<string, string?> values) => values[FeedListSettings.Key(1, FeedListSettings.EnabledField)] = "false";

    private static FeedItem Mainichi(string key, string title, int publishedHours, string lead = "An invented lead.") =>
        new("https://feed.example/" + key, MainichiFeedId, "The Mainichi", title, lead, s_now.AddHours(publishedHours), s_now.AddMinutes(-30), "https://feed.example/" + key);

    private static FeedItem Nippon(string key, string title, int publishedHours, string lead = "") =>
        new("https://news.example/" + key, NipponFeedId, "nippon.com", title, lead, s_now.AddHours(publishedHours), s_now.AddMinutes(-30), "https://news.example/" + key);

    private static FeedItem Japanese(string key, string title, int publishedHours, string section = Politics) =>
        new("https://feed.example/" + key, JapaneseFeedId, "The Mainichi", title, string.Empty, s_now.AddHours(publishedHours), s_now.AddMinutes(-30), $"https://feed.example/articles/20261215/k00/00m/{section}/000001000c");

    private static AsRunEntry Record(string programmeId, string itemId) =>
        new(programmeId, 3, AsRunEvent.Ended, EntryKind.NewsItem, [itemId], s_now.AddDays(-1), s_now.AddDays(-1), AsRunOutcome.Played, null);

    private Task StoreAsync(string feedId, params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(feedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);

    private Task AiredAsync(string programmeId, string itemId, int hoursAgo) =>
        JsonLines.AppendAsync(
            new StateRootPaths(this._stateRoot).AsRun,
            Record(programmeId, itemId) with { At = s_now.AddHours(-hoursAgo) },
            TestContext.Current.CancellationToken);

    private Task StopAsync(string host, string stopReason) =>
        new FetchStateStore(new StateRootPaths(this._stateRoot)).WriteAsync(
            new FetchState(
                host,
                StopReason: stopReason,
                NextFetchAt: s_now,
                CurrentInterval: 10800,
                FeedFloor: 0,
                RequestDay: new DateOnly(2026, 12, 15),
                RequestCount: 1,
                Robots: null,
                Validators: new Dictionary<string, FeedValidators>(StringComparer.Ordinal)),
            TestContext.Current.CancellationToken);

    private Task<SelectedItems> SelectAsync() => this.SelectAsync(s_start, null);

    private async Task<SelectedItems> SelectAsync(PrepareProgramme message, Action<Dictionary<string, string?>>? change)
    {
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_now), change, loggers.CreateLogger<SelectExecutor>());
        return await select.HandleAsync(message, new FakeWorkflowContext(), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
