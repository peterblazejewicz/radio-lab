// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for the running-order store: a unit that has no kind makes the file unreadable.</summary>
public sealed class RunningOrderStoreTests : IDisposable
{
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

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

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
