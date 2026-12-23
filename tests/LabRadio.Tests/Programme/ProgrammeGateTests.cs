// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the programme gate.</summary>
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

    /// <summary>A free gate has no holder.</summary>
    [Fact]
    public void Current_GateFree_IsNull()
    {
        // Arrange
        using ProgrammeGate gate = new();
        gate.Release();

        // Act
        ProgrammeGateHolder? holder = gate.Current;

        // Assert
        Assert.Null(holder);
    }

    /// <summary>The holder moves through the three phases, written as their record texts, and a release clears it.</summary>
    [Fact]
    public void Hold_ThroughThePhases_SetsHolderAndReleaseClearsIt()
    {
        // Arrange
        using ProgrammeGate gate = new();
        List<string> seen = [];

        // Act
        foreach (ProgrammePhase phase in new[] { ProgrammePhase.Preparing, ProgrammePhase.WaitingToAir, ProgrammePhase.Airing })
        {
            gate.Hold("2026-12-15", phase);
            seen.Add(JsonSerializer.Serialize(gate.Current, RecordJson.Options));
        }

        gate.Release();

        // Assert
        Assert.Equal(
            [
                """{"programme_id":"2026-12-15","phase":"preparing"}""",
                """{"programme_id":"2026-12-15","phase":"waiting_to_air"}""",
                """{"programme_id":"2026-12-15","phase":"airing"}""",
            ],
            seen);
        Assert.Null(gate.Current);
    }
}
