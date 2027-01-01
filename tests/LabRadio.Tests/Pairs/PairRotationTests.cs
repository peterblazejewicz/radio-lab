// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Pairs;

/// <summary>Tests for the rotation of the pairs over a series of scheduled programmes, one per day on a fake clock, and over blocks.</summary>
public sealed class PairRotationTests : IDisposable
{
    private const string AudioKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-rotation-").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 7, 0, 0, TimeSpan.Zero));
    private readonly AsRunIndex _reader;
    private readonly AsRunLog _log;

    /// <summary>Initializes a new instance of the <see cref="PairRotationTests"/> class.</summary>
    public PairRotationTests()
    {
        StateRootPaths paths = new(this._stateRoot);
        this._reader = new AsRunIndex(paths, this._time, NullLogger<AsRunIndex>.Instance);
        this._log = new AsRunLog(paths, this._reader, TestSettings.CreateNewsroomStatus(this._time), this._time);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._log.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>
    /// Rotation: on a pool of 23 candidates, 300 scheduled programmes, one per day, each with its Japanese entries recorded as played, keep
    /// the airing counts of the candidates within 1 of each other after every programme.
    /// </summary>
    [Fact]
    public async Task Choose_ThreeHundredScheduledProgrammes_KeepsAiringCountsWithinOneAsync()
    {
        // Arrange
        PairRecord[] candidates = [.. Enumerable.Range(1, 23).Select(i => PairPoolSeed.Record(9000000 + i, ((i - 1) % 20) + 1, AudioKey, 2))];
        int withinOne = 0;

        // Act
        for (int day = 0; day < 300; day++)
        {
            DateTimeOffset start = this._time.GetUtcNow();
            string programmeId = ProgrammeIds.Day(DateOnly.FromDateTime(start.UtcDateTime));
            IReadOnlyList<PairRecord> chosen = PairSelection.Choose(programmeId, candidates, this._reader.PairAirings(scheduledOnly: true));
            RunningOrder order = new(programmeId, start, start.AddHours(15), [.. chosen.Select((p, i) => new RunningOrderEntry(i, 1, EntryKind.PairJapanese, p.AudioKey, p.Seconds, 0, 0, p.Ja, p.Credit, [Decimal(p.PairId)]))]);
            foreach (RunningOrderEntry entry in order.Entries)
            {
                await this._log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            }

            IReadOnlyDictionary<string, int> airings = this._reader.PairAirings(scheduledOnly: true);
            int[] counts = [.. candidates.Select(p => airings.GetValueOrDefault(Decimal(p.PairId)))];
            withinOne += counts.Max() - counts.Min() <= 1 ? 1 : 0;
            this._time.Advance(TimeSpan.FromDays(1));
        }

        // Assert
        Assert.Equal(300, withinOne);
    }

    /// <summary>
    /// The repeat of a block on the same day gets the episodes of that block and other pairs: from a pool of 10, the 5 that the first block,
    /// which has aired, did not play.
    /// </summary>
    [Fact]
    public async Task HandleAsync_RepeatOfABlock_ChoosesOtherPairsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, 10).Select(i => (9000000L + i, i))]);
        Block first = BlockOf("2026-12-15T0700");
        IReadOnlyList<string> played = await ChooseAsync(rig, first);
        await AirAsync(rig, first, played);

        // Act
        IReadOnlyList<string> repeated = await ChooseAsync(rig, BlockOf("2026-12-15T1400") with { Repeats = first.Id, Shows = [] });

        // Assert
        Assert.Equal((5, 5), (played.Count, repeated.Count));
        Assert.Empty(played.Intersect(repeated));
    }

    /// <summary>
    /// Rotation with each block prepared while the one before it is on air: from a pool of 23, 60 blocks never choose a pair of the block on
    /// air, and the airing counts stay within 1 of each other after every block, as if the pairs on air had been counted already.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreparedWhileAnotherBlockAirs_CountsItsPairsAsAiredAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        long[] pool = [.. Enumerable.Range(1, 23).Select(i => 9000000L + i)];
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. pool.Select((id, i) => (id, (i % 20) + 1))]);
        Block onAir = BlockOf("2026-12-15T0700");
        IReadOnlyList<string> playing = await ChooseAsync(rig, onAir);
        int shared = 0;
        int withinOne = 0;

        // Act
        for (int number = 1; number <= 60; number++)
        {
            Block next = BlockOf(ProgrammeIds.Block(new DateOnly(2026, 12, 15).AddDays(number / 6), new TimeOnly(7 + (number % 6), 0)));
            IReadOnlyList<string> chosen = await ChooseAsync(rig, next);
            shared += chosen.Intersect(playing).Count();
            await AirAsync(rig, onAir, playing);
            IReadOnlyDictionary<string, int> airings = rig.Services.GetRequiredService<AsRunIndex>().PairAirings(scheduledOnly: true);
            int[] counts = [.. pool.Select(id => airings.GetValueOrDefault(Decimal(id)))];
            withinOne += counts.Max() - counts.Min() <= 1 ? 1 : 0;
            (onAir, playing) = (next, chosen);
        }

        // Assert
        Assert.Equal((0, 60), (shared, withinOne));
    }

    private static Block BlockOf(string id) => ProgrammeRig.Window(programmeId: id).Block;

    /// <summary>Lets the pairs step of a block choose, with no speech host.</summary>
    /// <returns>The pair ids in air order.</returns>
    private static async Task<IReadOnlyList<string>> ChooseAsync(ProgrammeRig rig, Block block)
    {
        SegmentResult result = await rig.Create<PairsExecutor>(ProgrammeWorkflow.PairsId).HandleAsync(
            new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []),
            new FakeWorkflowContext(new PrepareProgramme(block, SpeechReady: false)),
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return [.. result.Entries.SelectMany(e => e.RefIds)];
    }

    /// <summary>Records each Japanese sentence of a block as played, and ends the block.</summary>
    private static async Task AirAsync(ProgrammeRig rig, Block block, IReadOnlyList<string> pairs)
    {
        RunningOrder order = new(block.Id, block.PlannedStart, block.End, [.. pairs.Select((id, i) => new RunningOrderEntry(i, 1, EntryKind.PairJapanese, AudioKey, 1, 0, 0, "ア", null, [id]))]);
        foreach (RunningOrderEntry entry in order.Entries)
        {
            await rig.Services.GetRequiredService<AsRunLog>().RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        await rig.Services.GetRequiredService<Reservations>().ReleaseAsync(block.Id).ConfigureAwait(false);
    }

    private static string Decimal(long pairId) => pairId.ToString(CultureInfo.InvariantCulture);
}
