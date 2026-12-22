// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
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

    private static void Disabled(Dictionary<string, string?> values) => values[FeedListSettings.Key(1, FeedListSettings.EnabledField)] = "false";

    private static FeedItem Mainichi(string key, string title, int publishedHours, string lead = "An invented lead.") =>
        new("https://feed.example/" + key, MainichiFeedId, "The Mainichi", title, lead, s_now.AddHours(publishedHours), s_now.AddMinutes(-30), "https://feed.example/" + key);

    private static FeedItem Nippon(string key, string title, int publishedHours, string lead = "") =>
        new("https://news.example/" + key, NipponFeedId, "nippon.com", title, lead, s_now.AddHours(publishedHours), s_now.AddMinutes(-30), "https://news.example/" + key);

    private static AsRunEntry Record(string programmeId, string itemId) =>
        new(programmeId, 3, AsRunEvent.Ended, EntryKind.NewsItem, [itemId], s_now.AddDays(-1), s_now.AddDays(-1), AsRunOutcome.Played, null);

    private Task StoreAsync(string feedId, params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(feedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);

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
        FakeTimeProvider time = new(s_now);
        StateRootPaths paths = new(this._stateRoot);
        using ILoggerFactory loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        SelectExecutor select = new(
            "select",
            TestSettings.CreateItemStore(this._stateRoot, time, NullLogger<ItemStore>.Instance),
            GateData.LoadWireCredits(),
            new AsRunReader(paths, NullLogger<AsRunReader>.Instance),
            new FetchStateStore(paths),
            TestSettings.FeedList(TestSettings.Configuration(this._stateRoot, change: change), time),
            time,
            loggers.CreateLogger<SelectExecutor>());
        return await select.HandleAsync(message, new FakeWorkflowContext(), TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
