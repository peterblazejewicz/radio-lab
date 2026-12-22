// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Playout of a running order with a pairs unit: fit, failure, the broken-first-news-unit rule, the sign-off, gains, the pair pause
/// and restart. Lead-in 0.7 s, margin 5 s, entry gap 0.5 s, pair pause 3 s, idle-gap limit 2 s; 0 entries end after the hard out.
/// </summary>
public sealed class PairsPlayoutTests
{
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromSeconds((5 * 60) + 45);

    /// <summary>
    /// Pairs unit does not fit: with the hard out 50 s after the start, the news units play and the pairs unit (36.4 s at 30.9 s)
    /// does not fit: every pairs entry is skipped <c>hard_out</c>, none plays; the sign-off still plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_PairsUnitDoesNotFit_SkipsEveryPairsEntryHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = NewsAndPairs(PlayoutRig.StartAt + TimeSpan.FromSeconds(50));
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.All(PairRecords(rig), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason)));
        Assert.Equal(4, PairRecords(rig).Count);
        Assert.Equal(AsRunOutcome.Played, rig.Records().Single(r => r.Kind == EntryKind.SignOff).Outcome);
    }

    /// <summary>
    /// Failed clip: the second Japanese clip ends <c>failed</c>, <c>player_failed</c>; the rest of the pairs unit is skipped
    /// <c>unit_incomplete</c>; the first pair played.
    /// </summary>
    [Fact]
    public async Task AirAsync_SecondJapaneseClipFails_SkipsTheRestOfThePairsUnitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = NewsAndPairs(s_hardOut);
        await rig.WriteAsync(order);

        // The probe, the ident, 3 news entries over 2 units, then the first pair, then the second Japanese clip.
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, 8), ScriptedResult.Failed]);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [(AsRunOutcome.Played, null), (AsRunOutcome.Played, null), (AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete)],
            PairRecords(rig).Select(r => (r.Outcome, r.Reason)));
    }

    /// <summary>
    /// Failed link: the link that opens the pairs unit ends <c>failed</c>, <c>player_failed</c>; the unit goes on, so every pairs
    /// entry plays and no entry is skipped <c>unit_incomplete</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_LinkOfThePairsUnitFails_PlaysEveryPairsEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), PlayoutRig.Entry(1, 1, EntryKind.Link, 4, 0.5), .. Pair(2, 1, "9000001"), .. Pair(4, 1, "9000002"), PlayoutRig.Entry(6, 2, EntryKind.SignOff, 3, 0)]);
        await rig.WriteAsync(order);

        // The probe, the ident, then the link fails.
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        AsRunEntry link = rig.Records().Single(r => r.EntryIndex == 1);
        Assert.Equal((EntryKind.Link, AsRunOutcome.Failed, AsRunReason.PlayerFailed), (link.Kind, link.Outcome, link.Reason));
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played],
            PairRecords(rig).Select(r => r.Outcome));
        Assert.DoesNotContain(rig.Records(), r => r.Reason == AsRunReason.UnitIncomplete);
    }

    /// <summary>Broken first news unit: a failed date line skips the later news unit, and the pairs unit plays.</summary>
    [Fact]
    public async Task AirAsync_BrokenFirstNewsUnit_SkipsLaterNewsAndPlaysThePairsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = NewsAndPairs(s_hardOut);
        await rig.WriteAsync(order);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        AsRunEntry laterNews = rig.Records().Single(r => r.EntryIndex == 4);
        Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (laterNews.Outcome, laterNews.Reason));
        Assert.All(PairRecords(rig), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(4, PairRecords(rig).Count);
    }

    /// <summary>Sign-off after pairs alone: an order of the ident, a pairs unit and the sign-off plays the sign-off after the pairs.</summary>
    [Fact]
    public async Task AirAsync_IdentPairsAndSignOff_PlaysTheSignOffAfterThePairsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), .. Pair(1, 1, "9000001"), .. Pair(3, 1, "9000002"), PlayoutRig.Entry(5, 2, EntryKind.SignOff, 3, 0)]);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(6, rig.Records().Count);
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(rig.AudioOf(order.Entries[5]), rig.Scripted.Plays[^1].Path);
        Assert.Equal(rig.AudioOf(order.Entries[4]), rig.Scripted.Plays[^2].Path);
    }

    /// <summary>
    /// Sign-off after a broken pairs unit without news: the failed first clip ends the pairs unit <c>failed</c> and skips its rest
    /// <c>unit_incomplete</c>; the sign-off takes the reason of that content skip, not <c>hard_out</c>.
    /// </summary>
    [Fact]
    public async Task AirAsync_BrokenPairsUnitWithoutNews_SkipsTheSignOffWithTheUnitReasonAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5), .. Pair(1, 1, "9000001"), .. Pair(3, 1, "9000002"), PlayoutRig.Entry(5, 2, EntryKind.SignOff, 3, 0)]);
        await rig.WriteAsync(order);

        // The probe, the ident, then the first Japanese clip fails.
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [(AsRunOutcome.Failed, AsRunReason.PlayerFailed), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete)],
            PairRecords(rig).Select(r => (r.Outcome, r.Reason)));
        AsRunEntry signOff = rig.Records().Single(r => r.Kind == EntryKind.SignOff);
        Assert.Equal((AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (signOff.Outcome, signOff.Reason));
    }

    /// <summary>
    /// Gains and pause: the Japanese clip plays at the volume of -9 dB (0.35481338923357547) and the English one at -3 dB
    /// (0.7079457843841379); the English starts 3 s (the pair pause) after the Japanese ends, with the lead-in, and the next
    /// Japanese starts 0.5 s after the English ends, without it.
    /// </summary>
    [Fact]
    public async Task AirAsync_PairsUnit_PlaysWithTheGainsAndThePairPauseAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = NewsAndPairs(s_hardOut);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        ScriptedPlay[] pairs = [.. order.Entries.Where(IsPair).Select(e => rig.Scripted.Plays.Single(p => p.Path == rig.AudioOf(e)))];
        Assert.Equal([0.35481338923357547, 0.7079457843841379, 0.35481338923357547, 0.7079457843841379], pairs.Select(p => p.Volume));
        Assert.Equal(TimeSpan.FromSeconds(3), pairs[1].StartedAt - pairs[0].EndedAt);
        Assert.Equal(TimeSpan.FromMilliseconds(700), pairs[1].LeadIn);
        Assert.Equal(TimeSpan.FromMilliseconds(500), pairs[2].StartedAt - pairs[1].EndedAt);
        Assert.Equal(TimeSpan.Zero, pairs[2].LeadIn);
    }

    /// <summary>
    /// When neither the first news unit nor the pairs unit fits after the ident, one programme-level <c>hard_out</c> record is
    /// written and nothing plays.
    /// </summary>
    [Fact]
    public async Task AirAsync_NeitherNewsNorPairsFitAfterTheIdent_RecordsTheProgrammeHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = NewsAndPairs(PlayoutRig.StartAt + TimeSpan.FromSeconds(20));
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        AsRunEntry record = Assert.Single(rig.Records());
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.HardOut), (record.Kind, record.Outcome, record.Reason));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// When the first news unit does not fit (89.7 s with the ident) but the pairs unit does (27.4 s), the ident airs, the news unit
    /// is skipped <c>hard_out</c>, the pairs unit plays from <c>audio/&lt;audio_key&gt;.wav</c> and the sign-off follows; each pair
    /// entry has exactly one <c>ended</c> record with <c>ref_ids</c> [<c>pair_id</c>].
    /// </summary>
    [Fact]
    public async Task AirAsync_OnlyThePairsUnitFits_PlaysIdentPairsAndSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromSeconds(40),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Attribution, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 60, 0.5),
                .. Pair(4, 2, "9000001"),
                PlayoutRig.Entry(6, 3, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [AsRunOutcome.Played, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Skipped, AsRunOutcome.Played, AsRunOutcome.Played, AsRunOutcome.Played],
            rig.Records().OrderBy(r => r.EntryIndex).Select(r => r.Outcome));
        Assert.Equal(rig.AudioOf(order.Entries[4]), rig.Scripted.Plays.Single(p => p.Volume == 0.35481338923357547).Path);
        Assert.All(PairRecords(rig), r => Assert.Equal(AsRunEvent.Ended, r.Event));
        Assert.All(PairRecords(rig), r => Assert.Equal(["9000001"], r.RefIds));
        Assert.Equal([4, 5], PairRecords(rig).Select(r => r.EntryIndex!.Value));
    }

    /// <summary>A restart inside the pairs unit: the first Japanese clip ended in an earlier session; the rest of the unit is skipped
    /// <c>unit_incomplete</c> and no ended entry plays again.</summary>
    [Fact]
    public async Task AirAsync_RestartInsideThePairsUnit_SkipsItsRestUnitIncompleteAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        RunningOrder order = NewsAndPairs(s_hardOut);
        await rig.WriteAsync(order);
        foreach (RunningOrderEntry entry in order.Entries.Take(6))
        {
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.Equal(
            [(AsRunOutcome.Played, null), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete), (AsRunOutcome.Skipped, AsRunReason.UnitIncomplete)],
            PairRecords(rig).Select(r => (r.Outcome, r.Reason)));
        Assert.All(order.Entries.Take(9), e => Assert.DoesNotContain(rig.AudioOf(e), rig.Scripted.Plays.Select(p => p.Path)));
        Assert.Equal(1, rig.Records().Count(r => r.EntryIndex == 5));
    }

    /// <summary>Aired after a fallback: a played pairs unit of Japanese clips only counts each of its pairs once as aired.</summary>
    [Fact]
    public async Task AirAsync_JapaneseOnlyPairsUnit_CountsEachPairOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.PairJapanese, 2, 0.5, -9) with { Credit = "credit 9000001", RefIds = ["9000001"] },
                PlayoutRig.Entry(2, 1, EntryKind.PairJapanese, 2, 0.5, -9) with { Credit = "credit 9000002", RefIds = ["9000002"] },
                PlayoutRig.Entry(3, 2, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);

        // Act
        await rig.AirAsync();

        // Assert
        AssertEndsByHardOut(rig, order);
        Assert.All(PairRecords(rig), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal([("9000001", 1), ("9000002", 1)], rig.Reader.PairAirings(scheduledOnly: true).OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => (a.Key, a.Value)));
    }

    /// <summary>
    /// The ident (unit 0, 3 s); the date line, the attribution and an item (unit 1: 2, 2 and 10 s); an item (unit 2, 10 s); two pairs
    /// (unit 3: Japanese 2 s at -9 dB with the 3 s pair pause, English 2 s at -3 dB with the 0.5 s gap); the sign-off (unit 4, 3 s).
    /// </summary>
    private static RunningOrder NewsAndPairs(DateTimeOffset hardOutAt) =>
        new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            hardOutAt,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Attribution, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(4, 2, EntryKind.NewsItem, 10, 0.5),
                .. Pair(5, 3, "9000001"),
                .. Pair(7, 3, "9000002"),
                PlayoutRig.Entry(9, 4, EntryKind.SignOff, 3, 0),
            ]);

    /// <summary>One pair at an index: its Japanese entry, then its English entry.</summary>
    private static RunningOrderEntry[] Pair(int index, int unit, string pairId) =>
    [
        PlayoutRig.Entry(index, unit, EntryKind.PairJapanese, 2, 3, -9) with { Credit = "credit " + pairId, RefIds = [pairId] },
        PlayoutRig.Entry(index + 1, unit, EntryKind.PairEnglish, 2, 0.5, -3) with { Credit = "credit " + pairId, RefIds = [pairId] },
    ];

    private static bool IsPair(RunningOrderEntry entry) => entry.Kind is EntryKind.PairJapanese or EntryKind.PairEnglish;

    private static List<AsRunEntry> PairRecords(PlayoutRig rig) =>
        [.. rig.Records().Where(r => r.Kind is EntryKind.PairJapanese or EntryKind.PairEnglish).OrderBy(r => r.EntryIndex)];

    private static void AssertEndsByHardOut(PlayoutRig rig, RunningOrder order) =>
        Assert.Equal(0, rig.Scripted.Plays.Count(p => p.EndedAt > order.HardOutAt));
}
