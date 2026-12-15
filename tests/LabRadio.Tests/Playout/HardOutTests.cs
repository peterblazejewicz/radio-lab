// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// K5 at M1 (SC-002): on time, 5 minutes late and 30 minutes late, 0 entries end after <c>hard_out_at</c> and the programme has
/// either one as-run record per entry or one programme-level record; with the ident played and every content unit skipped, one
/// record per entry, the sign-off skipped too. The standard running order with a hard out 5 min 45 s after its start; lead-in
/// 0.7 s, margin 5 s, gaps 0.5 s, idle-gap limit 2 s.
/// </summary>
public sealed class HardOutTests
{
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromSeconds((5 * 60) + 45);

    /// <summary>Case 1, on time: every entry plays, none ends after the hard out, one record per entry.</summary>
    [Fact]
    public async Task AirAsync_OnTime_EndsNoEntryAfterHardOutAndRecordsEachEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>
    /// Case 2, 5 minutes late: the third item, which would end 46.4 s after air start, is skipped <c>hard_out</c> (45 s left); the
    /// sign-off still fits and plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_FiveMinutesLate_EndsNoEntryAfterHardOutAndRecordsEachEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Played],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        Assert.Equal(AsRunReason.HardOut, rig.Records().Single(r => r.EntryIndex == 5).Reason);
    }

    /// <summary>
    /// Case 2 in the worst case: every entry plays to its full limit (lead-in when due + seconds + margin). The ident ends at 9.4 s,
    /// the first news unit at 39.9 s; the second item (55.9 s), the third item and the sign-off (48.4 s) do not fit in 45 s and are
    /// skipped <c>hard_out</c>; no entry ends after the hard out.
    /// </summary>
    [Fact]
    public async Task AirAsync_FiveMinutesLatePlaysAtLimit_EndsNoEntryAfterHardOutAndRecordsEachEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script([ScriptedResult.Played, .. Enumerable.Repeat(ScriptedResult.PlayedAtLimit, 7)]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(s_hardOut - TimeSpan.FromMilliseconds(45000 - 39900), rig.Scripted.Plays[^1].EndedAt);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Skipped],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        Assert.All(rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped), r => Assert.Equal(AsRunReason.HardOut, r.Reason));
    }

    /// <summary>Case 3, 30 minutes late: the running order is found after its hard out; one programme-level record, nothing plays.</summary>
    [Fact]
    public async Task AirAsync_ThirtyMinutesLate_EndsNoEntryAfterHardOutAndRecordsProgrammeOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(30));
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut), (record.Kind, record.Outcome, record.Reason));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// Case 4: the ident played (an earlier session) and, 15 s before the hard out, no content unit fits: one record per entry,
    /// every content entry and the sign-off <c>skipped</c>, <c>hard_out</c>; the sign-off does not air with the ident alone.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdentPlayedAndNoContentUnitFits_RecordsEachEntrySignOffSkippedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut - TimeSpan.FromSeconds(15));
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Empty(rig.Scripted.Plays);
        IReadOnlyList<AsRunEntry> records = [.. rig.Records().OrderBy(r => r.EntryIndex)];
        Assert.Equal(AsRunOutcome.Played, records[0].Outcome);
        Assert.All(records.Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason)));
        Assert.Equal(EntryKind.SignOff, records[^1].Kind);
    }

    private static void AssertK5(PlayoutRig rig, RunningOrder order)
    {
        Assert.Equal(0, rig.Scripted.Plays.Count(p => p.EndedAt > order.HardOutAt));
        IReadOnlyList<AsRunEntry> records = rig.Records();
        bool programmeLevel = records.Count == 1 && records[0].EntryIndex is null;
        bool perEntry = records.Select(r => r.EntryIndex).Order().SequenceEqual(order.Entries.Select(e => (int?)e.Index));
        Assert.True(programmeLevel ^ perEntry, "Expected either one record per entry or one programme-level record.");
        Assert.All(rig.Scripted.Plays, p => Assert.Contains(p.Result, new[] { ScriptedResult.Played, ScriptedResult.PlayedAtLimit }));
    }
}
