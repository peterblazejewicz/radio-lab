// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Playout;

/// <summary>
/// A crash or a stop of the director while a programme airs, and the next start: a cut phrase plays again, cut content does not, and the
/// programme goes on to its sign-off. A crash leaves the state root as it is on disk at that moment, so the next session starts on a copy
/// of it, and what the abandoned session still writes stays in its own root.
/// </summary>
public sealed class CrashRestartTests
{
    /// <summary>The index of the sink probe in the list of what a session played.</summary>
    private const int Probe = -1;

    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);
    private static readonly TimeSpan s_downTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_pairPause = TimeSpan.FromSeconds(3);

    /// <summary>A crash in the first news item: it does not play again, and the later items air without a second date line.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheFirstNewsItem_AirsTheLaterItemsAsync()
    {
        // Arrange
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 4);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept((3, AsRunOutcome.Interrupted, null)), Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the date line, the first entry of the news unit: it plays again and the unit goes on.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheDateLine_PlaysItAgainAndGoesOnAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 2);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 1, 2, 3, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 1, first, second);
    }

    /// <summary>A crash in the ident: it plays again first, whole, and the programme follows.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheIdent_PlaysItAgainAndGoesOnAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 1);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 0, 1, 2, 3, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 0, first, second);
    }

    /// <summary>A crash in the link of the podcast unit: the link plays again and the episode follows.</summary>
    [Fact]
    public async Task AirAsync_CrashInALink_PlaysItAgainAndGoesOnAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 5);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 4, first, second);
    }

    /// <summary>A crash in the sign-off, the last entry: it plays again and ends the programme.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheSignOff_PlaysItAgainAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast() with { HardOutAt = PlayoutRig.StartAt.AddHours(15) };
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 7);
        using PlayoutRig second = await CrashAsync(first, first.Time.GetUtcNow().AddSeconds(10));

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 6, first, second);
    }

    /// <summary>
    /// A crash after the <c>started</c> record of the attribution and before its player starts: the entry counts as cut, although nothing
    /// of it was heard, so it plays again as any cut phrase does.
    /// </summary>
    [Fact]
    public async Task AirAsync_CrashBeforeThePlayerStarts_CountsTheEntryAsCutAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await RecordUntilStartedAsync(first, order, cut: 2);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 2, 3, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 2, first, second);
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
        Assert.Empty(second.Index.AiredItemIds());
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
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
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second, third);
    }

    /// <summary>
    /// A crash with the next start after the hard out: the cut entry still gets its <c>interrupted</c> record, with the time of the
    /// write, and the other entries are skipped <c>hard_out</c> with no sound, the news item of its unit too.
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
                (3, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (4, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (5, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (6, AsRunOutcome.Skipped, AsRunReason.HardOut),
            ],
            Outcomes(second));
        Assert.Equal(restartAt, second.Records().Single(r => r.EntryIndex == 2).At);
        Assert.Empty(Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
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
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the pause between the two sentences of the first pair: no entry was cut, and the English sentence airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheGapOfAPair_AirsTheEnglishSentenceAsync()
    {
        // Arrange
        RunningOrder order = TwoPairs();
        using PlayoutRig first = await StartAsync(order);
        await first.Service.StartAsync(TestContext.Current.CancellationToken);
        foreach (RunningOrderEntry _ in order.Entries.TakeWhile(e => e.Kind != EntryKind.PairJapanese))
        {
            await first.Time.AdvanceTimerAsync(s_gap);
        }

        await first.Time.WaitForTimerAsync(s_pairPause, TestContext.Current.CancellationToken);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 3, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the first Japanese sentence: only its English one is skipped <c>unit_incomplete</c>, and the next pair airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInAJapaneseSentence_AirsTheNextPairAsync()
    {
        // Arrange
        RunningOrder order = TwoPairs();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 3);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept((2, AsRunOutcome.Interrupted, null), (3, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete)), Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the first English sentence: it does not play again, and the next pair airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInAnEnglishSentence_AirsTheNextPairAsync()
    {
        // Arrange
        RunningOrder order = TwoPairs();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 4);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept((3, AsRunOutcome.Interrupted, null)), Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the only episode of a programme with no other content: it does not play again, and the sign-off airs.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheOnlyEpisode_AirsTheSignOffAsync()
    {
        // Arrange
        RunningOrder order = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 3);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal([(0, AsRunOutcome.Played, null), (1, AsRunOutcome.Played, null), (2, AsRunOutcome.Interrupted, null), (3, AsRunOutcome.Played, null)], Outcomes(second));
        Assert.Equal([Probe, 3], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>A crash in the last entry of a running order: it gets its <c>interrupted</c> record, and the rest of the block airs nothing.</summary>
    [Fact]
    public async Task AirAsync_CrashInTheLastEntry_PlaysNothingMoreAsync()
    {
        // Arrange
        RunningOrder whole = PlayoutRig.LinkAndEpisode(s_hardOut, linkSeconds: 4, episodeSeconds: 30);
        RunningOrder order = whole with { Entries = [.. whole.Entries.Take(3)] };
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 3);
        using PlayoutRig second = await CrashAsync(first);

        // Act
        await second.AirAsync();

        // Assert
        Assert.Equal([(0, AsRunOutcome.Played, null), (1, AsRunOutcome.Played, null), (2, AsRunOutcome.Interrupted, null)], Outcomes(second));
        Assert.Empty(Played(second, order));
        Assert.Equal("waiting - 0, working 07:01 0, done 07:01 0", second.Newsroom.Way(PersonaId.Playout));
    }

    /// <summary>A stop of the host in the ident leaves only its <c>started</c> record; at the next start the ident plays again, whole.</summary>
    [Fact]
    public async Task StopAsync_InTheIdent_PlaysItAgainAtTheNextStartAsync()
    {
        // Arrange
        RunningOrder order = NewsAndPodcast();
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 1);

        // Act
        await first.Service.StopAsync(TestContext.Current.CancellationToken);
        IReadOnlyList<AsRunEntry> afterTheStop = first.AllRecords();
        using PlayoutRig second = first.Restart(first.Time.GetUtcNow() + s_downTime);
        await second.AirAsync();

        // Assert
        AsRunEntry ident = Assert.Single(afterTheStop);
        Assert.Equal((0, AsRunEvent.Started), (ident.EntryIndex, ident.Event));
        Assert.Equal(AllPlayedExcept(), Outcomes(second));
        Assert.Equal([Probe, 0, 1, 2, 3, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: 0, first, second);
    }

    /// <summary>
    /// A stop of the host in the first news item ends it <c>failed</c>, <c>shutdown</c>; at the next start it does not play again, and the
    /// later items air.
    /// </summary>
    [Fact]
    public async Task StopAsync_InTheFirstNewsItem_AirsTheLaterItemsAtTheNextStartAsync()
    {
        // Arrange
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        using PlayoutRig first = await StartAsync(order);
        await AirUntilHeldAsync(first, playsBefore: 4);

        // Act
        await first.Service.StopAsync(TestContext.Current.CancellationToken);
        using PlayoutRig second = first.Restart(first.Time.GetUtcNow() + s_downTime);
        await second.AirAsync();

        // Assert
        Assert.Equal(AllPlayedExcept((3, AsRunOutcome.Failed, AsRunReason.Shutdown)), Outcomes(second));
        Assert.Equal([Probe, 4, 5, 6], Played(second, order));
        AssertGoesOnAndPlaysContentOnce(order, repeated: null, first, second);
    }

    /// <summary>
    /// A crash while the programme is prepared, and a resumed preparation that is ready half an hour after the start of the programme:
    /// the programme airs from then on, each entry once, after the fill that kept its place, and ends by the hard out of its day.
    /// </summary>
    [Fact]
    public async Task AirAsync_ResumedPreparationReadyAfterTheStart_AirsTheProgrammeAsync()
    {
        // Arrange
        CancellationToken ct = TestContext.Current.CancellationToken;
        TimeSpan pairsBudget = TimeSpan.FromSeconds(70);
        DateTimeOffset readyAt = new(2026, 12, 15, 7, 30, 0, TimeSpan.Zero);
        using ProgrammeRig first = await ProgrammeRig.StartAsync(adjust: v =>
        {
            v[ProgrammeSettings.PairsBudgetKey] = pairsBudget.ToString();
            DirectorTestHost.AddDayBlock(v);
        });
        await first.SeedEverySegmentAsync();
        first.Model.Script(ModelStep.Reply("The hall opens."));
        using TimerHold kill = await first.KillAtAsync(pairsBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync(readyAt, b => b.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(
            (TrackingTimeProvider)sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IOptions<DirectorSettings>>().Value.Margin)));
        AsRunIndex index = second.Services.GetRequiredService<AsRunIndex>();

        // Act
        await Eventually.HoldsAsync(() => index.RecordsOf("2026-12-15T0700").Any(r => r.Fill));
        await second.PrepareAndAirAsync(second.Scheduled);

        // Assert
        second.AssertResumed(step: 1);
        RunningOrder? order = await second.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15T0700", ct);
        IReadOnlyList<AsRunEntry> records = [.. index.RecordsOf("2026-12-15T0700").Where(r => r.Event != AsRunEvent.Silence)];
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), order!.StartAt);
        Assert.True(records[0].Fill);
        Assert.Equal(order.Entries.Select(e => (int?)e.Index), records.Where(r => r.Event == AsRunEvent.Started && !r.Fill).Select(r => r.EntryIndex));
        Assert.Equal(order.Entries.Select(e => ((int?)e.Index, (AsRunOutcome?)AsRunOutcome.Played)), records.Where(r => r.Event == AsRunEvent.Ended && !r.Fill).Select(r => (r.EntryIndex, r.Outcome)));
        Assert.All(records, r => Assert.InRange(r.At, readyAt, order.HardOutAt));
    }

    private static RunningOrder NewsAndPodcast() => PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30);

    /// <summary>The ident; one unit of a link and two pairs, each Japanese, the pair pause, English; the sign-off.</summary>
    private static RunningOrder TwoPairs() => PlayoutRig.TwoPairs(s_hardOut);

    /// <summary>The outcomes of a programme of seven entries: each played, except the given ones.</summary>
    private static List<(int Index, AsRunOutcome? Outcome, AsRunReason? Reason)> AllPlayedExcept(params (int Index, AsRunOutcome? Outcome, AsRunReason? Reason)[] others)
    {
        List<(int Index, AsRunOutcome? Outcome, AsRunReason? Reason)> outcomes = [.. Enumerable.Range(0, 7).Select(i => (i, (AsRunOutcome?)AsRunOutcome.Played, (AsRunReason?)null))];
        foreach ((int Index, AsRunOutcome? Outcome, AsRunReason? Reason) other in others)
        {
            outcomes[other.Index] = other;
        }

        return outcomes;
    }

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
    /// The counts that hold after every crash and every stop, over all sessions of one programme: one <c>ended</c> record per entry; no
    /// <c>started</c> record of a skipped entry, two of the repeated phrase and one of any other entry; no play of content that was cut or
    /// skipped, and no second play of any content; no programme-level record; no entry that ends after the hard out; and the sign-off
    /// played, unless the last session began after the hard out. The log of the last session begins with the records of the others.
    /// </summary>
    /// <param name="order">The running order.</param>
    /// <param name="repeated">The index of the phrase that a later session started again; null when none did.</param>
    /// <param name="sessions">The sessions, in order.</param>
    private static void AssertGoesOnAndPlaysContentOnce(RunningOrder order, int? repeated, params PlayoutRig[] sessions)
    {
        IReadOnlyList<AsRunEntry> records = [.. sessions[^1].AllRecords().Where(r => r.Event != AsRunEvent.Silence)];
        int[] played = [.. sessions.SelectMany(s => Played(s, order))];
        foreach (RunningOrderEntry entry in order.Entries)
        {
            AsRunEntry ended = Assert.Single(records, r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Ended);
            int started = records.Count(r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Started);
            if (ended.Outcome == AsRunOutcome.Skipped)
            {
                Assert.Equal(0, started);
                Assert.DoesNotContain(entry.Index, played);
            }
            else if (entry.Kind is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.PairEnglish or EntryKind.Episode)
            {
                Assert.Equal(1, started);
                Assert.InRange(played.Count(i => i == entry.Index), 0, ended.Outcome == AsRunOutcome.Played ? 1 : 0);
            }
            else
            {
                Assert.Equal(entry.Index == repeated ? 2 : 1, started);
            }
        }

        Assert.DoesNotContain(records, r => r.EntryIndex is null);
        Assert.DoesNotContain(records, r => r.Outcome is AsRunOutcome.Played or AsRunOutcome.Failed && r.At > order.HardOutAt);
        Assert.DoesNotContain(sessions.SelectMany(s => s.Scripted.Plays), p => p.EndedAt > order.HardOutAt);
        if (sessions[^1].Time.Start <= order.HardOutAt)
        {
            Assert.Equal(AsRunOutcome.Played, records.Single(r => r.Kind == EntryKind.SignOff && r.Event == AsRunEvent.Ended).Outcome);
        }
    }
}
