// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>The blocks of a broadcast day, from the timetable and the clock.</summary>
/// <param name="settings">The timetable.</param>
/// <param name="clock">The programme clock.</param>
internal sealed class Timetable(IOptions<TimetableSettings> settings, ProgrammeClock clock)
{
    /// <summary>Gets a value indicating whether nothing is ever scheduled.</summary>
    public bool IsEmpty => settings.Value.Entries.Count == 0;

    /// <summary>
    /// The blocks of a local day in the order of air. When the clock skips an hour, a start inside it moves to a later local time; a block
    /// that then does not start before the next one has no time on that day and is left out.
    /// </summary>
    /// <param name="day">The local date.</param>
    /// <returns>The blocks; empty when nothing is scheduled.</returns>
    public IReadOnlyList<Block> BlocksOf(DateOnly day)
    {
        List<Block> blocks = [];
        DateTimeOffset end = clock.Day(day).HardOutAt;
        foreach (TimetableEntry entry in settings.Value.Entries.Reverse())
        {
            DateTimeOffset start = clock.ToUtc(day, entry.Start);
            if (start < end)
            {
                blocks.Add(new Block(
                    ProgrammeIds.Block(day, entry.Start),
                    day,
                    start,
                    end,
                    entry.News,
                    entry.Pairs,
                    entry.Shows,
                    entry.Repeats is { } source ? ProgrammeIds.Block(day, source) : null,
                    Last: blocks.Count == 0));
                end = start;
            }
        }

        blocks.Reverse();
        return blocks;
    }

    /// <summary>The blocks that have not passed at a moment: those of its local day, then those of the next day.</summary>
    /// <param name="now">The moment.</param>
    /// <returns>The blocks in the order of air, the one of now first; empty when nothing is scheduled.</returns>
    public IReadOnlyList<Block> BlocksFrom(DateTimeOffset now)
    {
        DateOnly today = clock.LocalDay(now);
        return [.. this.BlocksOf(today).Concat(this.BlocksOf(today.AddDays(1))).Where(b => b.End > now)];
    }
}
