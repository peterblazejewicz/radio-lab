// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Hard-out cases: on time, 5 minutes late and 30 minutes late, 0 entries end after <c>hard_out_at</c> and the programme has
/// either one as-run record per entry or one programme-level record; with the ident played and every content unit skipped, one
/// record per entry, and the sign-off still plays. The standard running order with a hard out 5 min 50 s after its start; lead-in
/// 0.7 s, margin 5 s, gaps 0.5 s, idle-gap limit 2 s. The podcast cases: an episode that does not fit skips its whole unit, the
/// sign-off still plays when it fits, and the ident with only an unfitting podcast unit airs with the sign-off alone.
/// </summary>
public sealed class HardOutTests
{
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromSeconds((5 * 60) + 50);
    private static readonly DateTimeOffset s_podcastHardOut = PlayoutRig.StartAt + TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_late = TimeSpan.FromMinutes(5);

    /// <summary>On time: every entry plays, none ends after the hard out, one record per entry.</summary>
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
    /// 5 minutes late: the third item, which would end 46.4 s after air start, is skipped <c>hard_out</c> (50 s left, 8 s of them for the
    /// sign-off); the sign-off still fits and plays.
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
    /// 5 minutes late in the worst case: every entry plays to its full limit (lead-in when due + seconds + margin). The ident ends at 9.4 s,
    /// the first news unit at 39.9 s; the second item (55.9 s) and the third item do not fit in 50 s and are skipped <c>hard_out</c>; the
    /// sign-off, whose time is kept free, ends at 48.4 s; no entry ends after the hard out.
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
        Assert.Equal(s_hardOut - TimeSpan.FromMilliseconds(50000 - 48400), rig.Scripted.Plays[^1].EndedAt);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Played],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        Assert.All(rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped), r => Assert.Equal(AsRunReason.HardOut, r.Reason));
    }

    /// <summary>30 minutes late: the running order is found after its hard out; one programme-level record, nothing plays.</summary>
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
    /// The ident played (an earlier session) and, 15 s before the hard out, no content unit fits: one record per entry,
    /// every content entry <c>skipped</c>, <c>hard_out</c>; the sign-off still fits and plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_IdentPlayedAndNoContentUnitFits_RecordsEachEntryAndSignsOffAsync()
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
        IReadOnlyList<AsRunEntry> records = [.. rig.Records().OrderBy(r => r.EntryIndex)];
        Assert.Equal(AsRunOutcome.Played, records[0].Outcome);
        Assert.All(records.Skip(1).SkipLast(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason)));
        Assert.Equal((EntryKind.SignOff, AsRunOutcome.Played), (records[^1].Kind, records[^1].Outcome));
    }

    /// <summary>
    /// An episode that fits on time airs 5 minutes late: with the hard out 15 minutes after the start, 600 s are left, so the
    /// podcast unit (the 4 s link and the 600 s episode) does not fit after the news unit; both its entries are skipped
    /// <c>hard_out</c> and neither plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_LateStartAndEpisodeDoesNotFit_SkipsTheWholePodcastUnitHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + s_late);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_podcastHardOut, 10, 600);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(
            [(EntryKind.Link, AsRunOutcome.Skipped, AsRunReason.HardOut), (EntryKind.Episode, AsRunOutcome.Skipped, AsRunReason.HardOut)],
            rig.Records().Where(r => r.EntryIndex is 4 or 5).OrderBy(r => r.EntryIndex).Select(r => (r.Kind, r.Outcome, r.Reason)));
        Assert.DoesNotContain(rig.AudioOf(order.Entries[4]), rig.Scripted.Plays.Select(p => p.Path));
        Assert.DoesNotContain(rig.Paths.EpisodeFile(order.Entries[5].AudioKey), rig.Scripted.Plays.Select(p => p.Path));
    }

    /// <summary>
    /// After the podcast unit is skipped <c>hard_out</c> on the late start, the sign-off fits and plays: it waits for the last minute before
    /// the hard out, so it has a lead-in again, and ends 3.7 s after its start.
    /// </summary>
    [Fact]
    public async Task AirAsync_PodcastUnitSkippedHardOut_PlaysTheSignOffWhenItFitsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + s_late);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_podcastHardOut, 10, 600);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Played],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        ScriptedPlay signOff = rig.Scripted.Plays[^1];
        Assert.Equal(rig.AudioOf(order.Entries[6]), signOff.Path);
        Assert.Equal(s_podcastHardOut + TimeSpan.FromMilliseconds(-60000 + 700 + 3000), signOff.EndedAt);
    }

    /// <summary>
    /// Only the ident and a podcast unit that does not fit are left (news and pairs omitted): the ident with the link and the
    /// 600 s episode does not fit in the 5 minutes to the hard out, so both are skipped <c>hard_out</c>, and the ident airs with the sign-off
    /// alone, in the last minute.
    /// </summary>
    [Fact]
    public async Task AirAsync_OnlyIdentAndUnfittingPodcastUnit_AirsIdentAndSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.LinkAndEpisode(PlayoutRig.StartAt + TimeSpan.FromMinutes(5), linkSeconds: 4, episodeSeconds: 600);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(
            [
                (EntryKind.Ident, AsRunOutcome.Played, null),
                (EntryKind.Link, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (EntryKind.Episode, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (EntryKind.SignOff, AsRunOutcome.Played, null),
            ],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => (r.Kind, r.Outcome!.Value, r.Reason)));
        Assert.Equal(order.HardOutAt.AddSeconds(-60), rig.Scripted.Plays[0].StartedAt);
    }

    /// <summary>
    /// The podcast unit is checked on its own before the ident: with a 300 s item the news unit does not fit in the 2 minutes to
    /// the hard out, but the ident with the podcast unit (a 60 s episode) does; the ident, the podcast unit and the sign-off play
    /// and the news unit is skipped <c>hard_out</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_NewsUnitDoesNotFitButPodcastUnitDoes_PlaysIdentPodcastAndSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(PlayoutRig.StartAt + TimeSpan.FromMinutes(2), 300, 60);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertK5(rig, order);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        Assert.All(rig.Records().Where(r => r.Outcome == AsRunOutcome.Skipped), r => Assert.Equal(AsRunReason.HardOut, r.Reason));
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
