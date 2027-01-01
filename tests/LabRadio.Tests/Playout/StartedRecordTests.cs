// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>The <c>started</c> record of an entry: when playout writes it, and what a log that holds only this record of an entry means.</summary>
public sealed class StartedRecordTests
{
    private const string PairId = "9000001";
    private const string EpisodeId = "https://podcast.example/episodes/1";
    private static readonly DateTimeOffset s_hardOut = PlayoutRig.StartAt + TimeSpan.FromHours(1);

    /// <summary>
    /// A programme whose only record is the <c>started</c> one of its ident gets no programme-level record: the log service refuses it,
    /// and the next start after the hard out writes one <c>ended</c> record per entry.
    /// </summary>
    [Fact]
    public async Task AirAsync_OnlyAStartedRecordAfterTheHardOut_WritesOneEndedRecordPerEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut + TimeSpan.FromMinutes(1));
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);

        // Act
        bool written = await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.HardOut, TestContext.Current.CancellationToken);
        await rig.AirAsync();

        // Assert
        Assert.False(written);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], rig.Records().Select(r => r.EntryIndex ?? -1));
        Assert.Equal((AsRunOutcome.Interrupted, null), (rig.Records()[0].Outcome, rig.Records()[0].Reason));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A news item, a pair and an episode that were cut by a crash are not aired and not played; the news item that played before them
    /// is both.
    /// </summary>
    [Fact]
    public async Task AirAsync_InterruptedItemPairAndEpisode_AreNotAiredAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_hardOut + TimeSpan.FromMinutes(1));
        RunningOrder order = new(
            PlayoutRig.ProgrammeId,
            PlayoutRig.StartAt,
            s_hardOut,
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(2, 2, EntryKind.NewsItem, 10, 0.5),
                PlayoutRig.Entry(3, 3, EntryKind.PairJapanese, 3, 0.5) with { RefIds = [PairId] },
                PlayoutRig.Entry(4, 4, EntryKind.Episode, 30, 0.5) with { RefIds = [EpisodeId] },
            ]);
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        await rig.Log.RecordEntryAsync(order, order.Entries[1], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        foreach (RunningOrderEntry cut in order.Entries.Skip(2))
        {
            await rig.Log.RecordStartedAsync(order, cut, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([AsRunOutcome.Interrupted, AsRunOutcome.Interrupted, AsRunOutcome.Interrupted], rig.Records().Skip(2).Select(r => r.Outcome));
        Assert.Equal(["https://news.example/1"], rig.Index.AiredItemIds());
        Assert.Equal(["https://news.example/1"], rig.Index.PlayedItemIds());
        Assert.Empty(rig.Index.PairAirings(scheduledOnly: true));
        Assert.Empty(rig.Index.PairAirings(scheduledOnly: false));
        Assert.Empty(rig.Index.EpisodeAirings("show-a"));
    }

    /// <summary>
    /// With no way to write the as-run log, here a folder at its path, only the sink probe plays: the ident does not, and playout is
    /// idle until its next try. The next start on a writable log plays the ident.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_StartedRecordNotWritable_DoesNotPlayTheEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_hardOut);
        await rig.WriteAsync(order);
        Directory.CreateDirectory(rig.Paths.AsRun);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        PlayoutState state = rig.Player.State;
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);
        Directory.Delete(rig.Paths.AsRun);
        using PlayoutRig next = rig.Restart(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        await next.AirAsync();

        // Assert
        ScriptedPlay probe = Assert.Single(rig.Scripted.Plays);
        Assert.DoesNotContain(probe.Path, order.Entries.Select(rig.AudioOf));
        Assert.Equal(PlayoutState.Idle, state);
        Assert.Equal(order.Entries.Select(next.AudioOf), next.Scripted.Plays.Skip(1).Select(p => p.Path));
    }

    /// <summary>
    /// While the player call of the ident, which begins with the lead-in, still runs, the log on storage holds its <c>started</c>
    /// record, with the time of the start, and nothing else.
    /// </summary>
    [Fact]
    public async Task AirAsync_EntryWithALeadInOnAir_HasItsStartedRecordOnStorageAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_hardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<AsRunEntry> onAir = rig.AllRecords();
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        AsRunEntry started = Assert.Single(onAir);
        ScriptedPlay ident = rig.Scripted.Plays[1];
        Assert.Equal((0, AsRunEvent.Started, null, null), (started.EntryIndex, started.Event, started.Outcome, started.Reason));
        Assert.Equal(ident.StartedAt, started.At);
        Assert.True(ident.LeadIn > TimeSpan.Zero);
    }

    /// <summary>
    /// Each entry that plays has one <c>started</c> record before its <c>ended</c> one; an entry skipped by the fit check has none, and
    /// the sink probe leaves no record.
    /// </summary>
    [Fact]
    public async Task AirAsync_PodcastUnitDoesNotFit_WritesStartedRecordsForPlayedEntriesOnlyAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.NewsAndPodcast(PlayoutRig.StartAt + TimeSpan.FromMinutes(2), itemSeconds: 10, episodeSeconds: 600));

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(
            [
                (0, AsRunEvent.Started), (0, AsRunEvent.Ended),
                (1, AsRunEvent.Started), (1, AsRunEvent.Ended),
                (2, AsRunEvent.Started), (2, AsRunEvent.Ended),
                (3, AsRunEvent.Started), (3, AsRunEvent.Ended),
                (4, AsRunEvent.Ended),
                (5, AsRunEvent.Ended),
                (6, AsRunEvent.Started), (-1, AsRunEvent.Silence), (6, AsRunEvent.Ended),
            ],
            rig.AllRecords().Select(r => (r.EntryIndex ?? -1, r.Event)));
    }
}
