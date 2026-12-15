// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// The fit check of a unit (FR-029; research.md R21 step 3): for each entry, its play limit (lead-in when due + seconds + the play
/// margin) plus its <c>gap_after</c>; the unit plays only when now + that sum ≤ <c>hard_out_at</c>, so no entry ends after the hard out.
/// </summary>
internal static class UnitFit
{
    /// <summary>Gets the time a unit may take: the sum of each entry's play limit and gap.</summary>
    /// <param name="entries">The entries of the unit, in play order.</param>
    /// <param name="leadInDue">Whether the lead-in is due before the first entry.</param>
    /// <param name="leadIn">The lead-in length.</param>
    /// <param name="margin">The play margin.</param>
    /// <param name="idleGapLimit">The idle gap from which a later entry's lead-in is due (0: before every entry).</param>
    /// <returns>The length.</returns>
    public static TimeSpan Length(IEnumerable<RunningOrderEntry> entries, bool leadInDue, TimeSpan leadIn, TimeSpan margin, TimeSpan idleGapLimit)
    {
        ArgumentNullException.ThrowIfNull(entries);
        TimeSpan length = TimeSpan.Zero;
        bool due = leadInDue;
        foreach (RunningOrderEntry entry in entries)
        {
            TimeSpan gap = TimeSpan.FromSeconds(entry.GapAfter);
            length += (due ? leadIn : TimeSpan.Zero) + TimeSpan.FromSeconds(entry.Seconds) + margin + gap;
            due = gap >= idleGapLimit;
        }

        return length;
    }

    /// <summary>Gets whether a unit that starts now ends by the hard out.</summary>
    /// <param name="now">The current time.</param>
    /// <param name="hardOutAt">The hard out.</param>
    /// <param name="entries">The entries of the unit, in play order.</param>
    /// <param name="leadInDue">Whether the lead-in is due before the first entry.</param>
    /// <param name="leadIn">The lead-in length.</param>
    /// <param name="margin">The play margin.</param>
    /// <param name="idleGapLimit">The idle gap from which a later entry's lead-in is due.</param>
    /// <returns>True when now + <see cref="Length"/> ≤ <paramref name="hardOutAt"/>.</returns>
    public static bool Fits(DateTimeOffset now, DateTimeOffset hardOutAt, IEnumerable<RunningOrderEntry> entries, bool leadInDue, TimeSpan leadIn, TimeSpan margin, TimeSpan idleGapLimit) =>
        now + Length(entries, leadInDue, leadIn, margin, idleGapLimit) <= hardOutAt;
}
