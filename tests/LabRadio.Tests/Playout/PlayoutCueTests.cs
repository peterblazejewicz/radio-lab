// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// The cue of playout, read from another thread while the player holds: it names the entry whose <c>started</c> record is the last one,
/// with the time of that record, stays through gaps and sink probes, and is gone when the air of the programme ends in any way. Lead-in
/// 0.7 s, margin 5 s, gaps 0.5 s, probe interval 30 s.
/// </summary>
public sealed class PlayoutCueTests
{
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_probeInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A programme with news, a pair and a podcast: the cue follows each entry. The clock moves at every read, so only the time that is
    /// in the record equals the start time of the cue.
    /// </summary>
    [Fact]
    public async Task AirAsync_NewsPairsAndPodcast_CueFollowsEveryEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        rig.Time.AutoAdvanceAmount = TimeSpan.FromTicks(1);
        await rig.WriteAsync(new RunningOrder(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.DateLine, 2, 0.5),
                PlayoutRig.Entry(2, 1, EntryKind.Attribution, 2, 0.5),
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(4, 2, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(5, 2, EntryKind.PairJapanese, 2, 3),
                PlayoutRig.Entry(6, 2, EntryKind.PairEnglish, 2, 0.5),
                PlayoutRig.Entry(7, 3, EntryKind.Link, 4, 0.5),
                PlayoutRig.Entry(8, 3, EntryKind.Episode, 30, 0.5),
                PlayoutRig.Entry(9, 4, EntryKind.SignOff, 3, 0),
            ]));

        // Act
        List<PlayoutCue?> cues = await AirAndReadCuesAsync(rig, entries: 10);

        // Assert
        AssertCues([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], Started(rig), cues);
    }

    /// <summary>The podcast unit does not fit before the hard out and is skipped: the cue goes from the news item to the sign-off.</summary>
    [Fact]
    public async Task AirAsync_SkippedUnit_CueGoesToTheNextPlayedEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.NewsAndPodcast(PlayoutRig.StartAt + TimeSpan.FromMinutes(2), itemSeconds: 10, episodeSeconds: 600));

        // Act
        List<PlayoutCue?> cues = await AirAndReadCuesAsync(rig, entries: 5);

        // Assert
        AssertCues([0, 1, 2, 3, 6], Started(rig), cues);
    }

    /// <summary>
    /// The first entries take their longest time, so after the first news unit no later one fits before the hard out: the news item has the
    /// last cue but that of the sign-off, whose time is kept free.
    /// </summary>
    [Fact]
    public async Task AirAsync_HardOut_NoCueForWhatDoesNotFitAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(50)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.PlayedAtLimit, ScriptedResult.PlayedAtLimit, ScriptedResult.PlayedAtLimit, ScriptedResult.Held, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        PlayoutCue? item = rig.Player.Cue;
        rig.Scripted.ReleaseHeld();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        PlayoutCue? signOff = rig.Player.Cue;
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal((3, false), (item?.Entry.Index, item?.Ended));
        Assert.Equal((6, false), (signOff?.Entry.Index, signOff?.Ended));
        Assert.Equal(
            [(4, AsRunReason.HardOut), (5, AsRunReason.HardOut), (6, null)],
            rig.Records().Skip(4).Select(r => (r.EntryIndex ?? -1, r.Reason)));
        Assert.Null(rig.Player.Cue);
    }

    /// <summary>
    /// A start after a crash in the date line: no cue during the probe, then the date line with the time of its second <c>started</c>
    /// record, then the entries after it.
    /// </summary>
    [Fact]
    public async Task AirAsync_ResumeAfterACrashInAPhrase_CueStartsWithThatPhraseAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, 1);
        await rig.Log.RecordStartedAsync(order, order.Entries[1], TestContext.Current.CancellationToken);

        // Act
        List<PlayoutCue?> cues = await AirAndReadCuesAsync(rig, entries: 6);

        // Assert
        AssertCues([1, 2, 3, 4, 5, 6], Started(rig).Skip(1), cues);
    }

    /// <summary>
    /// A start after a crash in the first Japanese sentence: neither that sentence nor its English one gets a cue; the next pair is the
    /// first.
    /// </summary>
    [Fact]
    public async Task AirAsync_ResumeAfterACrashInAJapaneseSentence_CueStartsWithTheNextPairAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.TwoPairs(s_hardOut);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, 2);
        await rig.Log.RecordStartedAsync(order, order.Entries[2], TestContext.Current.CancellationToken);

        // Act
        List<PlayoutCue?> cues = await AirAndReadCuesAsync(rig, entries: 3);

        // Assert
        AssertCues([4, 5, 6], Started(rig).Skip(1), cues);
    }

    /// <summary>
    /// The ident has its cue while its lead-in is still to play, and keeps it, now ended, in the gap after it, where the playout state is
    /// idle.
    /// </summary>
    [Fact]
    public async Task AirAsync_LeadInAndGap_CueIsSetBeforeTheSoundAndStaysAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_hardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.PlayAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        PlayoutCue? leadIn = rig.Player.Cue;
        DateTimeOffset readAt = rig.Time.GetUtcNow();
        rig.Scripted.ReleaseHeld();
        await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        PlayoutCue? gap = rig.Player.Cue;
        PlayoutState gapState = rig.Player.State;
        rig.Time.Advance(s_gap);
        await rig.Time.AdvanceTimersUntilAsync(air);

        // Assert
        ScriptedPlay ident = rig.Scripted.Plays[1];
        Assert.True(ident.LeadIn > TimeSpan.Zero);
        Assert.Equal(ident.StartedAt, readAt);
        Assert.NotNull(leadIn);
        Assert.Equal((0, ident.StartedAt, false), (leadIn.Entry.Index, leadIn.StartedAt, leadIn.Ended));
        Assert.Equal(leadIn with { Ended = true }, gap);
        Assert.Equal(PlayoutState.Idle, gapState);
    }

    /// <summary>The sign-off is the last cue; after the programme there is none.</summary>
    [Fact]
    public async Task AirAsync_ProgrammeEnds_CueIsClearedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_hardOut));

        // Act
        List<PlayoutCue?> cues = await AirAndReadCuesAsync(rig, entries: 7);

        // Assert
        Assert.Equal(EntryKind.SignOff, cues[^1]?.Entry.Kind);
        Assert.Null(rig.Player.Cue);
    }

    /// <summary>The sink never gets ready and the whole programme is skipped: no cue between the probes and none after them.</summary>
    [Fact]
    public async Task AirAsync_ProgrammeLevelSkip_NeverHasACueAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromSeconds(90)));
        rig.Scripted.Script(ScriptedResult.Failed, ScriptedResult.Failed, ScriptedResult.Failed);
        Task air = rig.PlayAsync();
        List<PlayoutCue?> cues = [];

        // Act
        for (int probe = 0; probe < 3; probe++)
        {
            await rig.Time.WaitForTimerAsync(s_probeInterval, TestContext.Current.CancellationToken);
            cues.Add(rig.Player.Cue);
            rig.Time.Advance(s_probeInterval);
        }

        await air.ConfigureAwait(true);
        cues.Add(rig.Player.Cue);

        // Assert
        Assert.Equal([null, null, null, null], cues);
        AsRunEntry record = Assert.Single(rig.AllRecords());
        Assert.Equal((EntryKind.Programme, AsRunReason.SinkUnavailable), (record.Kind, record.Reason));
    }

    /// <summary>
    /// The attribution fails, the news item of its unit is skipped, and the sink is probed before the podcast unit: the cue stays on the
    /// attribution, ended, and never names the skipped item.
    /// </summary>
    [Fact]
    public async Task AirAsync_ProbeBetweenTwoUnits_CueStaysOnTheFailedEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.NewsAndPodcast(s_hardOut, itemSeconds: 10, episodeSeconds: 30));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Failed, ScriptedResult.Held, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        PlayoutState probeState = rig.Player.State;
        PlayoutCue? probe = rig.Player.Cue;
        rig.Scripted.ReleaseHeld();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        PlayoutCue? link = rig.Player.Cue;
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(PlayoutState.Probing, probeState);
        Assert.Equal((2, true), (probe?.Entry.Index, probe?.Ended));
        Assert.Equal((4, false), (link?.Entry.Index, link?.Ended));
    }

    /// <summary>A stop of the host in a phrase, which gets no <c>ended</c> record, and in a news item, which gets one: no cue is left.</summary>
    /// <param name="playsBefore">The plays before the entry on air, the probe included.</param>
    /// <param name="index">The index of the entry on air.</param>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 3)]
    public async Task StopAsync_EntryOnAir_ClearsTheCueAsync(int playsBefore, int index)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_hardOut));
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, playsBefore), ScriptedResult.Held]);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken));

        // Act
        PlayoutCue? onAir = rig.Player.Cue;
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(index, onAir?.Entry.Index);
        Assert.Null(rig.Player.Cue);
    }

    /// <summary>The air of the programme fails, here because a folder is at the path of the as-run log when the ident ends: no cue is left.</summary>
    [Fact]
    public async Task AirAsync_AirFails_ClearsTheCueAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_hardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        PlayoutCue? onAir = rig.Player.Cue;
        File.Delete(rig.Paths.AsRun);
        Directory.CreateDirectory(rig.Paths.AsRun);

        // Act
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Contains(PersonaId.Playout, rig.Newsroom.Failed);
        Assert.Equal(0, onAir?.Entry.Index);
        Assert.Null(rig.Player.Cue);
    }

    /// <summary>Airs the programme and reads the cue in the one sink probe, then in each entry, while the player holds.</summary>
    private static async Task<List<PlayoutCue?>> AirAndReadCuesAsync(PlayoutRig rig, int entries)
    {
        List<PlayoutCue?> cues = [];
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Held, 1 + entries)]);
        Task air = rig.AirAsync();
        for (int play = 0; play < 1 + entries; play++)
        {
            await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            cues.Add(rig.Player.Cue);
            rig.Scripted.ReleaseHeld();
        }

        await air.ConfigureAwait(false);
        return cues;
    }

    /// <summary>The <c>started</c> records of the programme, in file order.</summary>
    private static IEnumerable<AsRunEntry> Started(PlayoutRig rig) => rig.AllRecords().Where(r => r.Event == AsRunEvent.Started);

    /// <summary>
    /// No cue in the probe; then one cue per <c>started</c> record, with its programme, index and time, not ended, and the entry of its
    /// own running order.
    /// </summary>
    private static void AssertCues(int[] indexes, IEnumerable<AsRunEntry> started, List<PlayoutCue?> cues)
    {
        Assert.Null(cues[0]);
        PlayoutCue[] onAir = [.. cues.Skip(1).OfType<PlayoutCue>()];
        Assert.Equal(indexes, onAir.Select(c => c.Entry.Index));
        Assert.Equal(
            started.Select(r => (r.ProgrammeId, r.EntryIndex ?? -1, r.At, false)),
            onAir.Select(c => (c.Order.ProgrammeId, c.Entry.Index, c.StartedAt, c.Ended)));
        Assert.All(onAir, c => Assert.Same(c.Order.Entries[c.Entry.Index], c.Entry));
    }
}
