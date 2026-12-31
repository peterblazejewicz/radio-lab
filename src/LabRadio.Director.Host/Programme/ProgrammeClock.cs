// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Programme;

/// <summary>The UTC times of the on-air hours of one local day.</summary>
/// <param name="OnAirStartAt">The start of the on-air hours, also that of the first block.</param>
/// <param name="HardOutAt">The end of the on-air hours: the hard out of the last block.</param>
internal sealed record ProgrammeDay(DateTimeOffset OnAirStartAt, DateTimeOffset HardOutAt);

/// <summary>
/// The programme clock: converts local times to UTC in <c>Programme:TimeZone</c>. A local time in a daylight-saving gap moves forward by
/// the gap; one in an overlap takes its first occurrence.
/// </summary>
/// <param name="settings">The programme settings.</param>
internal sealed class ProgrammeClock(IOptions<ProgrammeSettings> settings)
{
    private readonly ProgrammeSettings _settings = settings.Value;

    /// <summary>The local date of an instant in the programme zone.</summary>
    /// <param name="now">The instant.</param>
    /// <returns>The local date.</returns>
    public DateOnly LocalDay(DateTimeOffset now) => DateOnly.FromDateTime(this.LocalTime(now));

    /// <summary>The local date and time of an instant in the programme zone.</summary>
    /// <param name="at">The instant.</param>
    /// <returns>The local date and time.</returns>
    public DateTime LocalTime(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, this._settings.TimeZone).DateTime;

    /// <summary>The UTC times of the on-air hours of a local day.</summary>
    /// <param name="localDay">The local date.</param>
    /// <returns>The day.</returns>
    public ProgrammeDay Day(DateOnly localDay) =>
        new(this.ToUtc(localDay, this._settings.OnAirStart), this.ToUtc(localDay, this._settings.OnAirEnd));

    /// <summary>Converts a local date and time in the programme zone to UTC; a gap moves forward, an overlap takes its first occurrence.</summary>
    /// <param name="localDay">The local date.</param>
    /// <param name="localTime">The local time.</param>
    /// <returns>The instant.</returns>
    public DateTimeOffset ToUtc(DateOnly localDay, TimeOnly localTime)
    {
        TimeZoneInfo zone = this._settings.TimeZone;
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
