// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The result of one segment run.</summary>
/// <param name="Kind">The segment kind.</param>
/// <param name="Status">Ready, fallback or omitted.</param>
/// <param name="Reason">Null when ready; else the segment failure.</param>
/// <param name="Entries">Ready and fallback: date line, attribution, 1–5 items; omitted: empty.</param>
public sealed record SegmentResult(
    SegmentKind Kind,
    SegmentStatus Status,
    SegmentReason? Reason,
    IReadOnlyList<SegmentEntry> Entries);

/// <summary>One spoken entry of a segment.</summary>
/// <param name="Kind"><c>date_line</c>, <c>attribution</c> or <c>news_item</c>.</param>
/// <param name="AudioKey">64 lower-case hexadecimal characters.</param>
/// <param name="Seconds">The audio length; greater than 0.</param>
/// <param name="DisplayText">The spoken text.</param>
/// <param name="Credit">The source name on news entries; else null.</param>
/// <param name="RefIds">The item id of a news item; empty otherwise.</param>
public sealed record SegmentEntry(
    EntryKind Kind,
    string AudioKey,
    double Seconds,
    string DisplayText,
    string? Credit,
    IReadOnlyList<string> RefIds);

/// <summary>The segment kind. On the wire each is its snake_case name.</summary>
public enum SegmentKind
{
    /// <summary>The news segment.</summary>
    News,

    /// <summary>The Japanese sentence pairs segment.</summary>
    Pairs,
}

/// <summary>The segment status. On the wire each is its snake_case name.</summary>
public enum SegmentStatus
{
    /// <summary>Fresh news with at least one item.</summary>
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

    /// <summary>The news budget ended before an item was ready.</summary>
    BudgetExhausted,

    /// <summary>An executor failed.</summary>
    ExecutorFailed,

    /// <summary>The pair pool is missing, unreadable or holds no readable record.</summary>
    PoolUnavailable,

    /// <summary>No readable pool record is a candidate.</summary>
    NoCandidates,

    /// <summary>An English sentence of a chosen pair could not be spoken.</summary>
    EnglishFailed,
}
