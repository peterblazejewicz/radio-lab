// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Pairs;

/// <summary>Tests for the rotation of the pairs over a series of scheduled programmes, one per day on a fake clock.</summary>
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
            string programmeId = ProgrammeIds.Scheduled(start);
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

    private static string Decimal(long pairId) => pairId.ToString(CultureInfo.InvariantCulture);
}
