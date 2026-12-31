// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Director.Host.Pairs;

/// <summary>The state of the pool file after one read.</summary>
internal enum PoolStatus
{
    /// <summary>At least one record is readable.</summary>
    Readable,

    /// <summary>The pool file does not exist.</summary>
    Missing,

    /// <summary>The pool file could not be read.</summary>
    ReadError,

    /// <summary>The pool file holds no readable record.</summary>
    NoReadableLine,
}

/// <summary>One read of the pool: its state and the candidates, in pool order.</summary>
/// <param name="Status">The state of the pool file.</param>
/// <param name="Candidates">The readable records within the level filter whose clip is valid; empty unless readable.</param>
/// <param name="WithoutClip">The number of readable records within the level filter that have no valid clip; 0 unless readable.</param>
internal sealed record PoolRead(PoolStatus Status, IReadOnlyList<PairRecord> Candidates, int WithoutClip);

/// <summary>
/// Reads the pair pool of the state root: one record per line, an unreadable record skipped and counted, then the candidates for
/// the listener's level whose clip is a valid WAV. Logs carry counts only, never sentence text or a credit line.
/// </summary>
/// <param name="paths">The state-root paths.</param>
/// <param name="logger">The logger.</param>
internal sealed class PairPool(StateRootPaths paths, ILogger<PairPool> logger)
{
    /// <summary>Reads the pool file once.</summary>
    /// <returns>The state of the pool and its candidates.</returns>
    public PoolRead Read()
    {
        string path = paths.PairPool;
        string file = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            logger.LogWarning("{File}: missing.", file);
            return new PoolRead(PoolStatus.Missing, [], 0);
        }

        IReadOnlyList<PairRecord> records;
        try
        {
            records = JsonLines.Read<PairRecord>(path, logger);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("{File}: read failed ({Failure}).", file, ex.GetType().Name);
            return new PoolRead(PoolStatus.ReadError, [], 0);
        }

        HashSet<long> seen = [];
        List<PairRecord> readable = [.. records.Where(r => IsReadable(r) && seen.Add(r.PairId))];
        if (records.Count > readable.Count)
        {
            logger.LogWarning("{File}: skipped {Count} record(s) that are not readable.", file, records.Count - readable.Count);
        }

        if (readable.Count == 0)
        {
            return new PoolRead(PoolStatus.NoReadableLine, [], 0);
        }

        List<PairRecord> level = [.. readable.Where(r => r.JaLength <= PairRecord.LevelFilter)];
        List<PairRecord> candidates = [.. level.Where(r => paths.ValidAudioFile(r.AudioKey) is not null)];
        int withoutClip = level.Count - candidates.Count;
        if (withoutClip > 0)
        {
            logger.LogWarning("{File}: {Count} record(s) without a valid clip.", file, withoutClip);
        }

        return new PoolRead(PoolStatus.Readable, candidates, withoutClip);
    }

    /// <summary>
    /// Reads the English sentence of each of the given pairs from the pool file, with no clip check and no log line: the page needs
    /// only the text of pairs that already aired. A missing or unreadable pool, or a pair that is not in it, gives no entry.
    /// </summary>
    /// <param name="pairIds">The pair ids.</param>
    /// <returns>The English sentence by pair id.</returns>
    public IReadOnlyDictionary<long, string> EnglishOf(IReadOnlySet<long> pairIds)
    {
        try
        {
            return JsonLines.Read<PairRecord>(paths.PairPool, NullLogger.Instance)
                .Where(r => pairIds.Contains(r.PairId) && r.En.Length > 0)
                .GroupBy(r => r.PairId)
                .ToDictionary(g => g.Key, g => g.First().En);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<long, string>();
        }
    }

    /// <summary>
    /// Reads one pair from the pool file, with no clip check and no log line. A missing or unreadable pool, or a pair that is not in it,
    /// gives null.
    /// </summary>
    /// <param name="pairId">The pair id, as the ref id of an entry.</param>
    /// <returns>The record, or null.</returns>
    public PairRecord? Find(string pairId)
    {
        try
        {
            return JsonLines.Read<PairRecord>(paths.PairPool, NullLogger.Instance)
                .FirstOrDefault(r => PairRecord.RefId(r.PairId) == pairId && IsReadable(r));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Gets the audio ids of the clips of every record, also of one that is no candidate, with no look at the clips.</summary>
    /// <returns>The audio ids.</returns>
    /// <exception cref="JsonException">The pool is missing or empty, or a line cannot be read, so that not every clip is known.</exception>
    public HashSet<string> ClipKeys()
    {
        (IReadOnlyList<PairRecord> records, int skipped) = JsonLines.ReadCounted<PairRecord>(paths.PairPool, logger);
        return records.Count > 0 && skipped == 0
            ? records.Select(r => r.AudioKey).ToHashSet(StringComparer.Ordinal)
            : throw new JsonException("The pool does not give every clip.");
    }

    private static bool IsReadable(PairRecord record) =>
        record.Ja.Length > 0 && record.En.Length > 0 && record.JaLength >= 1 && record.Seconds > 0 && SpeechEnvelopeCodec.IsValidId(record.AudioKey);
}
