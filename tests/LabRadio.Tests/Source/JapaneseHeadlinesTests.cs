// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Source;

/// <summary>
/// Tests for the read of the Japanese headlines: the allowed sections, and nothing else, decide which are passed on, and one that a check
/// dropped then gets no place among the stories.
/// </summary>
public sealed class JapaneseHeadlinesTests : IDisposable
{
    private const string FeedId = "harbor-ja";
    private const string AllowedLink = "https://feed.example/articles/20261215/k00/00m/010/000001000c";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-japanese-headlines-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A headline is passed on when its link has the code of an allowed section, and left out with another code or with none.</summary>
    /// <param name="url">The link.</param>
    /// <param name="passedOn">Whether the headline is passed on.</param>
    [Theory]
    [InlineData(AllowedLink, true)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/040/000001000c", true)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/050/000001000c", true)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/310/000001000c", true)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/030/000001000c", false)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/100/000001000c", false)]
    [InlineData("https://feed.example/articles/20261215/k00/00m/0100/000001000c", false)]
    [InlineData("https://feed.example/articles/010", false)]
    [InlineData("https://feed.example/articles/20261215/010/000001000c", false)]
    public async Task ReadAsync_Link_DecidesByItsSectionAsync(string url, bool passedOn)
    {
        // Arrange
        await this.StoreAsync(Item("a", url));

        // Act
        (int stored, IReadOnlyList<FeedItem> headlines) = await this.ReadAsync();

        // Assert
        Assert.Equal((1, passedOn ? 1 : 0), (stored, headlines.Count));
    }

    /// <summary>
    /// The headlines are passed on unchanged and in store order, with the number of stored ones. An old one and one that is stored twice
    /// are passed on too: these are not sorted out here.
    /// </summary>
    [Fact]
    [Skill("read_japanese_headlines", typeof(JapaneseHeadlines))]
    public async Task ReadAsync_StoredHeadlines_PassesOnTheAllowedOnesUnchangedAsync()
    {
        // Arrange
        FeedItem old = Item("old", AllowedLink) with { PublishedAt = s_now.AddDays(-30) };
        FeedItem first = Item("a", AllowedLink);
        FeedItem again = first with { Title = "図書館が閉館" };
        await this.StoreAsync(old, first, Item("other", "https://feed.example/articles/010"), again);

        // Act
        (int stored, IReadOnlyList<FeedItem> headlines) = await this.ReadAsync();

        // Assert
        Assert.Equal(4, stored);
        Assert.Equal([old, first, again], headlines);
    }

    /// <summary>
    /// A headline whose text a check dropped is passed on, and the choice of the stories leaves it out. One that passed the check and was lost
    /// after it, and one that was lost before its check, gets its place again.
    /// </summary>
    /// <param name="verdict">The verdict of the check; null when no check has seen the headline.</param>
    /// <param name="hasPlace">Whether the headline gets a place.</param>
    [Theory]
    [InlineData(GateVerdict.Drop, false)]
    [InlineData(GateVerdict.Pass, true)]
    [InlineData(null, true)]
    public async Task ReadAsync_HeadlineOfAnEarlierRun_HasNoPlaceOnlyWhenACheckDroppedItAsync(GateVerdict? verdict, bool hasPlace)
    {
        // Arrange
        await this.StoreAsync(Item("a", AllowedLink));
        if (verdict is { } given)
        {
            await TestSelect.CheckedAsync(this._stateRoot, "2026-12-14", "a", given);
        }

        FakeTimeProvider clock = new(s_now);
        StoryChoice choice = TestSelect.CreateChoice(this._stateRoot, clock, TestSettings.FeedList(TestSettings.Configuration(this._stateRoot), clock));

        // Act
        (_, IReadOnlyList<FeedItem> headlines) = await this.ReadAsync();
        (SelectedItems selected, int usable) = await choice.FillUpAsync(new SelectedItems([], "mainichi-en"), headlines, development: false, s_now, TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(headlines);
        Assert.Equal(hasPlace ? ["a"] : Array.Empty<string>(), selected.FromJapanese.Select(i => i.ItemId));
        Assert.Equal(hasPlace ? 1 : 0, usable);
    }

    /// <summary>A feed without a store has no headlines.</summary>
    [Fact]
    public async Task ReadAsync_NoStore_GivesNoHeadlinesAsync()
    {
        // Arrange & Act
        (int stored, IReadOnlyList<FeedItem> headlines) = await this.ReadAsync();

        // Assert
        Assert.Equal(0, stored);
        Assert.Empty(headlines);
    }

    private static FeedItem Item(string id, string url) =>
        new(id, FeedId, "Harbor Daily", "図書館が開館", string.Empty, s_now.AddHours(-1), s_now, url);

    private Task<(int Stored, IReadOnlyList<FeedItem> Headlines)> ReadAsync() =>
        new JapaneseHeadlines(TestSettings.CreateItemStore(this._stateRoot, new FakeTimeProvider(s_now), NullLogger<ItemStore>.Instance), TestGate.Data)
            .ReadAsync(FeedId, TestContext.Current.CancellationToken);

    private Task StoreAsync(params FeedItem[] items) =>
        AtomicFile.WriteJsonAsync(new StateRootPaths(this._stateRoot).Items(FeedId), new ItemStore.StoreFile(items), TestContext.Current.CancellationToken);
}
