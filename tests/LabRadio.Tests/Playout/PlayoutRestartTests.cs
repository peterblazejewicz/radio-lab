// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Restart cases of playout: the as-run records of an earlier
/// session decide what plays after a restart. The standard running order, one minute after its start, with a late hard out.
/// </summary>
public sealed class PlayoutRestartTests
{
    private static readonly DateTimeOffset s_restartAt = PlayoutRig.StartAt + TimeSpan.FromMinutes(1);
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>After a restart following 5 ended entries, 0 of those 5 play again; the remaining entries play.</summary>
    [Fact]
    public async Task AirAsync_RestartAfterFiveEndedEntries_PlaysNoneOfThemAgainAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2, 3, 4);

        // Act
        await rig.AirAsync();

        // Assert
        IEnumerable<string> played = rig.Scripted.Plays.Select(p => p.Path);
        Assert.Equal(0, order.Entries.Take(5).Count(e => played.Contains(rig.AudioOf(e))));
        Assert.Equal([rig.AudioOf(order.Entries[5]), rig.AudioOf(order.Entries[6])], played.Skip(1));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A failed entry (the attribution) gives the rest of its unit <c>skipped</c>, <c>unit_incomplete</c>.</summary>
    [Fact]
    public async Task AirAsync_EntryFails_SkipsRestOfItsUnitWithUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        IReadOnlyList<AsRunEntry> records = rig.Records();
        Assert.Equal((AsRunOutcome.Failed, AsRunReason.PlayerFailed), (records[2].Outcome, records[2].Reason));
        Assert.Equal((3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (records[3].EntryIndex, records[3].Outcome, records[3].Reason));
        Assert.DoesNotContain(rig.AudioOf(order.Entries[3]), rig.Scripted.Plays.Select(p => p.Path));
    }

    /// <summary>
    /// A restart inside a unit (the date line ended, the attribution has no record) gives the rest of the unit
    /// <c>unit_incomplete</c>; it is the first news unit, so every later unit is skipped too and nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartInsideUnit_SkipsRestOfUnitWithUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([2, 3, 4, 5, 6], rig.Records().Skip(2).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(2), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
    }

    /// <summary>A unit with no record (the crash came during its first entry) plays from its start under the fit check.</summary>
    [Fact]
    public async Task AirAsync_RestartBeforeUnitRecorded_PlaysUnitFromItsStartAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0, 1, 2, 3);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(order.Entries.Skip(4).Select(rig.AudioOf), rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(7, rig.Records().Count);
    }

    /// <summary>A broken first news unit (date line failed, rest <c>unit_incomplete</c>) skips every later news unit after a restart.</summary>
    [Fact]
    public async Task AirAsync_BrokenFirstNewsUnit_SkipsEveryLaterNewsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);
        await RecordAsync(rig, order, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete, 2, 3);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal([4, 5, 6], rig.Records().Skip(4).Select(r => r.EntryIndex ?? -1));
        Assert.All(rig.Records().Skip(4), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A restart after a podcast unit whose link failed and whose episode played: the unit counts as played, not
    /// <c>unit_incomplete</c>, so the sign-off plays after the probe and no ended entry plays again.
    /// </summary>
    [Fact]
    public async Task AirAsync_RestartAfterFailedLinkAndPlayedEpisode_PlaysTheSignOffWithoutUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Episode, 30, 0.5),
                PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 0);
        await RecordAsync(rig, order, AsRunOutcome.Failed, AsRunReason.PlayerFailed, 1);
        await RecordAsync(rig, order, AsRunOutcome.Played, null, 2);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[3])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([0, 1, 2, 3], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Equal((AsRunOutcome.Played, null), (rig.Records()[3].Outcome, rig.Records()[3].Reason));
        Assert.DoesNotContain(rig.Records(), r => r.Reason == AsRunReason.UnitIncomplete);
    }

    private static async Task RecordAsync(PlayoutRig rig, RunningOrder order, AsRunOutcome outcome, AsRunReason? reason, params int[] indexes)
    {
        foreach (int index in indexes)
        {
            await rig.Log.RecordEntryAsync(order, order.Entries[index], outcome, reason, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }
}
