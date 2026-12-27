// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Pairs;

/// <summary>
/// Tests for the seeded choice of the pairs. The expected ids and the rank were computed once, when the tests were written, with
/// Python <c>hashlib</c>: seed = SHA-256(UTF-8(programme id)), rank = SHA-256(seed ‖ UTF-8(pair id in decimal)).
/// </summary>
public sealed class PairSelectionTests
{
    private const string ProgrammeId = "2026-12-20";

    /// <summary>Twelve pairs, 9000001 to 9000012, with these Japanese lengths in id order.</summary>
    private static readonly int[] s_lengths = [7, 3, 12, 5, 9, 1, 15, 4, 11, 6, 2, 8];

    /// <summary>Of 12 pairs with equal airing counts the 5 of lowest rank are chosen and aired shortest Japanese first.</summary>
    [Fact]
    public void Choose_TwelveEqualCounts_ChoosesFiveByRankInAirOrder()
    {
        // Arrange
        PairRecord[] candidates = [.. s_lengths.Select((length, i) => Pair(9000001 + i, length))];

        // Act
        IReadOnlyList<PairRecord> chosen = PairSelection.Choose(ProgrammeId, candidates, new Dictionary<string, int>());

        // Assert
        Assert.Equal([9000011L, 9000002L, 9000008L, 9000004L, 9000005L], chosen.Select(p => p.PairId));
    }

    /// <summary>The rank of a pair is the SHA-256 of the seed and the pair id in decimal.</summary>
    [Fact]
    public void Rank_ProgrammeAndPair_IsTheHashOfSeedAndDecimalId()
    {
        // Arrange
        const long PairId = 9000001;

        // Act
        byte[] rank = PairSelection.Rank(ProgrammeId, PairId);

        // Assert
        Assert.Equal("5c442dda57b344b5bde35b95f23effa7944112c6da1a06b365db314253515cc0", Convert.ToHexStringLower(rank));
    }

    /// <summary>
    /// The next count fills: with 3 candidates at count 0, 4 at count 1 and 5 at count 2, all 3 and the 2 of lowest rank
    /// at count 1 are chosen, none at count 2; the pool in either order gives the same choice.
    /// </summary>
    [Fact]
    public void Choose_FewerThanFiveAtLowestCount_FillsFromTheNextCountByRank()
    {
        // Arrange
        PairRecord[] candidates = [.. s_lengths.Select((length, i) => Pair(9000001 + i, length))];
        Dictionary<string, int> airings = new()
        {
            ["9000004"] = 1,
            ["9000005"] = 1,
            ["9000006"] = 1,
            ["9000007"] = 1,
            ["9000008"] = 2,
            ["9000009"] = 2,
            ["9000010"] = 2,
            ["9000011"] = 2,
            ["9000012"] = 2,
        };

        // Act
        IReadOnlyList<PairRecord> chosen = PairSelection.Choose(ProgrammeId, candidates, airings);
        IReadOnlyList<PairRecord> reversed = PairSelection.Choose(ProgrammeId, [.. candidates.Reverse()], airings);

        // Assert
        Assert.Equal([9000002L, 9000004L, 9000001L, 9000005L, 9000003L], chosen.Select(p => p.PairId));
        Assert.Equal(chosen.Select(p => p.PairId), reversed.Select(p => p.PairId));
    }

    /// <summary>
    /// Air order: shortest Japanese first, equal lengths by numeric pair id, so 9999999 airs before 10000000 although
    /// its decimal text sorts after it.
    /// </summary>
    [Fact]
    public void Choose_EqualLengths_AirsByNumericPairId()
    {
        // Arrange
        PairRecord[] candidates = [Pair(10000000, 4), Pair(9999999, 4), Pair(9000001, 6), Pair(9000002, 2)];

        // Act
        IReadOnlyList<PairRecord> chosen = PairSelection.Choose(ProgrammeId, candidates, new Dictionary<string, int>());

        // Assert
        Assert.Equal([9000002L, 9999999L, 10000000L, 9000001L], chosen.Select(p => p.PairId));
    }

    /// <summary>
    /// Fewest scheduled airings: with 6 candidates at count 0 and 4 at count 1, the 5 come only from the 6, although the 4 at count 1
    /// have the 4 lowest ranks of the 10.
    /// </summary>
    [Fact]
    public void Choose_SixAtCountZeroFourAtCountOne_ChoosesOnlyFromTheSix()
    {
        // Arrange
        PairRecord[] candidates = [.. s_lengths.Take(10).Select((length, i) => Pair(9000001 + i, length))];
        Dictionary<string, int> airings = new()
        {
            ["9000002"] = 1,
            ["9000004"] = 1,
            ["9000005"] = 1,
            ["9000008"] = 1,
        };

        // Act
        IReadOnlyList<PairRecord> chosen = PairSelection.Choose(ProgrammeId, candidates, airings);

        // Assert
        Assert.Equal([9000006L, 9000001L, 9000009L, 9000003L, 9000007L], chosen.Select(p => p.PairId));
    }

    /// <summary>
    /// Lengths over a series: on a pool of equal airing counts with two pairs of each length 1 to 20, 50 consecutive programme ids
    /// choose every length at least once, and no choice is the 5 shortest.
    /// </summary>
    [Fact]
    public void Choose_FiftyProgrammesOnEqualCounts_ChoosesEveryLengthAndNeverTheFiveShortest()
    {
        // Arrange
        PairRecord[] candidates = [.. Enumerable.Range(1, 40).Select(k => Pair(9000000 + k, ((k - 1) / 2) + 1))];
        DateTimeOffset first = new(2026, 12, 20, 7, 0, 0, TimeSpan.Zero);
        HashSet<int> lengths = [];
        int fiveShortest = 0;

        // Act
        for (int day = 0; day < 50; day++)
        {
            string programmeId = ProgrammeIds.Scheduled(first.AddDays(day));
            int[] chosen = [.. PairSelection.Choose(programmeId, candidates, new Dictionary<string, int>()).Select(p => p.JaLength)];
            lengths.UnionWith(chosen);
            fiveShortest += chosen.SequenceEqual([1, 1, 2, 2, 3]) ? 1 : 0;
        }

        // Assert
        Assert.Equal(Enumerable.Range(1, 20), lengths.Order());
        Assert.Equal(0, fiveShortest);
    }

    /// <summary>
    /// The choice does not depend on readings: with none, with readings, and with parts that do not join to the sentence, every
    /// pair of the pool stays a candidate and the same programme id gives the same pairs.
    /// </summary>
    [Fact]
    public async Task Choose_PoolWithAndWithoutReadings_ChoosesTheSamePairsAsync()
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-choice-").FullName;
        try
        {
            IReadOnlyList<PairRecord> without = await PairPoolSeed.WriteAsync(stateRoot, [.. s_lengths.Select((length, i) => (9000001L + i, length))]);
            PairPool pool = new(new StateRootPaths(stateRoot), NullLogger<PairPool>.Instance);
            string path = new StateRootPaths(stateRoot).PairPool;

            // Act
            IReadOnlyList<PairRecord> before = Choose(pool);
            await JsonLines.WriteAllAsync(path, without.Select((r, i) => i % 2 == 0 ? r with { Readings = [new ReadingPart(r.Ja, "reading placeholder")] } : r), TestContext.Current.CancellationToken);
            IReadOnlyList<PairRecord> after = Choose(pool);
            await JsonLines.WriteAllAsync(path, without.Select(r => r with { Readings = [new ReadingPart("another text")] }), TestContext.Current.CancellationToken);
            IReadOnlyList<PairRecord> notJoined = Choose(pool);

            // Assert
            long[] expected = [9000011, 9000002, 9000008, 9000004, 9000005];
            Assert.Equal(expected, before.Select(p => p.PairId));
            Assert.Equal(expected, after.Select(p => p.PairId));
            Assert.Contains(after, p => p.Readings is not null);
            Assert.Contains(after, p => p.Readings is null);
            Assert.Equal(expected, notJoined.Select(p => p.PairId));
        }
        finally
        {
            Directory.Delete(stateRoot, recursive: true);
        }
    }

    private static IReadOnlyList<PairRecord> Choose(PairPool pool) => PairSelection.Choose(ProgrammeId, pool.Read().Candidates, new Dictionary<string, int>());

    private static PairRecord Pair(long pairId, int jaLength) => PairPoolSeed.Record(pairId, jaLength, new string('a', 64), 2);
}
