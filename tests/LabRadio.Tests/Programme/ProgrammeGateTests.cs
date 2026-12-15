// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Programme;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the programme gate (FR-037, research.md R24).</summary>
public sealed class ProgrammeGateTests
{
    /// <summary>The gate starts held (playout frees it after its start-up scan); a release frees it once, and a second release does nothing.</summary>
    [Fact]
    public void Release_TwiceAfterStart_FreesTheGateForOneTaker()
    {
        // Arrange
        using ProgrammeGate gate = new();
        bool takenAtStart = gate.TryTake();

        // Act
        gate.Release();
        gate.Release();

        // Assert
        Assert.False(takenAtStart);
        Assert.True(gate.TryTake());
        Assert.False(gate.TryTake());
    }
}
