// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using LabRadio.Contracts;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for <see cref="ProgrammeOutcome"/>: a skipped outcome always carries its reason (research.md R4).</summary>
public sealed class ProgrammeOutcomeTests
{
    /// <summary>Only the factories create an outcome: every constructor is private.</summary>
    [Fact]
    public void Constructors_AllDeclared_ArePrivate()
    {
        // Arrange
        ConstructorInfo[] constructors = typeof(ProgrammeOutcome).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // Act
        ConstructorInfo[] open = [.. constructors.Where(c => !c.IsPrivate)];

        // Assert
        Assert.NotEmpty(constructors);
        Assert.Empty(open);
    }

    /// <summary>A skipped outcome keeps its reason; a written one has none.</summary>
    [Fact]
    public void Factories_SkippedAndWritten_SetStatusAndReason()
    {
        // Arrange
        const string Id = "2026-12-15";

        // Act
        ProgrammeOutcome skipped = ProgrammeOutcome.Skipped(Id, AsRunReason.IdentUnavailable);
        ProgrammeOutcome written = ProgrammeOutcome.Written(Id);

        // Assert
        Assert.Equal((Id, ProgrammeStatus.Skipped, (AsRunReason?)AsRunReason.IdentUnavailable), (skipped.ProgrammeId, skipped.Status, skipped.Reason));
        Assert.Equal((Id, ProgrammeStatus.Written), (written.ProgrammeId, written.Status));
        Assert.Null(written.Reason);
    }
}
