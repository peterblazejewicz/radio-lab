// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Deploy;

/// <summary>The tracked user unit of the audio output agent. Its restart rules are compared with those of the other units in <see cref="WriterUnitTests"/>.</summary>
public sealed class AudioOutputUnitTests
{
    private static readonly string s_path = Path.Combine(WriterUnitTests.Units, "labradio-audio-output.service");

    /// <summary>The agent starts again after a failure, but not after a wrong setting.</summary>
    [Fact]
    public void Unit_ExitCodes_RestartOnFailureButNotAfterAWrongSetting()
    {
        // Arrange & Act
        ILookup<string, string> unit = WriterUnitTests.Read(s_path);

        // Assert
        Assert.Equal("on-failure", Assert.Single(unit["Restart"]));
        Assert.Equal("5", Assert.Single(unit["RestartSec"]));
        Assert.Equal("78", Assert.Single(unit["RestartPreventExitStatus"]));
    }

    /// <summary>
    /// The agent starts with the user session, after the sound system, with settings of its own, and it is tied to no unit of the radio,
    /// which plays on without it.
    /// </summary>
    [Fact]
    public void Unit_Start_FollowsTheSoundSystemAndHasNoTieToTheRadio()
    {
        // Arrange & Act
        ILookup<string, string> unit = WriterUnitTests.Read(s_path);

        // Assert
        Assert.Equal("<install-root>/audio-output/LabRadio.AudioOutput.Host", Assert.Single(unit["ExecStart"]));
        Assert.Equal("<install-root>/audio-output", Assert.Single(unit["WorkingDirectory"]));
        Assert.Equal("<audio-output-env-file>", Assert.Single(unit["EnvironmentFile"]));
        Assert.Equal("pipewire.service wireplumber.service", Assert.Single(unit["After"]));
        Assert.Equal("default.target", Assert.Single(unit["WantedBy"]));
        Assert.All(["Before", "Wants", "Requires", "Requisite", "BindsTo", "PartOf", "Upholds"], key => Assert.Empty(unit[key]));
    }
}
