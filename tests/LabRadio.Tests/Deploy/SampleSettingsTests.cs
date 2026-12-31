// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Licensing;

namespace LabRadio.Tests.Deploy;

/// <summary>Tests for the keys that the sample environment file of the hosts names.</summary>
public sealed class SampleSettingsTests
{
    /// <summary>Gets the keys of the sample, those of its comment lines not included.</summary>
    private static string[] Keys() =>
    [
        .. File.ReadLines(Path.Combine(GplIsolationTests.FindRepositoryRoot(), "deploy", "labradio.env.example"))
            .Where(line => line.StartsWith("LabRadio__", StringComparison.Ordinal))
            .Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)]),
    ];

    /// <summary>The sample shows a block with shows of its own and a block that repeats one.</summary>
    /// <param name="key">A key of the timetable.</param>
    [Theory]
    [InlineData("LabRadio__Timetable__0__Start")]
    [InlineData("LabRadio__Timetable__0__News")]
    [InlineData("LabRadio__Timetable__0__Pairs")]
    [InlineData("LabRadio__Timetable__0__Shows__0")]
    [InlineData("LabRadio__Timetable__1__Start")]
    [InlineData("LabRadio__Timetable__1__News")]
    [InlineData("LabRadio__Timetable__1__Pairs")]
    [InlineData("LabRadio__Timetable__1__Repeats")]
    public void Sample_Timetable_NamesTheKey(string key)
    {
        // Arrange & Act
        string[] keys = Keys();

        // Assert
        Assert.Contains(key, keys);
    }

    /// <summary>A set slot stops start-up, so the sample does not name it.</summary>
    [Fact]
    public void Sample_Programme_NamesNoSlot()
    {
        // Arrange & Act
        string[] keys = Keys();

        // Assert
        Assert.DoesNotContain("LabRadio__Programme__SlotTime", keys);
    }
}
