// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.News;

namespace LabRadio.Tests.News;

/// <summary>Tests for the date line and the attribution of the news segment.</summary>
public sealed class DateLineTests
{
    /// <summary>The date line names the weekday, the month and the day in ordinal words of <c>start_at</c> in the zone.</summary>
    /// <param name="utc">The programme start in UTC (ISO 8601).</param>
    /// <param name="zone">The IANA zone id.</param>
    /// <param name="expected">The date line.</param>
    [Theory]
    [InlineData("2026-12-15T07:00:00+00:00", "Etc/UTC", "Here is the news from Japan of Tuesday, December fifteenth.")]
    [InlineData("2026-12-15T11:00:00+00:00", "Pacific/Kiritimati", "Here is the news from Japan of Wednesday, December sixteenth.")]
    [InlineData("2027-01-01T07:00:00+00:00", "Etc/UTC", "Here is the news from Japan of Friday, January first.")]
    [InlineData("2027-03-22T07:00:00+00:00", "Etc/UTC", "Here is the news from Japan of Monday, March twenty-second.")]
    [InlineData("2027-05-31T07:00:00+00:00", "Etc/UTC", "Here is the news from Japan of Monday, May thirty-first.")]
    [InlineData("2027-02-28T23:30:00+00:00", "Atlantic/Cape_Verde", "Here is the news from Japan of Sunday, February twenty-eighth.")]
    public void For_StartAtInZone_GivesTheLocalDateInWords(string utc, string zone, string expected)
    {
        // Arrange
        DateTimeOffset startAt = DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);

        // Act
        string line = DateLine.For(startAt, TimeZoneInfo.FindSystemTimeZoneById(zone));

        // Assert
        Assert.Equal(expected, line);
    }

    /// <summary>The attribution names the source.</summary>
    [Fact]
    public void Attribution_Pinned_IsFromTheMainichi()
    {
        // Arrange & Act
        string attribution = DateLine.Attribution("The Mainichi");

        // Assert
        Assert.Equal("From The Mainichi.", attribution);
    }
}
