// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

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
internal sealed record PoolRead(PoolStatus Status, IReadOnlyList<PairRecord> Candidates);

/// <summary>
/// Reads the pair pool of the state root: one record per line, an unreadable record skipped and counted, then the candidates for
/// the listener's level whose clip exists with a valid RIFF size. Logs carry counts only, never sentence text or a credit line.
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
            return new PoolRead(PoolStatus.Missing, []);
        }

        IReadOnlyList<PairRecord> records;
        try
        {
            records = JsonLines.Read<PairRecord>(path, logger);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("{File}: read failed ({Failure}).", file, ex.GetType().Name);
            return new PoolRead(PoolStatus.ReadError, []);
        }

        HashSet<long> seen = [];
        List<PairRecord> readable = [.. records.Where(r => IsReadable(r) && seen.Add(r.PairId))];
        if (records.Count > readable.Count)
        {
            logger.LogWarning("{File}: skipped {Count} record(s) that are not readable.", file, records.Count - readable.Count);
        }

        if (readable.Count == 0)
        {
            return new PoolRead(PoolStatus.NoReadableLine, []);
        }

        List<PairRecord> level = [.. readable.Where(r => r.JaLength <= PairRecord.LevelFilter)];
        List<PairRecord> candidates = [.. level.Where(r => HasValidClip(paths.AudioFile(r.AudioKey)))];
        if (level.Count > candidates.Count)
        {
            logger.LogWarning("{File}: {Count} record(s) without a valid clip.", file, level.Count - candidates.Count);
        }

        return new PoolRead(PoolStatus.Readable, candidates);
    }

    private static bool IsReadable(PairRecord record) =>
        record.Ja.Length > 0 && record.En.Length > 0 && record.JaLength >= 1 && record.Seconds > 0 && SpeechEnvelopeCodec.IsValidId(record.AudioKey);

    private static bool HasValidClip(string path) => File.Exists(path) && AudioDownloader.HasValidRiffSize(path);
}
