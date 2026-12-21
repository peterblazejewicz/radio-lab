// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The segment results that the running-order executor has received in one run, one slot per segment kind.</summary>
/// <param name="News">The news result; null until it arrives.</param>
/// <param name="Pairs">The pairs result; null until it arrives.</param>
/// <param name="Podcast">The podcast result; null until it arrives.</param>
internal sealed record Slots(SegmentResult? News, SegmentResult? Pairs, SegmentResult? Podcast)
{
    /// <summary>Gets the slots at the start of a run: all empty.</summary>
    public static Slots Empty { get; } = new(null, null, null);

    /// <summary>Gets a value indicating whether every slot is filled.</summary>
    public bool IsFull => this.News is not null && this.Pairs is not null && this.Podcast is not null;

    /// <summary>Puts a result into the slot of its kind.</summary>
    /// <param name="result">The result.</param>
    /// <returns>
    /// The slots with the result; null when that slot is already filled, so the first result of a kind wins, and null for a kind that
    /// has no slot.
    /// </returns>
    public Slots? Fill(SegmentResult result) => result.Kind switch
    {
        SegmentKind.News => this.News is null ? this with { News = result } : null,
        SegmentKind.Pairs => this.Pairs is null ? this with { Pairs = result } : null,
        SegmentKind.Podcast => this.Podcast is null ? this with { Podcast = result } : null,
        _ => null,
    };
}
