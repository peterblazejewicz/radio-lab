// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;
using LabRadio.Pairs.Import.Exports;
using LabRadio.Shared.Storage;

namespace LabRadio.Pairs.Import;

/// <summary>A loudness measure.</summary>
/// <param name="ILufs">The integrated loudness in LUFS.</param>
/// <param name="TpDbtp">The true peak in dBTP.</param>
internal sealed record Measure(double ILufs, double TpDbtp);

/// <summary>The status of a <c>robots</c> record: the class of the robots.txt reply, a server error split by whether the stored read is in use.</summary>
internal enum RobotsLogStatus
{
    /// <summary>A 2xx: its body gives the rules.</summary>
    Rules,

    /// <summary>A 4xx other than 403, 429 and 451: no robots.txt, nothing restricted.</summary>
    Unavailable,

    /// <summary>A 403 or 451: the source stops.</summary>
    Stopped,

    /// <summary>A 429 or 5xx with no fetch allowed.</summary>
    ServerError,

    /// <summary>A 429 or 5xx with the last good read in use.</summary>
    StoredRules,

    /// <summary>A timeout, a transport error, a refused or over-limit redirect, a body over the cap, or any other status.</summary>
    Unreachable,
}

/// <summary>The <c>clip</c> record of one unit of work; the fields that do not apply are null.</summary>
/// <param name="Event">The event name.</param>
/// <param name="At">The end of the unit of work.</param>
/// <param name="AudioId">The audio id.</param>
/// <param name="PairId">The pair id.</param>
/// <param name="Result">The result: <c>stored</c>, <c>dropped</c> or <c>failed</c>.</param>
/// <param name="Reason">The reason of a drop or a failure; null when stored.</param>
/// <param name="HttpStatus">The status of the last answer.</param>
/// <param name="ContentType">The media type of the last answer.</param>
/// <param name="FinalHost">The host of the last request.</param>
/// <param name="Hops">The redirects followed.</param>
/// <param name="Bytes">The bytes of the clip body.</param>
/// <param name="SourceChannels">The channels of the decoded source.</param>
/// <param name="SourceRate">The sample rate of the decoded source.</param>
/// <param name="Before">The measure before the gain.</param>
/// <param name="After">The measure after the gain.</param>
/// <param name="GainDb">The gain in dB.</param>
/// <param name="Seconds">The length of the normalised WAV.</param>
/// <param name="AudioKey">The SHA-256 of the normalised WAV.</param>
/// <param name="StderrTail">The redacted tail of the standard error of a failed FFmpeg step; written only for <c>measure_failed</c>.</param>
internal sealed record ClipRecord(
    string Event,
    DateTimeOffset At,
    long AudioId,
    long PairId,
    string Result,
    string? Reason,
    int? HttpStatus,
    string? ContentType,
    string? FinalHost,
    int? Hops,
    int? Bytes,
    int? SourceChannels,
    int? SourceRate,
    Measure? Before,
    Measure? After,
    double? GainDb,
    double? Seconds,
    string? AudioKey,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StderrTail);

/// <summary>The <c>story</c> record of one entry of the story list; the fields that do not apply are null.</summary>
/// <param name="Event">The event name.</param>
/// <param name="At">The end of the work on the story.</param>
/// <param name="StoryId">The id of the story, or its place in the list when it has none.</param>
/// <param name="Result">The result: <c>stored</c> or <c>left_out</c>.</param>
/// <param name="Reason">The reason why it was left out; null when stored.</param>
/// <param name="HttpStatus">The status of the last answer of a request that failed.</param>
/// <param name="FinalHost">The host of the last request of a request that failed.</param>
/// <param name="Before">The measure before the gain.</param>
/// <param name="After">The measure after the gain.</param>
/// <param name="GainDb">The gain in dB.</param>
/// <param name="Seconds">The length of the normalised WAV.</param>
/// <param name="AudioKey">The SHA-256 of the normalised WAV.</param>
/// <param name="StderrTail">The redacted tail of the standard error of a failed FFmpeg step.</param>
internal sealed record StoryLogRecord(
    string Event,
    DateTimeOffset At,
    string StoryId,
    string Result,
    string? Reason,
    int? HttpStatus = null,
    string? FinalHost = null,
    Measure? Before = null,
    Measure? After = null,
    double? GainDb = null,
    double? Seconds = null,
    string? AudioKey = null,
    string? StderrTail = null);

/// <summary>The versions of everything that decides the readings of a sentence.</summary>
/// <param name="Analyser">The assembly version of the analyser package.</param>
/// <param name="Dictionary">The SHA-256 of the words of the dictionary.</param>
/// <param name="Rules">The version of the rules in code.</param>
/// <param name="Prompt">The SHA-256 of the instruction of the model.</param>
/// <param name="Model">The name of the model.</param>
internal sealed record ReadingVersions(string Analyser, string Dictionary, int Rules, string Prompt, string Model);

/// <summary>A word with a kanji that has no reading.</summary>
/// <param name="Start">The UTF-16 index of the word in the sentence.</param>
/// <param name="Word">The word as it stands in the sentence.</param>
/// <param name="Reason">Why it has none.</param>
internal sealed record WordWithoutReading(int Start, string Word, string Reason);

/// <summary>The <c>readings</c> record of one finished sentence.</summary>
/// <param name="Event">The event name.</param>
/// <param name="At">The time after the pool write.</param>
/// <param name="PairId">The pair id.</param>
/// <param name="Versions">The versions that gave the readings.</param>
/// <param name="Without">The words without a reading, in order.</param>
internal sealed record ReadingsRecord(string Event, DateTimeOffset At, long PairId, ReadingVersions Versions, IReadOnlyList<WordWithoutReading> Without);

/// <summary>
/// The import log, <c>import/import-log.jsonl</c>: one JSON object and <c>\n</c> per record, flushed; one writer. The records hold
/// ids, paths of the audio hosts, statuses and measures, and those of the readings also versions and single words of a sentence.
/// </summary>
/// <param name="path">The log file.</param>
/// <param name="time">The clock of the record times.</param>
internal sealed class ImportLog(string path, TimeProvider time)
{
    /// <summary>The event name of the record of one clip.</summary>
    public const string ClipEvent = "clip";

    /// <summary>The result of a clip whose WAV entered the pool, and of a story whose WAV entered the list.</summary>
    public const string Stored = "stored";

    /// <summary>The result of a clip that the normalisation left out.</summary>
    public const string Dropped = "dropped";

    /// <summary>The result of a clip that was not fetched.</summary>
    public const string Failed = "failed";

    /// <summary>The result of a story that did not enter the list.</summary>
    public const string LeftOut = "left_out";

    /// <summary>Appends <c>run_started</c>.</summary>
    /// <param name="importVersion">The import version.</param>
    /// <param name="ffmpegVersion">The first line of <c>ffmpeg -version</c>.</param>
    /// <param name="textLicenceSource">The text licence source, or null for the stories.</param>
    /// <param name="joinCounts">The join counts, or null for the stories.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task RunStartedAsync(string importVersion, string ffmpegVersion, string? textLicenceSource, JoinCounts? joinCounts) =>
        this.AppendAsync(new RunStartedRecord("run_started", time.GetUtcNow(), importVersion, ffmpegVersion, textLicenceSource, joinCounts));

    /// <summary>Appends <c>robots</c>.</summary>
    /// <param name="status">The read status.</param>
    /// <param name="httpStatus">The status of the last answer, or null when none arrived.</param>
    /// <param name="crawlDelay">The crawl delay after the floor.</param>
    /// <param name="goodReadAt">The time of the stored read in use, or null unless the stored rules apply.</param>
    /// <param name="failedAt">The time of the first server error since the last good read, or null.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task RobotsAsync(RobotsLogStatus status, int? httpStatus, TimeSpan crawlDelay, DateTimeOffset? goodReadAt, DateTimeOffset? failedAt) =>
        this.AppendAsync(new RobotsRecord("robots", time.GetUtcNow(), status, httpStatus, crawlDelay.TotalSeconds, goodReadAt, failedAt));

    /// <summary>Appends <c>robots_review</c>, before a request for audio under the stored rules.</summary>
    /// <param name="path">The path of the audio.</param>
    /// <param name="goodReadAt">The time of the stored read in use.</param>
    /// <param name="failedAt">The time of the first server error since that read.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task RobotsReviewAsync(string path, DateTimeOffset goodReadAt, DateTimeOffset? failedAt) =>
        this.AppendAsync(new RobotsReviewRecord("robots_review", time.GetUtcNow(), path, goodReadAt, failedAt));

    /// <summary>Appends <c>request</c>.</summary>
    /// <param name="start">The request start.</param>
    /// <param name="pathAndQuery">The path and query.</param>
    /// <param name="kind">The kind: <c>robots</c>, <c>clip</c>, <c>story</c> or <c>redirect</c>.</param>
    /// <param name="status">The status of the answer, or null.</param>
    /// <param name="end">The request end.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task RequestAsync(DateTimeOffset start, string pathAndQuery, string kind, int? status, DateTimeOffset end) =>
        this.AppendAsync(new RequestRecord("request", start, pathAndQuery, kind, status, end));

    /// <summary>Appends <c>clip</c>.</summary>
    /// <param name="record">The record; its event and time are set here.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task ClipAsync(ClipRecord record) => this.AppendAsync(record with { Event = ClipEvent, At = time.GetUtcNow() });

    /// <summary>Appends <c>story</c>.</summary>
    /// <param name="record">The record; its event and time are set here.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task StoryAsync(StoryLogRecord record) => this.AppendAsync(record with { Event = "story", At = time.GetUtcNow() });

    /// <summary>Appends <c>readings</c>.</summary>
    /// <param name="pairId">The pair id.</param>
    /// <param name="versions">The versions that gave the readings.</param>
    /// <param name="without">The words without a reading, in order.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task ReadingsAsync(long pairId, ReadingVersions versions, IReadOnlyList<WordWithoutReading> without) =>
        this.AppendAsync(new ReadingsRecord("readings", time.GetUtcNow(), pairId, versions, without));

    /// <summary>Appends <c>run_ended</c>.</summary>
    /// <param name="counts">The counts of the run.</param>
    /// <param name="minRequestGap">The smallest gap between request starts, or null with fewer than 2 requests.</param>
    /// <param name="stopReason">The stop reason, or null.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public Task RunEndedAsync(RunCounts counts, TimeSpan? minRequestGap, string? stopReason) =>
        this.AppendAsync(new RunEndedRecord(
            "run_ended",
            time.GetUtcNow(),
            counts.Stored,
            counts.Dropped,
            counts.Failed,
            counts.Kept,
            counts.Added,
            counts.Removed,
            counts.Kept + counts.Added,
            minRequestGap?.TotalSeconds,
            stopReason));

    private Task AppendAsync<T>(T record) => JsonLines.AppendAsync(path, record, CancellationToken.None);

    private sealed record RunStartedRecord(string Event, DateTimeOffset At, string ImportVersion, string FfmpegVersion, string? TextLicenceSource, JoinCounts? JoinCounts);

    private sealed record RobotsRecord(string Event, DateTimeOffset At, RobotsLogStatus Status, int? HttpStatus, double CrawlDelay, DateTimeOffset? GoodReadAt, DateTimeOffset? RobotsFailedAt);

    private sealed record RobotsReviewRecord(string Event, DateTimeOffset At, string Path, DateTimeOffset GoodReadAt, DateTimeOffset? RobotsFailedAt);

    private sealed record RequestRecord(string Event, DateTimeOffset At, string Path, string Kind, int? Status, DateTimeOffset EndedAt);

    private sealed record RunEndedRecord(
        string Event,
        DateTimeOffset At,
        int Stored,
        int Dropped,
        int Failed,
        int Kept,
        int Added,
        int Removed,
        int PoolSize,
        double? MinRequestGap,
        string? StopReason);
}

/// <summary>The per-run counts of <c>run_ended</c>.</summary>
internal sealed class RunCounts
{
    /// <summary>Gets or sets the clips stored.</summary>
    public int Stored { get; set; }

    /// <summary>Gets or sets the clips dropped.</summary>
    public int Dropped { get; set; }

    /// <summary>Gets or sets the clips failed.</summary>
    public int Failed { get; set; }

    /// <summary>Gets or sets the pool records kept from the stored pool.</summary>
    public int Kept { get; set; }

    /// <summary>Gets or sets the pool records added.</summary>
    public int Added { get; set; }

    /// <summary>Gets or sets the pool records removed.</summary>
    public int Removed { get; set; }
}
