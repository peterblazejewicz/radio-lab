// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The running order of one programme.</summary>
/// <param name="ProgrammeId"><c>yyyy-MM-dd</c>, or <c>yyyy-MM-dd.&lt;n&gt;</c> for a development run.</param>
/// <param name="StartAt">The programme start.</param>
/// <param name="HardOutAt">The hard out; later than <paramref name="StartAt"/>.</param>
/// <param name="Entries">The entries; <c>index</c> 0..n-1 in play order.</param>
public sealed record RunningOrder(
    string ProgrammeId,
    DateTimeOffset StartAt,
    DateTimeOffset HardOutAt,
    IReadOnlyList<RunningOrderEntry> Entries);

/// <summary>One entry of a running order.</summary>
/// <param name="Index">0-based, unique.</param>
/// <param name="Unit">0 ident; 1 date line, attribution and first item; 2.. each further item; last: sign-off.</param>
/// <param name="Kind">The entry kind.</param>
/// <param name="AudioKey">64 lower-case hexadecimal characters; <c>audio/&lt;audio_key&gt;.wav</c> exists when written.</param>
/// <param name="Seconds">The audio length; greater than 0.</param>
/// <param name="GapAfter">The entry gap; 0 on the last entry.</param>
/// <param name="GainDb">The speech gain; at most 0.</param>
/// <param name="DisplayText">The spoken text.</param>
/// <param name="Credit">The source name on news entries; else null.</param>
/// <param name="RefIds">The item ids of a news item; empty otherwise.</param>
public sealed record RunningOrderEntry(
    int Index,
    int Unit,
    EntryKind Kind,
    string AudioKey,
    double Seconds,
    double GapAfter,
    double GainDb,
    string DisplayText,
    string? Credit,
    IReadOnlyList<string> RefIds);

/// <summary>The kind of a running-order entry, or <see cref="Programme"/> on a programme-level as-run record. On the wire each is its snake_case name.</summary>
public enum EntryKind
{
    /// <summary>The station ident.</summary>
    Ident,

    /// <summary>The date line.</summary>
    DateLine,

    /// <summary>The source attribution.</summary>
    Attribution,

    /// <summary>One news item.</summary>
    NewsItem,

    /// <summary>The sign-off.</summary>
    SignOff,

    /// <summary>The whole programme; as-run programme-level records only.</summary>
    Programme,

    /// <summary>The Japanese clip of a sentence pair.</summary>
    PairJapanese,

    /// <summary>The spoken English sentence of a sentence pair.</summary>
    PairEnglish,
}
