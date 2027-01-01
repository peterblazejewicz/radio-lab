// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Deploy;

/// <summary>The tracked user unit of the director host.</summary>
public sealed class DirectorUnitTests
{
    /// <summary>A stop signals the host alone, so the host ends its player and records the entry on air as cut, not as failed by the player.</summary>
    [Fact]
    public void Unit_Stop_SignalsTheHostAlone()
    {
        // Arrange & Act
        ILookup<string, string> unit = WriterUnitTests.Read(Path.Combine(WriterUnitTests.Units, "labradio-director.service"));

        // Assert
        Assert.Equal("mixed", Assert.Single(unit["KillMode"]));
    }
}
