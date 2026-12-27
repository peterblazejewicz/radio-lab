// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using LabRadio.Contracts;
using LabRadio.Pairs.Import.Exports;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import.Pool;

/// <summary>
/// The pair pool of the import: refreshed from the join at the start of a run, then one record added per stored clip, the file
/// rewritten whole after each change.
/// </summary>
/// <param name="paths">The import state root layout.</param>
/// <param name="clipHost">The clip host origin, for the sentence URL.</param>
internal sealed class PoolStore(ImportPaths paths, Uri clipHost)
{
    private readonly SortedDictionary<long, PairRecord> _records = [];

    /// <summary>Every record that the refresh read, also a removed one: a pair that gets a new record takes its readings from here.</summary>
    private readonly Dictionary<long, PairRecord> _stored = [];

    /// <summary>The audio key of a clip: the SHA-256 of the WAV, 64 lower hex.</summary>
    /// <param name="wav">The file bytes.</param>
    /// <returns>The key.</returns>
    internal static string AudioKeyOf(ReadOnlySpan<byte> wav) => Convert.ToHexStringLower(SHA256.HashData(wav));

    /// <summary>Whether the pool holds a record of a pair.</summary>
    /// <param name="pairId">The pair id.</param>
    /// <returns>True when it does.</returns>
    public bool Contains(long pairId) => this._records.ContainsKey(pairId);

    /// <summary>
    /// Reads the stored pool and keeps each record whose pair passes the join with the same audio id and whose WAV exists, its text,
    /// licence and credit fields refreshed from the join; the other records are removed.
    /// </summary>
    /// <param name="pairs">The pairs of the join.</param>
    /// <param name="logger">The logger of skipped pool lines.</param>
    /// <returns>The kept and the removed record counts.</returns>
    public (int Kept, int Removed) Refresh(IReadOnlyList<JoinedPair> pairs, ILogger logger)
    {
        Dictionary<long, JoinedPair> joined = pairs.ToDictionary(p => p.PairId);
        int removed = 0;
        foreach (PairRecord stored in JsonLines.Read<PairRecord>(paths.Pool, logger))
        {
            this._stored[stored.PairId] = stored;
            if (joined.TryGetValue(stored.PairId, out JoinedPair? pair) && pair.AudioId == stored.AudioId && File.Exists(paths.Wav(stored.AudioKey)))
            {
                this._records[pair.PairId] = this.Create(pair, stored.AudioKey, stored.Seconds, stored.LoudnessLufs, stored.TruePeakDbtp);
            }
            else
            {
                removed++;
            }
        }

        return (this._records.Count, removed);
    }

    /// <summary>The pool record of a pair with its stored clip; it keeps the readings that the refresh read for an equal sentence.</summary>
    /// <param name="pair">The pair.</param>
    /// <param name="audioKey">The SHA-256 of the WAV, 64 lower hex.</param>
    /// <param name="seconds">The length of the WAV.</param>
    /// <param name="loudness">The integrated loudness after normalisation.</param>
    /// <param name="truePeak">The true peak after normalisation.</param>
    /// <returns>The record.</returns>
    public PairRecord Create(JoinedPair pair, string audioKey, double seconds, double loudness, double truePeak)
    {
        string sourceUrl = PairCredit.SourceUrl(clipHost, pair.PairId);
        PairRecord? stored = this._stored.GetValueOrDefault(pair.PairId);
        return new PairRecord(
            pair.PairId,
            pair.Ja,
            pair.En,
            pair.EnId,
            pair.AudioId,
            audioKey,
            seconds,
            pair.JaLength,
            sourceUrl,
            PairCredit.Credit(sourceUrl, pair),
            pair.TextLicence,
            pair.AudioLicence,
            loudness,
            truePeak,
            stored?.Ja == pair.Ja ? stored.Readings : null);
    }

    /// <summary>Adds a record and rewrites the pool.</summary>
    /// <param name="record">The record.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the pool is renamed into place.</returns>
    public Task AddAsync(PairRecord record, CancellationToken cancellationToken)
    {
        this._records[record.PairId] = record;
        return this.WriteAsync(cancellationToken);
    }

    /// <summary>Writes the pool whole: a temporary name, then a rename.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the pool is renamed into place.</returns>
    public Task WriteAsync(CancellationToken cancellationToken) => JsonLines.WriteAllAsync(paths.Pool, this._records.Values, cancellationToken);
}
