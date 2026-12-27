// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Deploy;

/// <summary>The tracked user unit of the display program. Its restart rules are compared with those of the other units in <see cref="WriterUnitTests"/>.</summary>
public sealed class DisplayUnitTests
{
    private static readonly string s_path = Path.Combine(WriterUnitTests.Units, "labradio-display.service");

    /// <summary>A lost device starts the program again, a wrong setting does not, and a stop by the unit manager is no failure.</summary>
    [Fact]
    public void Unit_ExitCodes_RestartOnFailureButNotAfterAWrongSetting()
    {
        // Arrange & Act
        ILookup<string, string> unit = WriterUnitTests.Read(s_path);

        // Assert
        Assert.Equal("on-failure", Assert.Single(unit["Restart"]));
        Assert.Equal("5", Assert.Single(unit["RestartSec"]));
        Assert.Equal("78", Assert.Single(unit["RestartPreventExitStatus"]));
        Assert.Equal("143", Assert.Single(unit["SuccessExitStatus"]));
    }

    /// <summary>The program starts with the user session, with settings of its own, and neither waits for the director nor pulls it in.</summary>
    [Fact]
    public void Unit_Start_HasItsOwnSettingsAndNoTieToTheDirector()
    {
        // Arrange & Act
        ILookup<string, string> unit = WriterUnitTests.Read(s_path);

        // Assert
        Assert.Equal("<install-root>/display/LabRadio.Display", Assert.Single(unit["ExecStart"]));
        Assert.Equal("<install-root>/display", Assert.Single(unit["WorkingDirectory"]));
        Assert.Equal("<display-env-file>", Assert.Single(unit["EnvironmentFile"]));
        Assert.Equal("default.target", Assert.Single(unit["WantedBy"]));
        Assert.All(["After", "Before", "Wants", "Requires", "Requisite", "BindsTo", "PartOf", "Upholds"], key => Assert.Empty(unit[key]));
    }
}
