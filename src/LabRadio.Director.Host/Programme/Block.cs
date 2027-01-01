// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Programme;

/// <summary>One block of a broadcast day.</summary>
/// <param name="Id">The id, <c>yyyy-MM-ddTHHmm</c>: the broadcast day and the start that the timetable gives.</param>
/// <param name="BroadcastDay">The local date of the on-air hours.</param>
/// <param name="PlannedStart">The planned start.</param>
/// <param name="End">The planned start of the next block of the day, or the end of the on-air hours: the hard out of the block.</param>
/// <param name="News">Whether the block has news.</param>
/// <param name="Pairs">Whether the block has sentence pairs.</param>
/// <param name="Shows">The feed ids of the shows that the block takes episodes from; empty for a repeat.</param>
/// <param name="Repeats">The id of the block of the same day whose episodes this one repeats; null for a block with shows of its own.</param>
/// <param name="Last">Whether the block is the last one of the day.</param>
internal sealed record Block(
    string Id,
    DateOnly BroadcastDay,
    DateTimeOffset PlannedStart,
    DateTimeOffset End,
    bool News,
    bool Pairs,
    IReadOnlyList<string> Shows,
    string? Repeats,
    bool Last);
