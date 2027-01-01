// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Gate;

/// <summary>
/// Tests for what the director keeps of the gate result log: the last row of each programme and item of the last 7 days, and the items
/// whose last row in any programme is a drop, whatever their age.
/// </summary>
public sealed class GateResultIndexTests : IDisposable
{
    private const string FeedId = "feed-a";
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-gate-index-").FullName;
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly StateRootPaths _paths;
    private readonly GateResultLog _log;
    private readonly GateResultIndex _index;

    /// <summary>Initializes a new instance of the <see cref="GateResultIndexTests"/> class.</summary>
    public GateResultIndexTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        this._log = new GateResultLog(this._paths);
        this._index = new GateResultIndex(this._paths, this._time, NullLogger<GateResultIndex>.Instance);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A repeated row of one programme and item replaces the one before; the same item of another programme has its own.</summary>
    [Fact]
    public async Task Recent_RepeatedItem_KeepsTheLastRowAsync()
    {
        // Arrange
        GateResult first = new("item-1", GateVerdict.Drop, GateRule.Overlap, "a b c d e f g h", 8, "2026-12-15.1", FeedId, s_now.AddMinutes(-10));
        GateResult other = new("item-2", GateVerdict.Pass, null, null, 3, "2026-12-15.1", FeedId, s_now.AddMinutes(-10));
        GateResult again = first with { Verdict = GateVerdict.Pass, Rule = null, Token = null, OverlapScore = 2, At = s_now.AddMinutes(-5) };
        GateResult otherProgramme = first with { ProgrammeId = "2026-12-15" };
        await this.AppendAsync(first, other, again, otherProgramme);

        // Act
        IReadOnlyList<GateResult> rows = this._index.Recent().Rows;

        // Assert
        Assert.Equal(3, rows.Count);
        Assert.Contains(again, rows);
        Assert.Contains(other, rows);
        Assert.Contains(otherProgramme, rows);
        Assert.DoesNotContain(first, rows);
    }

    /// <summary>
    /// The window goes with the clock: a row is given from its own time until 7 days after it, both included, also when it was read
    /// before its time.
    /// </summary>
    /// <param name="minutesAfterTheRow">The minutes from the time of the row to the question.</param>
    /// <param name="given">Whether the row is given.</param>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(7 * 24 * 60, true)]
    [InlineData((7 * 24 * 60) + 1, false)]
    public async Task Recent_ClockGoesOn_GivesTheRowForSevenDaysAsync(int minutesAfterTheRow, bool given)
    {
        // Arrange
        await this.AppendAsync(Row("item-1", GateVerdict.Drop, "2026-12-15", s_now.AddMinutes(1)));
        int before = this._index.Recent().Rows.Count;

        // Act
        this._time.Advance(TimeSpan.FromMinutes(minutesAfterTheRow + 1));
        int after = this._index.Recent().Rows.Count;

        // Assert
        Assert.Equal((0, given ? 1 : 0), (before, after));
    }

    /// <summary>When the last row of a programme and item is older than 7 days, an earlier row with a later time does not stand for it.</summary>
    [Fact]
    public async Task Recent_LastRowIsOld_GivesNoEarlierRowAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("item-1", GateVerdict.Drop, "2026-12-15", s_now.AddDays(-1)),
            Row("item-1", GateVerdict.Pass, "2026-12-15", s_now.AddDays(-8)));

        // Act
        IReadOnlyList<GateResult> rows = this._index.Recent().Rows;

        // Assert
        Assert.Empty(rows);
    }

    /// <summary>
    /// A dropped item is one whose last row in any programme is a drop, development runs included and however old; a later pass in the
    /// same programme takes the drop back, one in another programme does not.
    /// </summary>
    [Fact]
    public async Task DroppedItemIds_MixedRows_HoldsTheItemsWithADropThatStandsAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("old-drop", GateVerdict.Drop, "2025-12-14", s_now.AddDays(-366)),
            Row("taken-back", GateVerdict.Drop, "2026-12-14", s_now.AddDays(-1)),
            Row("taken-back", GateVerdict.Pass, "2026-12-14", s_now.AddDays(-1)),
            Row("passed-elsewhere", GateVerdict.Drop, "2026-12-14", s_now.AddDays(-1)),
            Row("passed-elsewhere", GateVerdict.Pass, "2026-12-15", s_now),
            Row("development-drop", GateVerdict.Drop, "2026-12-15.1", s_now),
            Row("passed", GateVerdict.Pass, "2026-12-15", s_now),
            Row("dropped-again", GateVerdict.Pass, "2026-12-15", s_now),
            Row("dropped-again", GateVerdict.Drop, "2026-12-15", s_now));

        // Act
        IReadOnlySet<string> dropped = this._index.DroppedItemIds();

        // Assert
        Assert.Equal(["development-drop", "dropped-again", "old-drop", "passed-elsewhere"], dropped.Order(StringComparer.Ordinal));
    }

    /// <summary>Each question sees the rows that were written before it, and only the first one reads the whole log.</summary>
    [Fact]
    public async Task Recent_RowsWrittenBetweenQuestions_AreSeenWithOneCompleteReadAsync()
    {
        // Arrange
        await this.AppendAsync(Row("item-1", GateVerdict.Drop, "2026-12-15", s_now));
        int first = this._index.Recent().Rows.Count;

        // Act
        await this.AppendAsync(Row("item-2", GateVerdict.Drop, "2026-12-15", s_now));
        int second = this._index.Recent().Rows.Count;
        await this.AppendAsync(Row("item-3", GateVerdict.Drop, "2026-12-15", s_now));
        IReadOnlySet<string> dropped = this._index.DroppedItemIds();

        // Assert
        Assert.Equal((1, 2, 3), (first, second, dropped.Count));
        Assert.Equal(1, this._index.CompleteReads);
    }

    /// <summary>A log that got shorter is read again: the rows, the dropped items and the skipped lines of before are gone.</summary>
    [Fact]
    public async Task Recent_LogGotShorter_StartsAgainAsync()
    {
        // Arrange
        await this.AppendAsync(Row("item-1", GateVerdict.Drop, "2026-12-15", s_now), Row("item-2", GateVerdict.Drop, "2026-12-15", s_now));
        await File.AppendAllTextAsync(this._paths.GateResults, "not json\n", TestContext.Current.CancellationToken);
        (IReadOnlyList<GateResult> rows, int skipped) = this._index.Recent();

        // Act
        File.Delete(this._paths.GateResults);
        await this.AppendAsync(Row("item-3", GateVerdict.Drop, "2026-12-15", s_now));
        (IReadOnlyList<GateResult> rowsAfter, int skippedAfter) = this._index.Recent();

        // Assert
        Assert.Equal((2, 1), (rows.Count, skipped));
        Assert.Equal(("item-3", 0), (Assert.Single(rowsAfter).ItemId, skippedAfter));
        Assert.Equal(["item-3"], this._index.DroppedItemIds());
    }

    /// <summary>Questions of several threads at once each get every row, from one read of the log.</summary>
    [Fact]
    public async Task Recent_AskedByManyThreadsAtOnce_GivesEveryRowFromOneReadAsync()
    {
        // Arrange
        await JsonLines.WriteAllAsync(this._paths.GateResults, Enumerable.Range(0, 2_000).Select(i => Row("item-" + i, GateVerdict.Drop, "2026-12-15", s_now)), TestContext.Current.CancellationToken);
        int[] counts = new int[16];

        // Act
        Parallel.For(0, counts.Length, new ParallelOptions { MaxDegreeOfParallelism = counts.Length }, i => counts[i] = i % 2 == 0 ? this._index.Recent().Rows.Count : this._index.DroppedItemIds().Count);

        // Assert
        Assert.All(counts, count => Assert.Equal(2_000, count));
        Assert.Equal(1, this._index.CompleteReads);
    }

    private static GateResult Row(string itemId, GateVerdict verdict, string programmeId, DateTimeOffset at) =>
        new(itemId, verdict, verdict == GateVerdict.Drop ? GateRule.Name : null, null, 0, programmeId, FeedId, at);

    private async Task AppendAsync(params GateResult[] rows)
    {
        foreach (GateResult row in rows)
        {
            await this._log.AppendAsync(row, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }
}
