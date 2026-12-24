// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// A crash of the director while a programme airs, and the next start. A crash leaves the state root as it is on disk at that moment, so
/// the next session starts on a copy of it, and what the abandoned session still writes stays in its own root.
/// </summary>
public sealed class CrashRestartTests
{
    /// <summary>The index of the sink probe in the list of what a session played.</summary>
    private const int Probe = -1;

    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);
    private static readonly TimeSpan s_downTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);

    /// <summary>The outcomes of the news and podcast programme whose attribution was cut: the rest of the news unit is skipped, the podcast airs.</summary>
    private static readonly (int Index, AsRunOutcome? Outcome, AsRunReason? Reason)[] s_cutInTheAttribution =
    [
        (0, AsRunOutcome.Played, null),
        (1, AsRunOutcome.Played, null),
        (2, AsRunOutcome.Interrupted, null),
        (3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
        (4, AsRunOutcome.Played, null),
        (5, AsRunOutcome.Played, null),
        (6, AsRunOutcome.Played, null),
    ];

    /// <summary>A crash in the attribution, the second entry of the news unit: the item after it is skipped and the podcast unit airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInALaterEntryOfAUnit_SkipsTheRestOfTheUnitAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 3);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(s_cutInTheAttribution, Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>A crash in the date line, the first entry of the news unit: the unit does not start again; the podcast unit airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheFirstEntryOfAUnit_DoesNotStartTheUnitAgainAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 2);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Interrupted, null),
                (2, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                (3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                (4, AsRunOutcome.Played, null),
                (5, AsRunOutcome.Played, null),
                (6, AsRunOutcome.Played, null),
            ],
            Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>A crash in the ident: it is not repeated, and every other entry is skipped <c>ident_unavailable</c> with no sound.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheIdent_SkipsEveryOtherEntryAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 1);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal((0, AsRunOutcome.Interrupted, null), Outcomes(second)[0]);
        Assert.Equal(
            [1, 2, 3, 4, 5, 6],
            Outcomes(second).Where(o => o is { Outcome: AsRunOutcome.Skipped, Reason: AsRunReason.IdentUnavailable }).Select(o => o.Index));
        Assert.Empty(Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>A crash in the link of the podcast unit: the link is not repeated and the unit goes on with its episode.</summary>
    [Fact]
    public async Task AirAsync_CrashInALink_GoesOnWithTheEpisodeAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 5);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Played, null),
                (2, AsRunOutcome.Played, null),
                (3, AsRunOutcome.Played, null),
                (4, AsRunOutcome.Interrupted, null),
                (5, AsRunOutcome.Played, null),
                (6, AsRunOutcome.Played, null),
            ],
            Outcomes(second));
        Assert.Equal([Probe, 5, 6], Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>A crash in the sign-off, the last entry: the programme ends with no sound, the probe included.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheLastEntry_EndsWithNoSoundAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 7);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal((6, AsRunOutcome.Interrupted, null), Outcomes(second)[^1]);
        Assert.All(Outcomes(second).SkipLast(1), o => Assert.Equal(AsRunOutcome.Played, o.Outcome));
        Assert.Empty(Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>
    /// A crash after the <c>started</c> record of the attribution and before its player starts: the entry counts as cut, although nothing
    /// of it was heard.
    /// </summary>
    [Fact]
    public async Task AirAsync_CrashBeforeThePlayerStarts_CountsTheEntryAsInterruptedAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await RecordUntilStartedAsync(first, order, cut: 2);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(s_cutInTheAttribution, Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>
    /// A crash after the player of the news item has ended and before its <c>ended</c> record: the item is not repeated and does not
    /// count as aired.
    /// </summary>
    [Fact]
    public async Task AirAsync_CrashBeforeTheEndedRecord_DoesNotRepeatTheEntryAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await RecordUntilStartedAsync(first, order, cut: 3);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Played, null),
                (2, AsRunOutcome.Played, null),
                (3, AsRunOutcome.Interrupted, null),
                (4, AsRunOutcome.Played, null),
                (5, AsRunOutcome.Played, null),
                (6, AsRunOutcome.Played, null),
            ],
            Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        Assert.Empty(second.Reader.AiredItemIds());
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>
    /// Two crashes in one programme, in the second and in the third news unit: each entry is cut once, and the third session airs the
    /// sign-off, because the first news unit played.
    /// </summary>
    [Fact]
    public async Task AirAsync_TwoCrashesInOneProgramme_CutsEachEntryOnceAsync()
    {
        // Arrange
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 5);
        using PlayoutRig second = await CrashAsync(first);
        await AirUntilHeldAsync(second, playsBefore: 1);
        using PlayoutRig third = await CrashAsync(second);

        // Act
        await third.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Played, null),
                (2, AsRunOutcome.Played, null),
                (3, AsRunOutcome.Played, null),
                (4, AsRunOutcome.Interrupted, null),
                (5, AsRunOutcome.Interrupted, null),
                (6, AsRunOutcome.Played, null),
            ],
            Outcomes(third));
        Assert.Equal([Probe, 6], Played(third, order));
        AssertEveryEntryEndsOnce(order, first, second, third);
    }

    /// <summary>
    /// A crash with the next start after the hard out: the cut entry still gets its <c>interrupted</c> record, with the time of the
    /// write, and the other entries are skipped with no sound.
    /// </summary>
    [Fact]
    public async Task AirAsync_NextStartAfterTheHardOut_StillWritesTheInterruptedRecordAsync()
    {
        // Arrange
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        DateTimeOffset restartAt = s_hardOut + TimeSpan.FromMinutes(1);
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 3);
        using PlayoutRig second = await CrashAsync(first, restartAt);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunOutcome.Played, null),
                (1, AsRunOutcome.Played, null),
                (2, AsRunOutcome.Interrupted, null),
                (3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                (4, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (5, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (6, AsRunOutcome.Skipped, AsRunReason.HardOut),
            ],
            Outcomes(second));
        Assert.Equal(restartAt, second.Records().Single(r => r.EntryIndex == 2).At);
        Assert.Empty(Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    /// <summary>A crash in the gap after the link of the podcast unit played: no entry was cut; the episode airs and the link does not repeat.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheGapAfterALink_GoesOnWithTheEpisodeAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await first.Service.StartAsync(TestContext.Current.CancellationToken);
        foreach (RunningOrderEntry _ in order.Entries.TakeWhile(e => e.Kind != EntryKind.Link))
        {
            await first.Time.AdvanceTimerAsync(s_gap);
        }

        await first.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Outcomes(second).Where(o => o.Outcome == AsRunOutcome.Played).Select(o => o.Index));
        Assert.Equal([Probe, 5, 6], Played(second, order));
        AssertEveryEntryEndsOnce(order, first, second);
    }

    private static RunningOrder NewsAndPodcast() => PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30);

    /// <summary>Creates the first session of a programme, at its start.</summary>
    private static async Task<PlayoutRig> StartAsync(RunningOrder order)
    {
        PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(order).ConfigureAwait(false);
        return rig;
    }

    /// <summary>Airs the programme of a session until the play after <paramref name="playsBefore"/> plays, the probe included, is on air.</summary>
    private static async Task AirUntilHeldAsync(PlayoutRig rig, int playsBefore)
    {
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, playsBefore), ScriptedResult.Held]);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Writes the log of a session that played every entry before <paramref name="cut"/> and died with that entry only started.</summary>
    private static async Task RecordUntilStartedAsync(PlayoutRig rig, RunningOrder order, int cut)
    {
        foreach (RunningOrderEntry entry in order.Entries.Take(cut))
        {
            await rig.Log.RecordStartedAsync(order, entry, TestContext.Current.CancellationToken).ConfigureAwait(false);
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        await rig.Log.RecordStartedAsync(order, order.Entries[cut], TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes the state root of a session as a crash leaves it now and creates the next session on it. The abandoned session is stopped
    /// after the copy: what it records then is not part of the crash.
    /// </summary>
    private static async Task<PlayoutRig> CrashAsync(PlayoutRig rig, DateTimeOffset? restartAt = null)
    {
        PlayoutRig next = rig.RestartOnCopy(restartAt ?? (rig.Time.GetUtcNow() + s_downTime));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return next;
    }

    /// <summary>The outcome and the reason of each entry, in index order.</summary>
    private static List<(int Index, AsRunOutcome? Outcome, AsRunReason? Reason)> Outcomes(PlayoutRig rig) =>
        [.. rig.Records().OrderBy(r => r.EntryIndex).Select(r => (r.EntryIndex ?? Probe, r.Outcome, r.Reason))];

    /// <summary>The indexes of the entries that a session played to their end, in play order, with <see cref="Probe"/> for the sink probe.</summary>
    private static List<int> Played(PlayoutRig rig, RunningOrder order) =>
        [.. rig.Scripted.Plays.Select(p => order.Entries.FirstOrDefault(e => e.AudioKey == Path.GetFileNameWithoutExtension(p.Path))?.Index ?? Probe)];

    /// <summary>
    /// The counts that hold after every crash, over all sessions of one programme: one <c>ended</c> record per entry; one <c>started</c>
    /// record per entry, none for a skipped one; no play of an entry that was cut or skipped, and no second play of any entry; no
    /// programme-level record; no entry that ends after the hard out. The log of the last session begins with the records of the others.
    /// </summary>
    private static void AssertEveryEntryEndsOnce(RunningOrder order, params PlayoutRig[] sessions)
    {
        IReadOnlyList<AsRunEntry> records = sessions[^1].AllRecords();
        int[] played = [.. sessions.SelectMany(s => Played(s, order))];
        foreach (RunningOrderEntry entry in order.Entries)
        {
            AsRunEntry ended = Assert.Single(records, r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Ended);
            Assert.Equal(ended.Outcome == AsRunOutcome.Skipped ? 0 : 1, records.Count(r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Started));
            Assert.InRange(played.Count(i => i == entry.Index), 0, ended.Outcome == AsRunOutcome.Played ? 1 : 0);
        }

        Assert.DoesNotContain(records, r => r.EntryIndex is null);
        Assert.DoesNotContain(records, r => r.Outcome is AsRunOutcome.Played or AsRunOutcome.Failed && r.At > order.HardOutAt);
        Assert.DoesNotContain(sessions.SelectMany(s => s.Scripted.Plays), p => p.EndedAt > order.HardOutAt);
    }
}
