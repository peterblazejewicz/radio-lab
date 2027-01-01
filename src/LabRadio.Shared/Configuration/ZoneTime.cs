// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Configuration;

/// <summary>The instant of a configured local time. A local time in a daylight-saving gap moves forward by the gap; one in an overlap takes its first occurrence.</summary>
public static class ZoneTime
{
    /// <summary>Converts a local date and time in a zone to UTC.</summary>
    /// <param name="zone">The time zone.</param>
    /// <param name="localDay">The local date.</param>
    /// <param name="localTime">The local time.</param>
    /// <returns>The instant.</returns>
    public static DateTimeOffset ToUtc(TimeZoneInfo zone, DateOnly localDay, TimeOnly localTime)
    {
        ArgumentNullException.ThrowIfNull(zone);

        DateTime local = localDay.ToDateTime(localTime, DateTimeKind.Unspecified);
        TimeSpan offset;
        if (!zone.IsAmbiguousTime(local) && !zone.IsInvalidTime(local))
        {
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        }

        if (zone.IsAmbiguousTime(local))
        {
            // The larger offset gives the earlier instant: the first occurrence.
            offset = zone.GetAmbiguousTimeOffsets(local).Max();
        }
        else
        {
            // Around a gap one guess gives the offset after it and the other the offset before it; the offset before it (the smaller
            // one) reads the local time as an instant one gap later, so the time moves forward by the gap.
            TimeSpan first = zone.GetUtcOffset(new DateTimeOffset(local, zone.BaseUtcOffset));
            TimeSpan second = zone.GetUtcOffset(new DateTimeOffset(local, first));
            offset = first < second ? first : second;
        }

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
