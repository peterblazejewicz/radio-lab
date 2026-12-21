// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Hard-out cases: on time, 5 minutes late and 30 minutes late, 0 entries end after <c>hard_out_at</c> and the programme has
/// either one as-run record per entry or one programme-level record; with the ident played and every content unit skipped, one
/// record per entry, the sign-off skipped too. The standard running order with a hard out 5 min 45 s after its start; lead-in
/// 0.7 s, margin 5 s, gaps 0.5 s, idle-gap limit 2 s. The podcast cases: an episode that does not fit skips its whole unit, the
/// sign-off still plays when it fits, and the ident with only an unfitting podcast unit gives one programme-level record.
/// </summary>
public sealed class HardOutTests
{
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromSeconds((5 * 60) + 45);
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
    /// 5 minutes late: the third item, which would end 46.4 s after air start, is skipped <c>hard_out</c> (45 s left); the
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
    /// 5 minutes late in the worst case: every entry plays to its full limit (lead-in when due + seconds + margin). The ident ends at 9.4 s,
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
    /// After the podcast unit is skipped <c>hard_out</c> on the late start, the sign-off fits and plays: it ends 23.4 s after the
    /// late start (the 0.7 s probe, the lead-in and the 3 s ident, the 0.5 s gap, the news unit of 15.5 s with its gaps, the 3 s
    /// sign-off without a lead-in).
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
        Assert.Equal(PlayoutRig.StartAt + s_late + TimeSpan.FromMilliseconds(700 + 700 + 3000 + 500 + 2000 + 500 + 2000 + 500 + 10000 + 500 + 3000), signOff.EndedAt);
    }

    /// <summary>
    /// Only the ident and a podcast unit that does not fit are left (news and pairs omitted): the ident with the link and the
    /// 600 s episode does not fit in the 5 minutes to the hard out, so one programme-level <c>hard_out</c> record is written and
    /// nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_OnlyIdentAndUnfittingPodcastUnit_RecordsTheProgrammeHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = IdentPodcastAndSignOff(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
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

    /// <summary>The ident (unit 0, 3 s); the 4 s link and the 600 s episode (unit 1); the sign-off (unit 2, 3 s).</summary>
    private static RunningOrder IdentPodcastAndSignOff(DateTimeOffset hardOutAt) =>
        new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            hardOutAt,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Episode, 600, 0.5),
                PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);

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
