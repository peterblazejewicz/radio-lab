// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Xml.Linq;

namespace LabRadio.Tests.Conventions;

/// <summary>A UI package sends data about each build from a target of its own; an empty target of the same name replaces it.</summary>
public sealed class BuildTelemetryTests
{
    /// <summary>The replacement is in the build file that every project imports after its packages, and it does nothing on any condition.</summary>
    [Fact]
    public void BuildTargets_TelemetryTarget_ExistsAndIsEmpty()
    {
        // Arrange
        XDocument targets = XDocument.Load(Path.Combine(FindRepositoryRoot(), "Directory.Build.targets"));

        // Act
        XElement target = Assert.Single(targets.Root!.Elements("Target"), element => (string?)element.Attribute("Name") == "AvaloniaStats");

        // Assert
        Assert.Empty(target.Elements());
        Assert.Equal(["Name"], target.Attributes().Select(attribute => attribute.Name.LocalName));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output folder.");
    }
}
