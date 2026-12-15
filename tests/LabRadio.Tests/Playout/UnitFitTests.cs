// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Tests for the fit check of a unit (FR-029): now + Σ(lead-in when due + seconds + margin + gap_after) ≤ hard_out_at. Expected
/// lengths are whole milliseconds.
/// </summary>
public sealed class UnitFitTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_leadIn = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan s_margin = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_idleGapLimit = TimeSpan.FromSeconds(2);

    /// <summary>A unit fits when its end equals the hard out; one tick less does not fit.</summary>
    [Fact]
    public void Fits_EndEqualToHardOutAndOneTickOver_FitsThenDoesNotFit()
    {
        // Arrange
        RunningOrderEntry[] unit = Unit(firstGap: 0.5);
        DateTimeOffset end = s_now + TimeSpan.FromMilliseconds(700 + 2000 + 5000 + 500 + 10000 + 5000 + 500);

        // Act
        bool equal = UnitFit.Fits(s_now, end, unit, leadInDue: true, s_leadIn, s_margin, s_idleGapLimit);
        bool over = UnitFit.Fits(s_now, end - TimeSpan.FromTicks(1), unit, leadInDue: true, s_leadIn, s_margin, s_idleGapLimit);

        // Assert
        Assert.True(equal);
        Assert.False(over);
    }

    /// <summary>The first entry's lead-in is counted only when it is due.</summary>
    /// <param name="leadInDue">Whether the lead-in of the first entry is due.</param>
    /// <param name="expectedMilliseconds">The expected length.</param>
    [Theory]
    [InlineData(true, 700 + 2000 + 5000 + 500 + 10000 + 5000 + 500)]
    [InlineData(false, 2000 + 5000 + 500 + 10000 + 5000 + 500)]
    public void Length_FirstLeadIn_IsCountedWhenDue(bool leadInDue, int expectedMilliseconds)
    {
        // Arrange
        RunningOrderEntry[] unit = Unit(firstGap: 0.5);

        // Act
        TimeSpan length = UnitFit.Length(unit, leadInDue, s_leadIn, s_margin, s_idleGapLimit);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), length);
    }

    /// <summary>A later entry's lead-in is counted when the previous gap is at least the idle-gap limit (equal included), not below.</summary>
    /// <param name="firstGap">The gap after the first entry, in seconds.</param>
    /// <param name="expectedMilliseconds">The expected length.</param>
    [Theory]
    [InlineData(2.0, 700 + 2000 + 5000 + 2000 + 700 + 10000 + 5000 + 500)]
    [InlineData(3.0, 700 + 2000 + 5000 + 3000 + 700 + 10000 + 5000 + 500)]
    [InlineData(1.5, 700 + 2000 + 5000 + 1500 + 10000 + 5000 + 500)]
    public void Length_PreviousGapAgainstIdleGapLimit_CountsLaterLeadInFromLimit(double firstGap, int expectedMilliseconds)
    {
        // Arrange
        RunningOrderEntry[] unit = Unit(firstGap);

        // Act
        TimeSpan length = UnitFit.Length(unit, leadInDue: true, s_leadIn, s_margin, s_idleGapLimit);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), length);
    }

    /// <summary>With an idle-gap limit of 0 every entry's lead-in is counted.</summary>
    [Fact]
    public void Length_IdleGapLimitOfZero_CountsEveryLeadIn()
    {
        // Arrange
        RunningOrderEntry[] unit = Unit(firstGap: 0.5);

        // Act
        TimeSpan length = UnitFit.Length(unit, leadInDue: true, s_leadIn, s_margin, TimeSpan.Zero);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(700 + 2000 + 5000 + 500 + 700 + 10000 + 5000 + 500), length);
    }

    private static RunningOrderEntry[] Unit(double firstGap) =>
    [
        new(1, 1, EntryKind.DateLine, new string('a', 64), 2, firstGap, 0, "Date line.", null, []),
        new(2, 1, EntryKind.NewsItem, new string('b', 64), 10, 0.5, 0, "An item.", "The Mainichi", ["https://news.example/a"]),
    ];
}
