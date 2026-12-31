// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the running-order store: a unit that has no kind makes the file unreadable, and the fill order of a block, a file of its own,
/// grows by whole units with indexes that no running order has.
/// </summary>
public sealed class RunningOrderStoreTests : IDisposable
{
    private static readonly Block s_block = new(PlayoutRig.ProgrammeId, new DateOnly(2026, 12, 15), PlayoutRig.StartAt, PlayoutRig.StartAt.AddHours(2), News: true, Pairs: true, [], Repeats: null, Last: false);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-orders-").FullName;

    private RunningOrderStore Store => new(new StateRootPaths(this._stateRoot));

    /// <summary>
    /// A link never decides the kind of a unit, so a unit of only a link has none; a <c>programme</c> entry that decides a unit gives
    /// none either, also behind a link.
    /// </summary>
    [Theory]
    [InlineData(new[] { EntryKind.Link })]
    [InlineData(new[] { EntryKind.Programme })]
    [InlineData(new[] { EntryKind.Link, EntryKind.Programme })]
    [InlineData(new[] { EntryKind.Programme, EntryKind.NewsItem })]
    public async Task ReadAsync_UnitWithoutAKind_ThrowsJsonExceptionAsync(EntryKind[] unit)
    {
        // Arrange
        RunningOrder order = Order(unit);
        await this.Store.WriteAsync(order, TestContext.Current.CancellationToken);

        // Act
        Task<RunningOrder?> Read() => this.Store.ReadAsync(order.ProgrammeId, TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<JsonException>(Read);
    }

    /// <summary>The link that leads into a unit does not count: the entry after it gives the unit its kind.</summary>
    [Fact]
    public async Task ReadAsync_UnitLedByALink_ReturnsTheRunningOrderAsync()
    {
        // Arrange
        RunningOrder order = Order([EntryKind.Link, EntryKind.Episode]);
        await this.Store.WriteAsync(order, TestContext.Current.CancellationToken);

        // Act
        RunningOrder? read = await this.Store.ReadAsync(order.ProgrammeId, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(order.Entries.Select(e => e.Kind), read!.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// The first unit of fill makes the fill order, with the times of the block; each unit gets the next indexes and the next unit number,
    /// also after a restart, and the running order of the block stays as it is.
    /// </summary>
    [Fact]
    public async Task AddFillAsync_OneUnitAfterTheOther_NumbersThemFromTheBaseAsync()
    {
        // Arrange
        RunningOrder planned = Order([EntryKind.Episode]);
        await this.Store.WriteAsync(planned, TestContext.Current.CancellationToken);

        // Act
        RunningOrder first = await this.Store.AddFillAsync(s_block, [[Fill(EntryKind.Link), Fill(EntryKind.Episode)]], TestContext.Current.CancellationToken);
        RunningOrder second = await this.Store.AddFillAsync(s_block, [[Fill(EntryKind.Ident)], [Fill(EntryKind.PairJapanese), Fill(EntryKind.PairEnglish)]], TestContext.Current.CancellationToken);

        // Assert
        RunningOrder? read = await this.Store.ReadFillAsync(s_block.Id, TestContext.Current.CancellationToken);
        Assert.Equal([(100000, 100000, EntryKind.Link), (100001, 100000, EntryKind.Episode)], first.Entries.Select(e => (e.Index, e.Unit, e.Kind)));
        Assert.Equal(
            [(100000, 100000, EntryKind.Link), (100001, 100000, EntryKind.Episode), (100002, 100001, EntryKind.Ident), (100003, 100002, EntryKind.PairJapanese), (100004, 100002, EntryKind.PairEnglish)],
            second.Entries.Select(e => (e.Index, e.Unit, e.Kind)));
        Assert.Equivalent(second, read, strict: true);
        Assert.Equal((s_block.Id, s_block.PlannedStart, s_block.End), (read!.ProgrammeId, read.StartAt, read.HardOutAt));
        Assert.Equivalent(planned, await this.Store.ReadAsync(s_block.Id, TestContext.Current.CancellationToken), strict: true);
    }

    /// <summary>A block without fill has no fill order.</summary>
    [Fact]
    public async Task ReadFillAsync_NoFill_ReturnsNullAsync()
    {
        // Arrange
        await this.Store.WriteAsync(Order([EntryKind.Episode]), TestContext.Current.CancellationToken);

        // Act
        RunningOrder? read = await this.Store.ReadFillAsync(s_block.Id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(read);
        Assert.Empty(this.Store.FillIds());
    }

    /// <summary>A fill order is never listed as a block with a running order, with one beside it or without; it has a list of its own.</summary>
    [Fact]
    public async Task ProgrammeIds_FillOrders_AreNotListedAsync()
    {
        // Arrange
        Block failed = s_block with { Id = "2026-12-15T0900" };
        await this.Store.WriteAsync(Order([EntryKind.Episode]), TestContext.Current.CancellationToken);
        await this.Store.AddFillAsync(failed, [[Fill(EntryKind.Episode)]], TestContext.Current.CancellationToken);
        await this.Store.AddFillAsync(s_block, [[Fill(EntryKind.Episode)]], TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<string> written = this.Store.ProgrammeIds();
        IReadOnlyList<string> filled = this.Store.FillIds();

        // Assert
        Assert.Equal(["2026-12-15T0700"], written);
        Assert.Equal(["2026-12-15T0700", "2026-12-15T0900"], filled);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An entry as the choice of fill gives it, numbered from 0 in its piece.</summary>
    private static RunningOrderEntry Fill(EntryKind kind) => PlayoutRig.Entry(0, 0, kind, 3, 0.5) with { Fill = true };

    /// <summary>The ident, one unit of the given entry kinds and the sign-off.</summary>
    private static RunningOrder Order(EntryKind[] unit)
    {
        (int Unit, EntryKind Kind)[] shape = [(0, EntryKind.Ident), .. unit.Select(kind => (1, kind)), (2, EntryKind.SignOff)];
        return new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromHours(1),
            [.. shape.Select((s, i) => PlayoutRig.Entry(i, s.Unit, s.Kind, 3, i == shape.Length - 1 ? 0 : 0.5))]);
    }
}
