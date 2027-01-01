// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>Tests for the gate drop rates over the gate result log: the 7-day window per feed and rule, one row per item, skipped lines counted.</summary>
public sealed class GateDropRatesTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-gate-drops-").FullName;

    /// <summary>
    /// Rows over 9 days count only the last 7 per feed and rule: a row exactly 7 days old and a row at now are in, older rows are out.
    /// </summary>
    [Fact]
    public async Task Read_RowsOverNineDays_CountsTheLastSevenDaysPerFeedAndRuleAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("a1", "feed-a", GateRule.Number, s_now - TimeSpan.FromDays(8)),
            Row("a2", "feed-a", GateRule.Name, s_now - TimeSpan.FromDays(7)),
            Row("a3", "feed-a", null, s_now - TimeSpan.FromDays(3)),
            Row("a4", "feed-a", GateRule.Overlap, s_now - TimeSpan.FromDays(1)),
            Row("a5", "feed-a", GateRule.Empty, s_now),
            Row("b1", "feed-b", GateRule.Number, s_now - TimeSpan.FromDays(9)),
            Row("b2", "feed-b", null, s_now - TimeSpan.FromDays(2)));

        // Act
        GateDrops drops = this.Create().Read();

        // Assert
        Assert.Equal(
            """{"window_days":7,"unparsable_lines":0,"feeds":[{"feed_id":"feed-a","items_checked":4,"drops":{"number":0,"name":1,"overlap":1,"empty":1,"japanese_text":0,"institution":0}},{"feed_id":"feed-b","items_checked":1,"drops":{"number":0,"name":0,"overlap":0,"empty":0,"japanese_text":0,"institution":0}}]}""",
            JsonSerializer.Serialize(drops, RecordJson.Options));
    }

    /// <summary>The drops of a translated headline are counted under their own rules.</summary>
    [Fact]
    public async Task Read_TranslationRules_AreCountedAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("a1", "feed-a", GateRule.JapaneseText, s_now),
            Row("a2", "feed-a", GateRule.Institution, s_now),
            Row("a3", "feed-a", GateRule.Institution, s_now));

        // Act
        GateDrops drops = this.Create().Read();

        // Assert
        Assert.Equal(
            """{"window_days":7,"unparsable_lines":0,"feeds":[{"feed_id":"feed-a","items_checked":3,"drops":{"number":0,"name":0,"overlap":0,"empty":0,"japanese_text":1,"institution":2}}]}""",
            JsonSerializer.Serialize(drops, RecordJson.Options));
    }

    /// <summary>A repeat row of one programme and item counts once, as its last row.</summary>
    [Fact]
    public async Task Read_RepeatRow_CountsOnceAsTheLastRowAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("a1", "feed-a", GateRule.Number, s_now - TimeSpan.FromHours(3)),
            Row("a1", "feed-a", null, s_now - TimeSpan.FromHours(2)));

        // Act
        GateDrops drops = this.Create().Read();

        // Assert
        Assert.Equal(
            """{"window_days":7,"unparsable_lines":0,"feeds":[{"feed_id":"feed-a","items_checked":1,"drops":{"number":0,"name":0,"overlap":0,"empty":0,"japanese_text":0,"institution":0}}]}""",
            JsonSerializer.Serialize(drops, RecordJson.Options));
    }

    /// <summary>A line that does not parse is skipped and counted.</summary>
    [Fact]
    public async Task Read_UnparsableLine_IsSkippedAndCountedAsync()
    {
        // Arrange
        await this.AppendAsync(Row("a1", "feed-a", GateRule.Name, s_now - TimeSpan.FromHours(1)));
        await File.AppendAllTextAsync(new StateRootPaths(this._stateRoot).GateResults, "{not json\n", TestContext.Current.CancellationToken);

        // Act
        GateDrops drops = this.Create().Read();

        // Assert
        Assert.Equal(
            """{"window_days":7,"unparsable_lines":1,"feeds":[{"feed_id":"feed-a","items_checked":1,"drops":{"number":0,"name":1,"overlap":0,"empty":0,"japanese_text":0,"institution":0}}]}""",
            JsonSerializer.Serialize(drops, RecordJson.Options));
    }

    /// <summary>A row one second after now is out of the window; a row at now is in.</summary>
    [Fact]
    public async Task Read_RowAfterNow_IsLeftOutAsync()
    {
        // Arrange
        await this.AppendAsync(
            Row("a1", "feed-a", GateRule.Name, s_now),
            Row("a2", "feed-a", GateRule.Number, s_now + TimeSpan.FromSeconds(1)));

        // Act
        GateDrops drops = this.Create().Read();

        // Assert
        Assert.Equal(
            """{"window_days":7,"unparsable_lines":0,"feeds":[{"feed_id":"feed-a","items_checked":1,"drops":{"number":0,"name":1,"overlap":0,"empty":0,"japanese_text":0,"institution":0}}]}""",
            JsonSerializer.Serialize(drops, RecordJson.Options));
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    private static GateResult Row(string itemId, string feedId, GateRule? rule, DateTimeOffset at) =>
        new(itemId, rule is null ? GateVerdict.Pass : GateVerdict.Drop, rule, null, 0, "2026-12-15", feedId, at);

    private async Task AppendAsync(params GateResult[] rows)
    {
        foreach (GateResult row in rows)
        {
            await JsonLines.AppendAsync(new StateRootPaths(this._stateRoot).GateResults, row, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private GateDropRates Create() =>
        new(new GateResultIndex(new StateRootPaths(this._stateRoot), new FakeTimeProvider(s_now), NullLogger<GateResultIndex>.Instance));
}
