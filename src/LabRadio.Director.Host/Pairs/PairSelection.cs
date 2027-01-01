// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Pairs;

/// <summary>
/// The seeded choice of the pairs of a programme: a rank per pair from SHA-256 of the programme id and the pair id, so the choice
/// depends on neither pool order, process, machine nor runtime version; the least-aired pairs first.
/// </summary>
internal static class PairSelection
{
    /// <summary>The most pairs in a programme (policy value).</summary>
    public const int MaxPairs = 5;

    private static readonly Comparer<byte[]> s_unsignedBytes = Comparer<byte[]>.Create((x, y) => x.AsSpan().SequenceCompareTo(y));

    /// <summary>
    /// Chooses up to <see cref="MaxPairs"/> candidates: by airing count from the lowest up, a whole count group while it fits, else
    /// the lowest ranks of that group; returned in air order, shortest Japanese sentence first, then by pair id.
    /// </summary>
    /// <param name="programmeId">The programme id; the seed of the rank.</param>
    /// <param name="candidates">The candidates.</param>
    /// <param name="airings">The airing count per pair id in invariant decimal form; a pair with no airing is absent.</param>
    /// <returns>The chosen pairs in air order.</returns>
    public static IReadOnlyList<PairRecord> Choose(string programmeId, IReadOnlyList<PairRecord> candidates, IReadOnlyDictionary<string, int> airings) =>
        InAirOrder(Ranked(programmeId, candidates, airings).Take(MaxPairs));

    /// <summary>Orders candidates for the choice: by airing count from the lowest up, then by rank.</summary>
    /// <param name="programmeId">The programme id; the seed of the rank.</param>
    /// <param name="candidates">The candidates.</param>
    /// <param name="airings">The airing count per pair id in invariant decimal form; a pair with no airing is absent.</param>
    /// <returns>All candidates, the one to choose first at the front.</returns>
    public static IEnumerable<PairRecord> Ranked(string programmeId, IReadOnlyList<PairRecord> candidates, IReadOnlyDictionary<string, int> airings)
    {
        byte[] seed = SHA256.HashData(Encoding.UTF8.GetBytes(programmeId));
        return candidates
            .Select(pair => (Pair: pair, Airings: airings.GetValueOrDefault(PairRecord.RefId(pair.PairId)), Rank: Rank(seed, pair.PairId)))
            .OrderBy(c => c.Airings)
            .ThenBy(c => c.Rank, s_unsignedBytes)
            .ThenBy(c => c.Pair.PairId)
            .Select(c => c.Pair);
    }

    /// <summary>Orders chosen pairs for the air: the shortest Japanese sentence first, then by pair id.</summary>
    /// <param name="chosen">The chosen pairs.</param>
    /// <returns>The pairs in air order.</returns>
    public static IReadOnlyList<PairRecord> InAirOrder(IEnumerable<PairRecord> chosen) => [.. chosen.OrderBy(p => p.JaLength).ThenBy(p => p.PairId)];

    /// <summary>Gets the rank of a pair in a programme: SHA-256 of the programme's seed followed by the UTF-8 decimal pair id.</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="pairId">The pair id.</param>
    /// <returns>The 32 rank bytes, compared as unsigned bytes.</returns>
    public static byte[] Rank(string programmeId, long pairId) => Rank(SHA256.HashData(Encoding.UTF8.GetBytes(programmeId)), pairId);

    private static byte[] Rank(byte[] seed, long pairId) => SHA256.HashData([.. seed, .. Encoding.UTF8.GetBytes(PairRecord.RefId(pairId))]);
}
