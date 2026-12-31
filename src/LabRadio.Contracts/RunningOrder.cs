// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>The running order of one programme.</summary>
/// <param name="ProgrammeId"><c>yyyy-MM-dd</c>, or <c>yyyy-MM-dd.&lt;n&gt;</c> for a development run.</param>
/// <param name="StartAt">The programme start.</param>
/// <param name="HardOutAt">The hard out; later than <paramref name="StartAt"/>.</param>
/// <param name="Entries">The entries in play order; <c>index</c> counts from 0, in a fill order from <see cref="FillIndexBase"/>.</param>
public sealed record RunningOrder(
    string ProgrammeId,
    DateTimeOffset StartAt,
    DateTimeOffset HardOutAt,
    IReadOnlyList<RunningOrderEntry> Entries)
{
    /// <summary>The first <c>index</c> and <c>unit</c> of a fill order, above those of every planned entry.</summary>
    public const int FillIndexBase = 100_000;
}

/// <summary>One entry of a running order.</summary>
/// <param name="Index">Unique in the block; 0-based, from <see cref="RunningOrder.FillIndexBase"/> in a fill order.</param>
/// <param name="Unit">0 ident; then the news units, the pairs unit and the podcast unit that are present, each in order; last: sign-off.</param>
/// <param name="Kind">The entry kind.</param>
/// <param name="AudioKey">64 lower-case hexadecimal characters; <c>audio/&lt;audio_key&gt;.wav</c> exists when written, <c>episodes/&lt;audio_key&gt;.mp3</c> for an <c>episode</c> entry, or <c>stories/audio/&lt;audio_key&gt;.wav</c> for a <c>story</c> entry.</param>
/// <param name="Seconds">The audio length; greater than 0.</param>
/// <param name="GapAfter">The entry gap; 0 on the last entry.</param>
/// <param name="GainDb">The speech gain; at most 0.</param>
/// <param name="DisplayText">The spoken text.</param>
/// <param name="Credit">The source name on news entries, the credit line on pair, episode and story entries; else null.</param>
/// <param name="RefIds">The item id of a news item, the pair id of a pair entry, the episode id of an episode or the story id of a story; empty otherwise.</param>
/// <param name="PublisherLink">The link to the publisher on an <c>episode</c> entry, to the source on a <c>story</c> entry; else null and absent on the wire.</param>
/// <param name="FeedId">The feed id of the show on an <c>episode</c> entry; else null and absent on the wire.</param>
/// <param name="Replay">True on an <c>episode</c> entry whose episode has aired before; else false and absent on the wire.</param>
/// <param name="Fill">True on every entry of a fill piece; else false and absent on the wire.</param>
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
    IReadOnlyList<string> RefIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublisherLink = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FeedId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Replay = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Fill = false);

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

    /// <summary>A spoken link phrase that leads into a unit.</summary>
    Link,

    /// <summary>A podcast episode.</summary>
    Episode,

    /// <summary>A recorded story.</summary>
    Story,
}
