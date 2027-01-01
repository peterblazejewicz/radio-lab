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
        .. Lines()
            .Where(line => line.StartsWith("LabRadio__", StringComparison.Ordinal))
            .Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)]),
    ];

    private static string[] Lines() => File.ReadAllLines(Path.Combine(GplIsolationTests.FindRepositoryRoot(), "deploy", "labradio.env.example"));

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

    /// <summary>The sample shows every key of the audio output agent, and the address and token by which the display calls it.</summary>
    /// <param name="key">A key of the agent or of the display.</param>
    [Theory]
    [InlineData("LabRadio__AudioOutput__Token")]
    [InlineData("LabRadio__AudioOutput__Port")]
    [InlineData("LabRadio__AudioOutput__Sink")]
    [InlineData("LabRadio__AudioOutput__TimeZone")]
    [InlineData("LabRadio__AudioOutput__UnmuteTime")]
    [InlineData("LabRadio__AudioOutput__CallTimeout")]
    [InlineData("LabRadio__AudioOutput__StateFolder")]
    [InlineData("LabRadio__Display__AudioOutputUrl")]
    [InlineData("LabRadio__Display__AudioOutputToken")]
    public void Sample_AudioOutput_NamesTheKey(string key)
    {
        // Arrange & Act
        string[] keys = Keys();

        // Assert
        Assert.Contains(key, keys);
    }

    /// <summary>The bind addresses are optional, so the sample shows the key in a comment only.</summary>
    [Fact]
    public void Sample_AudioOutputBindAddresses_IsAComment()
    {
        // Arrange & Act
        string[] lines = Lines();

        // Assert
        Assert.Contains(lines, line => line.StartsWith("# LabRadio__AudioOutput__BindAddresses__0=192.0.2.", StringComparison.Ordinal));
    }

    /// <summary>No program sees both time limits, so the sample says which of them is the greater one.</summary>
    [Fact]
    public void Sample_DisplayRequestTimeout_SaysItIsGreaterThanTheCallTimeoutOfTheAgent()
    {
        // Arrange
        string[] lines = Lines();

        // Act
        string comment = lines[Array.FindIndex(lines, line => line.StartsWith("LabRadio__Display__RequestTimeout=", StringComparison.Ordinal)) - 1];

        // Assert
        Assert.Contains("greater than LabRadio__AudioOutput__CallTimeout", comment, StringComparison.Ordinal);
    }

    /// <summary>The keys that go with the old controls of the director stand nowhere in the sample, its comments included.</summary>
    /// <param name="key">A removed key.</param>
    [Theory]
    [InlineData("SinkControlTimeout")]
    [InlineData("HistoryMaxPageSize")]
    public void Sample_RemovedKeys_AreNotNamed(string key)
    {
        // Arrange & Act
        string[] lines = Lines();

        // Assert
        Assert.DoesNotContain(lines, line => line.Contains(key, StringComparison.Ordinal));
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
