// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>The result of one segment run.</summary>
/// <param name="Kind">The segment kind.</param>
/// <param name="Status">Ready, fallback or omitted.</param>
/// <param name="Reason">Null when ready; else the segment failure.</param>
/// <param name="Entries">News ready and fallback: date line, attribution, 1–5 items; pairs ready: pair entries; podcast ready: one entry for each episode, in the order of air; omitted: empty.</param>
public sealed record SegmentResult(
    SegmentKind Kind,
    SegmentStatus Status,
    SegmentReason? Reason,
    IReadOnlyList<SegmentEntry> Entries);

/// <summary>One spoken entry of a segment.</summary>
/// <param name="Kind">A news entry (<c>date_line</c>, <c>attribution</c> or <c>news_item</c>), a pair entry or <c>episode</c>.</param>
/// <param name="AudioKey">64 lower-case hexadecimal characters; for an <c>episode</c> the SHA-256 of the stored file.</param>
/// <param name="Seconds">The audio length; greater than 0.</param>
/// <param name="DisplayText">The spoken text.</param>
/// <param name="Credit">The source name on news entries, the credit line on pair and episode entries; else null.</param>
/// <param name="RefIds">The item id of a news item, the pair id of a pair entry or the episode id of an episode; empty otherwise.</param>
/// <param name="PublisherLink">The link to the publisher on an <c>episode</c> entry; else null and absent on the wire.</param>
/// <param name="FeedId">The feed id of the show on an <c>episode</c> entry; else null and absent on the wire.</param>
/// <param name="Replay">True on an <c>episode</c> entry whose episode has aired before; else false and absent on the wire.</param>
public sealed record SegmentEntry(
    EntryKind Kind,
    string AudioKey,
    double Seconds,
    string DisplayText,
    string? Credit,
    IReadOnlyList<string> RefIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublisherLink = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FeedId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Replay = false);

/// <summary>The segment kind. On the wire each is its snake_case name.</summary>
public enum SegmentKind
{
    /// <summary>The news segment.</summary>
    News,

    /// <summary>The Japanese sentence pairs segment.</summary>
    Pairs,

    /// <summary>The podcast segment: the episodes of the programme.</summary>
    Podcast,
}

/// <summary>The segment status. On the wire each is its snake_case name.</summary>
public enum SegmentStatus
{
    /// <summary>Fresh content: a news bulletin with at least one item, pairs, or at least one podcast episode.</summary>
    Ready,

    /// <summary>The last good bulletin.</summary>
    Fallback,

    /// <summary>No segment.</summary>
    Omitted,
}

/// <summary>The segment failure of a segment that is not ready. On the wire each is its snake_case name.</summary>
public enum SegmentReason
{
    /// <summary>The speech agent is not reachable.</summary>
    SpeechUnavailable,

    /// <summary>The writer is not healthy.</summary>
    WriterUnavailable,

    /// <summary>A continuity line could not be spoken.</summary>
    ContinuityFailed,

    /// <summary>No feed item is eligible.</summary>
    NoItems,

    /// <summary>The gate dropped every item.</summary>
    AllItemsDropped,

    /// <summary>The budget of the segment ended before its content was ready.</summary>
    BudgetExhausted,

    /// <summary>An executor failed.</summary>
    ExecutorFailed,

    /// <summary>The pair pool is missing, unreadable or holds no readable record.</summary>
    PoolUnavailable,

    /// <summary>No readable pool record is a candidate.</summary>
    NoCandidates,

    /// <summary>An English sentence of a chosen pair could not be spoken.</summary>
    EnglishFailed,

    /// <summary>The podcast has no episode to air: none is eligible, or the episode store is unreadable.</summary>
    NoEpisode,

    /// <summary>The episode does not fit the time left before the hard out.</summary>
    EpisodeTooLong,

    /// <summary>The enclosure host is stopped, so no request is sent.</summary>
    SourceStopped,

    /// <summary>The episode download did not end with a stored file.</summary>
    DownloadFailed,

    /// <summary>The downloaded episode cannot be measured, the stored file is damaged, or the meter is not available.</summary>
    EpisodeUnreadable,

    /// <summary>The programme does not have this part.</summary>
    NotPlanned,
}
