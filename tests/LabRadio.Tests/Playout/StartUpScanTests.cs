// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>
/// The start-up scan of playout over a state root with several programmes: how often it reads the as-run log, and the records that it
/// adds to each programme.
/// </summary>
public sealed class StartUpScanTests
{
    private const string TwoDaysBefore = "2026-12-13";
    private const string DayBefore = "2026-12-14";

    /// <summary>The index of the first Japanese sentence of <see cref="Pairs"/>.</summary>
    private const int FirstJapanese = 2;

    private static readonly DateTimeOffset s_restartAt = PlayoutRig.StartAt + TimeSpan.FromMinutes(5);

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
            RunningOrder earlier = Pairs($"2026-12-{15 - days}", days);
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
        Assert.Equal(1, rig.Reader.CompleteReads);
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
        await ScanAsync(rig);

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
        await ScanAsync(rig);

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
        await ScanAsync(rig);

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
        await ScanAsync(rig);

        // Assert
        Assert.Equal(added, Added(rig, seeded).Count());
    }

    /// <summary>A programme that is handed to playout when its records are over 8 days old gets no record either and does not hold the gate.</summary>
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
        Assert.Null(rig.Gate.Current);
    }

    /// <summary>The scan does not handle a programme whose records are over 8 days old, so it reads no old running order: no air activity for it.</summary>
    [Fact]
    public async Task StartAsync_CutProgrammeOfNineDaysAgo_IsNotHandledAsync()
    {
        // Arrange
        const string Old = DayBefore + ".7";
        ConcurrentQueue<string?> aired = new();
        using ActivityListener listener = Listen(aired);
        using PlayoutRig earlier = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = Pairs(Old, daysBefore: 1);
        await earlier.WriteAsync(order);
        await earlier.RecordPlayedAsync(order, FirstJapanese);
        using PlayoutRig rig = earlier.Restart(PlayoutRig.StartAt.AddDays(9));

        // Act
        await ScanAsync(rig);

        // Assert
        Assert.DoesNotContain(Old, aired);
    }

    /// <summary>
    /// A programme that comes from the channel after the scan airs by the records that the log holds then, not by those of the start:
    /// its cut sentence, recorded after the scan, is interrupted and does not play.
    /// </summary>
    /// <param name="earlier">Whether the start finds a running order of an earlier programme.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Enqueue_RecordsWrittenAfterTheScan_AreReadAsync(bool earlier)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        if (earlier)
        {
            await rig.WriteAsync(Pairs(DayBefore, daysBefore: 1));
        }

        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        await rig.Log.RecordStartedAsync(order, order.Entries[FirstJapanese], TestContext.Current.CancellationToken);
        int seeded = Log(rig).Count;

        // Act
        rig.Service.Enqueue(PlayoutRig.ProgrammeId);
        await rig.Time.AdvanceTimersUntilAsync(rig.Gate.TakeAsync(TestContext.Current.CancellationToken));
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
        const string Skipped = DayBefore + ".8";
        const string Open = DayBefore + ".9";
        ConcurrentQueue<string?> aired = new();
        using ActivityListener listener = Listen(aired);
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        await WriteAllAsync(rig, Pairs(Skipped, daysBefore: 1), Pairs(Open, daysBefore: 1));
        await rig.Log.RecordProgrammeSkipAsync(Skipped, s_restartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);

        // Act
        await ScanAsync(rig);

        // Assert: other tests air programmes at the same time, so only these two ids count.
        Assert.Equal([Open], aired.Where(id => id is Skipped or Open));
    }

    /// <summary>An as-run log that cannot be opened at the start fails the start and leaves the programme gate free.</summary>
    [Fact]
    public async Task StartAsync_LogCannotBeOpened_ThrowsAndFreesTheGateAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_restartAt);
        RunningOrder order = Pairs(PlayoutRig.ProgrammeId);
        await rig.WriteAsync(order);
        await rig.RecordPlayedAsync(order, FirstJapanese);
        using FileStream locked = new(rig.Paths.AsRun, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        await Assert.ThrowsAsync<IOException>(() => rig.Service.StartAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.True(rig.Gate.TryTake());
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

    /// <summary>Starts playout, waits until the scan has released the programme gate, and stops playout.</summary>
    private static async Task ScanAsync(PlayoutRig rig)
    {
        await rig.Service.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Time.AdvanceTimersUntilAsync(rig.Gate.TakeAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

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
        Log(rig).Skip(seeded).Select(r => (r.ProgrammeId, r.EntryIndex, r.Event, r.Outcome, r.Reason));

    /// <summary>The <c>started</c> and the <c>ended</c> record of each entry that plays.</summary>
    private static IEnumerable<(string ProgrammeId, int? EntryIndex, AsRunEvent Event, AsRunOutcome? Outcome, AsRunReason? Reason)> Played(string programmeId, params int[] indexes) =>
        indexes.SelectMany(i => new (string, int?, AsRunEvent, AsRunOutcome?, AsRunReason?)[]
        {
            (programmeId, i, AsRunEvent.Started, null, null),
            (programmeId, i, AsRunEvent.Ended, AsRunOutcome.Played, null),
        });
}
