// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Tests.Support;

/// <summary>The bulletin invariant of SC-004, called by every test that builds a bulletin.</summary>
internal static class BulletinInvariant
{
    /// <summary>Asserts at most 5 news items and summed seconds plus gaps under 60 s, in exact integer ticks.</summary>
    /// <param name="entries">The news segment entries.</param>
    /// <param name="entryGap">The entry gap.</param>
    public static void Holds(IReadOnlyList<SegmentEntry> entries, TimeSpan entryGap)
    {
        ArgumentNullException.ThrowIfNull(entries);
        long ticks = entries.Sum(e => TimeSpan.FromSeconds(e.Seconds).Ticks + entryGap.Ticks);
        Assert.InRange(entries.Count(e => e.Kind == EntryKind.NewsItem), 0, NewsExecutor.MaxItems);
        Assert.True(ticks < NewsExecutor.BulletinLimit.Ticks, $"The bulletin lasts {ticks} ticks; the limit is {NewsExecutor.BulletinLimit.Ticks}.");
    }
}
