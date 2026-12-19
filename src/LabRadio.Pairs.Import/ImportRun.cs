// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Pairs.Import.Audio;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Pairs.Import.Exports;
using LabRadio.Pairs.Import.Fetch;
using LabRadio.Pairs.Import.Pool;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging;

namespace LabRadio.Pairs.Import;

/// <summary>
/// One import run with valid settings: the sweep, the exports and <c>ffmpeg -version</c>; a stored stop; the join, the pool refresh
/// and write; each stored source without its WAV normalised again with no request; robots.txt; then one unit of work per pair
/// without a stored clip; the end record. The pool is rewritten after each stored clip, so cancellation loses at most the clip in
/// flight.
/// </summary>
/// <param name="settings">The validated settings.</param>
/// <param name="ffmpeg">The loudness normalisation.</param>
/// <param name="http">The clip client.</param>
/// <param name="time">The clock.</param>
/// <param name="console">The console of the progress lines.</param>
/// <param name="logger">The logger of the start failures.</param>
internal sealed class ImportRun(ImportSettings settings, FfmpegLoudness ffmpeg, HttpClient http, TimeProvider time, TextWriter console, ILogger logger)
{
    private const string Interrupted = "interrupted";
    private const string HttpStatusReason = "http_status";

    private readonly ImportPaths _paths = new(settings.StateRoot);
    private readonly RunCounts _counts = new();

    /// <summary>Runs the import to its exit code.</summary>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        this.Sweep();
        ExportRows rows;
        try
        {
            rows = ExportReader.Read(this._paths.Exports);
        }
        catch (InvalidDataException ex)
        {
            logger.LogError("{Failure}", ex.Message);
            return ImportApp.ConfigurationError;
        }

        string? ffmpegVersion = await ffmpeg.VersionAsync(cancellationToken).ConfigureAwait(false);
        if (ffmpegVersion is null)
        {
            logger.LogError("{Key} does not run: ffmpeg -version did not start or exited with an error.", ImportSettings.FfmpegPathKey);
            return ImportApp.ConfigurationError;
        }

        ClipFetchStateStore store = new(this._paths, settings.ClipHost.Host.ToLowerInvariant());
        ClipFetchState state;
        try
        {
            state = await store.ReadAsync(time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            logger.LogError("The clip fetch state under import/fetch/ does not hold a complete state.");
            return ImportApp.ConfigurationError;
        }

        if (state.StopReason is { } stored)
        {
            logger.LogError("The clip source is stopped ({StopReason}); delete its fetch state to allow requests again.", stored);
            return ImportApp.SourceStopped;
        }

        JoinResult join = PairJoin.Join(rows);
        ImportLog log = new(this._paths.Log, time);
        string importVersion = Version(typeof(ImportRun).Assembly.GetName().Version);
        await log.RunStartedAsync(importVersion, ffmpegVersion, TextLicence.Source(rows.Cc0), join.Counts).ConfigureAwait(false);
        PoolStore pool = new(this._paths, settings.ClipHost);
        (this._counts.Kept, this._counts.Removed) = pool.Refresh(join.Pairs, logger);
        await pool.WriteAsync(CancellationToken.None).ConfigureAwait(false);

        List<JoinedPair> missing = [.. join.Pairs.Where(p => !pool.Contains(p.PairId))];
        List<JoinedPair> renormalise = [.. missing.Where(p => File.Exists(this._paths.Source(p.AudioId)))];
        List<JoinedPair> fetch = [.. missing.Except(renormalise)];
        JoinCounts counts = join.Counts;
        await console.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Join: {counts.JapaneseSentences} Japanese sentences, {counts.WithLicensedAudio} with a licensed recording, {counts.LinkedToEnglish} linked to English, {counts.WithinLength} within {PairRecord.LevelFilter} code points, {counts.Pairs} pairs; pool kept {this._counts.Kept}, removed {this._counts.Removed}; {missing.Count} clips to process.")).ConfigureAwait(false);

        ClipFetchPolicy policy = new(http, settings, store, state, time, log, console, logger);
        Progress progress = new(missing.Count, fetch.Count);
        string? stopReason;
        try
        {
            foreach (JoinedPair pair in renormalise)
            {
                await this.NormaliseAsync(pair, Record(pair), pool, log, policy, progress, cancellationToken).ConfigureAwait(false);
            }

            RobotsLogStatus robots = await policy.ReadRobotsAsync(cancellationToken).ConfigureAwait(false);
            await console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"robots.txt: {JsonNamingPolicy.SnakeCaseLower.ConvertName(robots.ToString())}; crawl delay {policy.Delay.TotalSeconds} s")).ConfigureAwait(false);
            if (policy.RunStop is null)
            {
                await this.FetchAllAsync(fetch, pool, log, policy, progress, cancellationToken).ConfigureAwait(false);
            }

            stopReason = policy.RunStop;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopReason = Interrupted;
        }
        finally
        {
            this.EmptyWork();
        }

        await log.RunEndedAsync(this._counts, policy.MinRequestGap, stopReason).ConfigureAwait(false);
        RunCounts c = this._counts;
        await console.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Run ended: stored {c.Stored}, dropped {c.Dropped}, failed {c.Failed}, kept {c.Kept}, added {c.Added}, removed {c.Removed}, pool {c.Kept + c.Added}; stop {stopReason ?? "none"}.")).ConfigureAwait(false);
        return stopReason switch
        {
            null => ImportApp.Success,
            StopReasons.Http403 or StopReasons.Http451 => ImportApp.SourceStopped,
            ClipFetchPolicy.RobotsUnreachable => ImportApp.RobotsUnreachable,
            _ => ImportApp.Interrupted,
        };
    }

    private static ClipRecord Record(JoinedPair pair) =>
        new(string.Empty, default, pair.AudioId, pair.PairId, ImportLog.Failed, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    private static string Version(Version? version) =>
        version is null ? "0.0.0" : string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");

    /// <summary>Fetches each pair's clip, one at a time; after a stop of the source the rest fail with no request.</summary>
    private async Task FetchAllAsync(List<JoinedPair> pairs, PoolStore pool, ImportLog log, ClipFetchPolicy policy, Progress progress, CancellationToken cancellationToken)
    {
        foreach (JoinedPair pair in pairs)
        {
            progress.FetchDone++;
            ClipRecord record = Record(pair);
            if (policy.RunStop is not null)
            {
                await this.FailAsync(record with { Reason = ClipFetchPolicy.SourceStopped }, log, policy, progress).ConfigureAwait(false);
                continue;
            }

            ClipFetch fetch = await policy.FetchAsync(pair.AudioId, cancellationToken).ConfigureAwait(false);
            if (fetch.Reason is not null && fetch.Reason == policy.RunStop)
            {
                // robots.txt, read again before this clip, ended the run: the pairs not reached get no record.
                return;
            }

            if (fetch.Hops is not null)
            {
                progress.Requested++;
            }

            record = record with { HttpStatus = fetch.HttpStatus, ContentType = fetch.ContentType, FinalHost = fetch.FinalHost, Hops = fetch.Hops };
            if (fetch.Body is not { } body)
            {
                await this.FailAsync(record with { Reason = fetch.Reason }, log, policy, progress).ConfigureAwait(false);
                continue;
            }

            await AtomicFile.WriteAsync(this._paths.Source(pair.AudioId), (stream, token) => stream.WriteAsync(body, token).AsTask(), CancellationToken.None).ConfigureAwait(false);
            await this.NormaliseAsync(pair, record with { Bytes = body.Length }, pool, log, policy, progress, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task FailAsync(ClipRecord record, ImportLog log, ClipFetchPolicy policy, Progress progress)
    {
        this._counts.Failed++;
        await log.ClipAsync(record).ConfigureAwait(false);
        string status = record.Reason == HttpStatusReason && record.HttpStatus is { } code ? string.Create(CultureInfo.InvariantCulture, $" {code}") : string.Empty;
        TimeSpan backoff = policy.BackoffUntil is { } until ? until - time.GetUtcNow() : TimeSpan.Zero;
        string wait = backoff > TimeSpan.Zero && record.Reason != ClipFetchPolicy.SourceStopped ? string.Create(CultureInfo.InvariantCulture, $"; backoff {backoff.TotalSeconds:0} s") : string.Empty;
        await this.ProgressAsync(progress, record, $"failed ({record.Reason}{status}){wait}").ConfigureAwait(false);
    }

    /// <summary>Normalises a stored source; a passing WAV enters <c>audio/</c> under its SHA-256 and the pool is rewritten.</summary>
    private async Task NormaliseAsync(JoinedPair pair, ClipRecord record, PoolStore pool, ImportLog log, ClipFetchPolicy policy, Progress progress, CancellationToken cancellationToken)
    {
        Normalisation result = await ffmpeg.NormaliseAsync(this._paths.Source(pair.AudioId), cancellationToken).ConfigureAwait(false);
        record = record with
        {
            SourceChannels = result.SourceChannels,
            SourceRate = result.SourceRate,
            Before = result.Before,
            After = result.After,
            GainDb = result.GainDb,
        };
        if (result is not { Reason: null, Wav: { } wav, Seconds: { } seconds, After: { } after, Before: { } before })
        {
            this._counts.Dropped++;
            bool failedStep = result.Reason == FfmpegLoudness.MeasureFailed;
            await log.ClipAsync(record with { Result = ImportLog.Dropped, Reason = result.Reason, StderrTail = failedStep ? result.StderrTail ?? string.Empty : null }).ConfigureAwait(false);
            string afterText = result.After is { } measured ? string.Create(CultureInfo.InvariantCulture, $", after {measured.ILufs:0.0} LUFS") : string.Empty;
            await this.ProgressAsync(progress, record, $"dropped ({result.Reason}){afterText}").ConfigureAwait(false);
            this.EmptyWork();
            return;
        }

        string audioKey = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(wav, CancellationToken.None).ConfigureAwait(false)));
        Directory.CreateDirectory(this._paths.Audio);
        File.Move(wav, this._paths.Wav(audioKey), overwrite: true);
        await pool.AddAsync(pool.Create(pair, audioKey, seconds, after.ILufs, after.TpDbtp), CancellationToken.None).ConfigureAwait(false);
        this._counts.Stored++;
        this._counts.Added++;
        await log.ClipAsync(record with { Result = ImportLog.Stored, Seconds = seconds, AudioKey = audioKey }).ConfigureAwait(false);
        TimeSpan left = policy.Delay * progress.FetchLeft * progress.RequestsPerClip(policy.ClipRequests);
        await this.ProgressAsync(
            progress,
            record,
            string.Create(
                CultureInfo.InvariantCulture,
                $"stored, {before.ILufs:0.0} -> {after.ILufs:0.0} LUFS, TP {after.TpDbtp:0.0} dBTP; next request {policy.NextRequestAt.UtcDateTime:HH:mm:ss}Z; about {(int)left.TotalHours} h {left.Minutes} min left")).ConfigureAwait(false);
        this.EmptyWork();
    }

    private Task ProgressAsync(Progress progress, ClipRecord record, string text)
    {
        progress.Done++;
        return console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"[{progress.Done}/{progress.Total}] audio {record.AudioId}: {text}"));
    }

    /// <summary>Deletes the files that cut writes and downloads left, and empties the work folder.</summary>
    private void Sweep()
    {
        AtomicFile.DeleteTempFiles(this._paths.Root);
        foreach (string part in Directory.EnumerateFiles(this._paths.Root, "*" + ImportPaths.PartExtension, SearchOption.AllDirectories))
        {
            File.Delete(part);
        }

        this.EmptyWork();
    }

    private void EmptyWork()
    {
        if (Directory.Exists(this._paths.Work))
        {
            Directory.Delete(this._paths.Work, recursive: true);
            Directory.CreateDirectory(this._paths.Work);
        }
    }

    /// <summary>The progress of a run: the units of work done, and the clips to fetch and requested, for the estimate of the time left.</summary>
    /// <param name="total">The units of work.</param>
    /// <param name="toFetch">The clips to fetch.</param>
    private sealed class Progress(int total, int toFetch)
    {
        public int Total { get; } = total;

        public int Done { get; set; }

        public int FetchDone { get; set; }

        public int Requested { get; set; }

        public int FetchLeft => toFetch - this.FetchDone;

        public double RequestsPerClip(int clipRequests) => this.Requested == 0 ? 1 : (double)clipRequests / this.Requested;
    }
}
