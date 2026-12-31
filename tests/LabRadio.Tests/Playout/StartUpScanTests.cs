// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>
/// The start of playout over a state root with several blocks: how often it reads the as-run log, and the records that it adds to each
/// block. In the timetable of these tests each day has one block, from 07:00 to 22:00, unless a test says otherwise.
/// </summary>
public sealed class StartUpScanTests
{
    private const string TwoDaysBefore = "2026-12-13T0700";
    private const string DayBefore = "2026-12-14T0700";

    /// <summary>The index of the first Japanese sentence of <see cref="Pairs"/>.</summary>
    private const int FirstJapanese = 2;

    private static readonly DateTimeOffset s_restartAt = PlayoutRig.StartAt + TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset s_dayEnd = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>
    /// The as-run log is read whole once from the start to the first player call, however many earlier programmes ended: the programme that
    /// goes on reads only what was added. The log has a damaged line, and each read of it logs one line.
    /// </summary>
    /// <param name="earlierProgrammes">The number of earlier programmes, each with every entry ended.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task StartAsync_EarlierProgrammesEnded_ReadsTheLogOnceBeforeTheFirstPlayAsync(int earlierProgrammes)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        for (int days = earlierProgrammes; days > 0; days--)
        {
            RunningOrder earlier = Pairs($"2026-12-{15 - days}T0700", days);
            await rig.WriteAsync(earlier);
            await rig.RecordPlayedAsync(earlier, earlier.Entries.Count);
        }

        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        await File.AppendAllTextAsync(rig.Paths.AsRun, "not json\n", TestContext.Current.CancellationToken);
        rig.Scripted.Script(ScriptedResult.Held);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        int reads = rig.Warnings.Messages.Count(m => m.StartsWith("as-run.jsonl: skipped 1 line(s)", StringComparison.Ordinal));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, reads);
        Assert.Equal(1, rig.Index.CompleteReads);
    }

    /// <summary>
    /// The records of two ended programmes and of one that a crash cut in a Japanese sentence alternate in the log: only the cut one
    /// gets new records. Its sentence is interrupted, the English one is skipped, and the later entries play.
    /// </summary>
    [Fact]
    public async Task StartAsync_InterleavedProgrammes_AddsRecordsToTheCutOneOnlyAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder[] ended = [Pairs(TwoDaysBefore, daysBefore: 2), Pairs(DayBefore, daysBefore: 1)];
        RunningOrder cut = Pairs(PlayoutRig.ProgrammeId);
        await WriteAllAsync(rig, [.. ended, cut]);
        for (int i = 0; i < cut.Entries.Count; i++)
        {
            foreach (RunningOrder order in ended)
            {
                await rig.Log.RecordStartedAsync(order, order.Entries[i], TestContext.Current.CancellationToken);
                await rig.Log.RecordEntryAsync(order, order.Entries[i], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            }

            if (i <= FirstJapanese)
            {
                await rig.Log.RecordStartedAsync(cut, cut.Entries[i], TestContext.Current.CancellationToken);
            }

            if (i < FirstJapanese)
            {
                await rig.Log.RecordEntryAsync(cut, cut.Entries[i], AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            }
        }

        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(
            [
                (PlayoutRig.ProgrammeId, 2, AsRunEvent.Ended, AsRunOutcome.Interrupted, null),
                (PlayoutRig.ProgrammeId, 3, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                .. Played(PlayoutRig.ProgrammeId, 4, 5, 6),
            ],
            Added(rig, seeded));
    }

    /// <summary>
    /// A log with <c>ended</c> records only, as builds without the <c>started</c> record wrote it, and a stop in a Japanese sentence:
    /// the ended programme gets no record; in the other one the English sentence is skipped and the later entries play.
    /// </summary>
    [Fact]
    public async Task StartAsync_LogWithoutStartedRecords_GoesOnAfterTheStoppedEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder ended = Pairs(DayBefore, daysBefore: 1);
        RunningOrder stopped = Pairs(PlayoutRig.ProgrammeId);
        await WriteAllAsync(rig, ended, stopped);
        await rig.RecordPlayedAsync(ended, ended.Entries.Count);
        await rig.RecordPlayedAsync(stopped, FirstJapanese);
        await rig.Log.RecordEntryAsync(stopped, stopped.Entries[FirstJapanese], AsRunOutcome.Failed, AsRunReason.Shutdown, TestContext.Current.CancellationToken);
        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(
            [
                (PlayoutRig.ProgrammeId, 3, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                .. Played(PlayoutRig.ProgrammeId, 4, 5, 6),
            ],
            Added(rig, seeded));
    }

    /// <summary>
    /// Two programmes in a row that a crash cut in the first Japanese sentence: the older one, found after its hard out, ends with one
    /// record per open entry; then the newer one goes on after its cut pair.
    /// </summary>
    [Fact]
    public async Task StartAsync_TwoUnfinishedProgrammes_EndsTheFirstAndAirsTheSecondAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder[] orders = [Pairs(DayBefore, daysBefore: 1), Pairs(PlayoutRig.ProgrammeId)];
        await WriteAllAsync(rig, orders);
        foreach (RunningOrder order in orders)
        {
            await rig.RecordPlayedAsync(order, FirstJapanese);
            await rig.Log.RecordStartedAsync(order, order.Entries[FirstJapanese], TestContext.Current.CancellationToken);
        }

        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(
            [
                (DayBefore, 2, AsRunEvent.Ended, AsRunOutcome.Interrupted, null),
                (DayBefore, 3, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                (DayBefore, 4, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (DayBefore, 5, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (DayBefore, 6, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.HardOut),
                (PlayoutRig.ProgrammeId, 2, AsRunEvent.Ended, AsRunOutcome.Interrupted, null),
                (PlayoutRig.ProgrammeId, 3, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                .. Played(PlayoutRig.ProgrammeId, 4, 5, 6),
            ],
            Added(rig, seeded));
    }

    /// <summary>
    /// A programme that a stop cut some days ago: while its records are kept whole each open entry gets its record; when they are over 8 days
    /// old it gets none, also when its running order cannot be read.
    /// </summary>
    /// <param name="daysAgo">The days from the records to the start.</param>
    /// <param name="readable">Whether the running order can be read.</param>
    /// <param name="added">The number of new records.</param>
    [Theory]
    [InlineData(7, true, 5)]
    [InlineData(9, true, 0)]
    [InlineData(9, false, 0)]
    public async Task StartAsync_CutProgrammeOfSomeDaysAgo_GetsRecordsOnlyWhileItsOwnAreKeptAsync(int daysAgo, bool readable, int added)
    {
        // Arrange
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await earlier.WriteAsync(order);
        await earlier.RecordPlayedAsync(order, FirstJapanese);
        if (!readable)
        {
            await earlier.WriteUnreadableOrderAsync();
        }

        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt.AddDays(daysAgo));
        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd.AddDays(daysAgo));

        // Assert
        Assert.Equal(added, Added(rig, seeded).Count());
    }

    /// <summary>A block that the player gets when its records are over 8 days old gets no record either.</summary>
    [Fact]
    public async Task AirAsync_CutProgrammeOfNineDaysAgo_GetsNoRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        int seeded = Log(rig).Count;
        rig.Time.Advance(TimeSpan.FromDays(9));

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Empty(Added(rig, seeded));
    }

    /// <summary>The scan does not handle a programme whose records are over 8 days old, so it reads no old running order: no air activity for it.</summary>
    [Fact]
    public async Task StartAsync_CutProgrammeOfNineDaysAgo_IsNotHandledAsync()
    {
        // Arrange
        const string Old = "2026-12-14T0707";
        ConcurrentQueue<string?> aired = new();
        using ActivityListener listener = Listen(aired);
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Pairs(Old, daysBefore: 1);
        await earlier.WriteAsync(order);
        await earlier.RecordPlayedAsync(order, FirstJapanese);
        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt.AddDays(9));

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd.AddDays(9));

        // Assert
        Assert.DoesNotContain(Old, aired);
    }

    /// <summary>
    /// A block whose running order comes after the start airs by the records that the log holds then, not by those of the start: its cut
    /// sentence, recorded after the start, is interrupted and does not play.
    /// </summary>
    /// <param name="earlier">Whether the start finds a running order of an earlier block.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signal_RecordsWrittenAfterTheStart_AreReadAsync(bool earlier)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        if (earlier)
        {
            await rig.WriteAsync(Pairs(DayBefore, daysBefore: 1));
        }

        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_dayEnd);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        await rig.Log.RecordStartedAsync(order, order.Entries[FirstJapanese], TestContext.Current.CancellationToken);
        int seeded = Log(rig).Count;

        // Act
        rig.Control.Signal();
        await rig.AdvanceUntilIdleAsync(s_dayEnd);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                (PlayoutRig.ProgrammeId, 2, AsRunEvent.Ended, AsRunOutcome.Interrupted, null),
                (PlayoutRig.ProgrammeId, 3, AsRunEvent.Ended, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete),
                .. Played(PlayoutRig.ProgrammeId, 4, 5, 6),
            ],
            Added(rig, seeded));
    }

    /// <summary>The scan does not handle a programme with a programme-level record, also when it has a running order: no air activity for it.</summary>
    [Fact]
    public async Task StartAsync_ProgrammeLevelRecordAndRunningOrder_IsNotHandledAsync()
    {
        // Arrange
        const string Skipped = "2026-12-14T0708";
        const string Open = "2026-12-14T0709";
        ConcurrentQueue<string?> aired = new();
        using ActivityListener listener = Listen(aired);
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        await WriteAllAsync(rig, Pairs(Skipped, daysBefore: 1), Pairs(Open, daysBefore: 1));
        await rig.Log.RecordProgrammeSkipAsync(Skipped, s_restartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert: other tests air programmes at the same time, so only these two ids count.
        Assert.Equal([Open], aired.Where(id => id is Skipped or Open));
    }

    /// <summary>An as-run log that cannot be opened at the start fails the start: without it aired content could play again.</summary>
    [Fact]
    public async Task StartAsync_LogCannotBeOpened_ThrowsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        using FileStream locked = new(rig.Paths.AsRun, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => rig.Service.StartAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Playout writes nothing for a block that has passed without a running order, of the present day or of an earlier one: the record of
    /// such a block has another writer.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PassedBlocksWithoutARunningOrder_GetNoRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddHours(3), values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00", "09:00"));

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Empty(Log(rig));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A block of the present day whose running order was written and whose id the timetable has no more, its start still to come: it is
    /// closed at once, as a whole or entry by entry, and nothing plays.
    /// </summary>
    /// <param name="played">The entries that played before the timetable changed.</param>
    /// <param name="added">The records of the closed block.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(FirstJapanese, 5)]
    public async Task ExecuteAsync_BlockIsGoneFromTheTimetable_IsClosedAsync(int played, int added)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Pairs("2026-12-15T0900") with { StartAt = PlayoutRig.StartAt.AddHours(2), HardOutAt = PlayoutRig.StartAt.AddHours(3) };
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, played);
        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        AsRunEntry[] records = [.. Log(rig).Skip(seeded)];
        Assert.Equal(added, records.Length);
        Assert.All(records, r => Assert.Equal(
            ("2026-12-15T0900", AsRunOutcome.Skipped, AsRunReason.HardOut, order.StartAt, PlayoutRig.StartAt),
            (r.ProgrammeId, r.Outcome, r.Reason, r.ScheduledAt, r.At)));
        Assert.Equal(played == 0, records[0].IsProgrammeLevel);
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// After a change of the timetable a written running order airs up to the end that the timetable gives now: content that fitted
    /// before the earlier end of its running order only plays when the block has become longer, and does not when it has become shorter.
    /// </summary>
    /// <param name="writtenEnd">The minutes from the start to the hard out of the running order.</param>
    /// <param name="next">The start of the block after it now.</param>
    /// <param name="plays">The number of plays, that of the probe included.</param>
    [Theory]
    [InlineData(10, "08:00", 4)]
    [InlineData(60, "07:10", 0)]
    public async Task ExecuteAsync_TimetableHasChanged_AirsUpToTheEndOfNowAsync(int writtenEnd, string next, int plays)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, values => PlayoutRig.SetBlocks(values, "22:00", "07:00", next));
        RunningOrder order = PlayoutRig.LinkAndEpisode(PlayoutRig.StartAt.AddMinutes(writtenEnd), linkSeconds: 4, episodeSeconds: 900);
        await rig.WriteAsync(order with { Entries = [.. order.Entries.SkipLast(1)] });

        // Act
        await rig.RunUntilIdleAsync(PlayoutRig.StartAt.AddMinutes(next == "08:00" ? 60 : 10));

        // Assert
        Assert.Equal(plays, rig.Scripted.Plays.Count);
        Assert.Equal(plays > 0 ? null : AsRunReason.HardOut, rig.Records()[^1].Reason);
    }

    /// <summary>
    /// A running order with an id that no block has, of the one programme of a day or of a development run of an earlier start: it gets no
    /// record and does not play, whether it had begun or not.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="played">The entries that have played.</param>
    [Theory]
    [InlineData("2026-12-15", 0)]
    [InlineData("2026-12-15", FirstJapanese)]
    [InlineData("2026-12-15.1", 0)]
    [InlineData("2026-12-15.1", FirstJapanese)]
    [InlineData("2026-12-14", FirstJapanese)]
    public async Task ExecuteAsync_RunningOrderOfNoBlock_GetsNoRecordAsync(string id, int played)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = Pairs(id);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, played);
        int seeded = Log(rig).Count;

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(seeded, Log(rig).Count);
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// Every end of a block frees what its running order held for the next choice: of the block that aired, of one that had passed and of
    /// one that the timetable has no more.
    /// </summary>
    /// <param name="id">The block.</param>
    /// <param name="hoursBefore">The hours from its start to the start of the block of now.</param>
    /// <param name="plays">Whether it plays.</param>
    [Theory]
    [InlineData("2026-12-15T0700", 0, true)]
    [InlineData("2026-12-14T0700", 24, false)]
    [InlineData("2026-12-15T0900", -2, false)]
    public async Task ExecuteAsync_BlockEnds_FreesWhatItHeldAsync(string id, int hoursBefore, bool plays)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        DateTimeOffset startAt = PlayoutRig.StartAt.AddHours(-hoursBefore);
        await rig.WriteAsync(PlayoutRig.Order(startAt.AddHours(1)) with { ProgrammeId = id, StartAt = startAt });
        HeldChoices before = await HeldAsync(rig);

        // Act
        await rig.RunUntilIdleAsync(s_dayEnd);

        // Assert
        Assert.Equal(["https://news.example/3", "https://news.example/4", "https://news.example/5"], before.Items.Order());
        Assert.Empty((await HeldAsync(rig)).Items);
        Assert.Equal(plays, rig.Scripted.Plays.Count > 0);
    }

    private static RunningOrder Pairs(string programmeId, int daysBefore = 0) =>
        PlayoutRig.TwoPairs(PlayoutRig.StartAt + TimeSpan.FromHours(1), programmeId, daysBefore);

    private static async Task WriteAllAsync(PlayoutRig rig, params RunningOrder[] orders)
    {
        foreach (RunningOrder order in orders)
        {
            await rig.WriteAsync(order).ConfigureAwait(false);
        }
    }

    /// <summary>What the blocks hold for a choice of now.</summary>
    private static Task<HeldChoices> HeldAsync(PlayoutRig rig) =>
        rig.Reservations.ReadAsync(new DateOnly(2026, 12, 15), Task.FromResult, TestContext.Current.CancellationToken);

    /// <summary>Collects the programme id of each activity of the director that ends; other tests end some at the same time.</summary>
    private static ActivityListener Listen(ConcurrentQueue<string?> aired)
    {
        ActivityListener listener = new()
        {
            ShouldListenTo = source => source.Name == "labradio.director",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => aired.Enqueue(activity.GetTagItem("programme_id") as string),
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    /// <summary>The records of all programmes, in file order.</summary>
    private static IReadOnlyList<AsRunEntry> Log(PlayoutRig rig) => JsonLines.Read<AsRunEntry>(rig.Paths.AsRun, NullLogger.Instance);

    /// <summary>The records of all programmes after the first <paramref name="seeded"/> ones, in file order.</summary>
    private static IEnumerable<(string ProgrammeId, int? EntryIndex, AsRunEvent Event, AsRunOutcome? Outcome, AsRunReason? Reason)> Added(PlayoutRig rig, int seeded) =>
        Log(rig).Skip(seeded).Where(r => r.Event != AsRunEvent.Silence).Select(r => (r.ProgrammeId, r.EntryIndex, r.Event, r.Outcome, r.Reason));

    /// <summary>The <c>started</c> and the <c>ended</c> record of each entry that plays.</summary>
    private static IEnumerable<(string ProgrammeId, int? EntryIndex, AsRunEvent Event, AsRunOutcome? Outcome, AsRunReason? Reason)> Played(string programmeId, params int[] indexes) =>
        indexes.SelectMany(i => new (string, int?, AsRunEvent, AsRunOutcome?, AsRunReason?)[]
        {
            (programmeId, i, AsRunEvent.Started, null, null),
            (programmeId, i, AsRunEvent.Ended, AsRunOutcome.Played, null),
        });
}
