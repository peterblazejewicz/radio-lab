// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for <c>Select</c>: order, the 8-item cap, the empty list and the catch-all.</summary>
public sealed class SelectExecutorTests : IDisposable
{
    private const string FeedId = "mainichi-en";
    private static readonly DateTimeOffset s_fetched = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);
    private static readonly PrepareProgramme s_start = new("2026-12-15", new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), SpeechReady: true);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-select-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Items are ordered newest first by <c>published_at</c>, else <c>fetched_at</c>, then by feed order.</summary>
    [Fact]
    public async Task HandleAsync_StoredItems_OrdersNewestFirstThenFeedOrderAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(
            FeedId,
            [
                Item("a", s_fetched.AddHours(-3)),
                Item("b", null),
                Item("c", s_fetched.AddHours(-1)),
                Item("d", s_fetched.AddHours(-3)),
            ],
            TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["b", "c", "a", "d"], selected.Items.Select(i => i.ItemId[^1..]));
    }

    /// <summary>At most 8 items are sent.</summary>
    [Fact]
    public async Task HandleAsync_TwelveItems_SendsEightAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(FeedId, [.. Enumerable.Range(0, 12).Select(i => Item(i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), s_fetched.AddMinutes(-i)))], TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(8, selected.Items.Count);
    }

    /// <summary>An empty store sends an empty list, and the programme window is written to the shared scope <c>programme</c>.</summary>
    [Fact]
    public async Task HandleAsync_EmptyStore_SendsAnEmptyListAndWritesTheWindowAsync()
    {
        // Arrange
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new();

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
        Assert.Equal(s_start, context.State<PrepareProgramme>("window", "programme"));
    }

    /// <summary>An exception while reading the store sends an empty list.</summary>
    [Fact]
    public async Task HandleAsync_StoreUnreadable_SendsAnEmptyListAsync()
    {
        // Arrange
        string items = Path.Combine(this._stateRoot, "source", FeedId, "items.json");
        Directory.CreateDirectory(Path.GetDirectoryName(items)!);
        await File.WriteAllTextAsync(items, "{ not json", TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
    }

    /// <summary>A failed window write sends an empty list.</summary>
    [Fact]
    public async Task HandleAsync_StateWriteFails_SendsAnEmptyListAsync()
    {
        // Arrange
        ItemStore store = new(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_fetched), NullLogger<ItemStore>.Instance);
        await store.MergeAsync(FeedId, [Item("a", s_fetched.AddHours(-1))], TestContext.Current.CancellationToken);
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new() { WriteFailure = new InvalidOperationException("state store failed") };

        // Act
        SelectedItems selected = await select.HandleAsync(s_start, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(selected.Items);
    }

    /// <summary>A window write that fails because the run token is cancelled propagates.</summary>
    [Fact]
    public async Task HandleAsync_StateWriteCancelledByRunToken_ThrowsAsync()
    {
        // Arrange
        SelectExecutor select = TestSelect.Create(this._stateRoot, new FakeTimeProvider(s_fetched));
        FakeWorkflowContext context = new() { WriteFailure = new OperationCanceledException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<SelectedItems> run = select.HandleAsync(s_start, context, runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    private static FeedItem Item(string key, DateTimeOffset? published) =>
        new("https://feed.example/" + key, FeedId, "The Mainichi", "Title " + key, "A lead.", published, s_fetched, "https://feed.example/" + key);
}
