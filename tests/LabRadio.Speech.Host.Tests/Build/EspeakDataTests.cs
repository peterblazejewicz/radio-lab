// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LabRadio.Speech.Host.Tests.Build;

/// <summary>Checks the build output of the speech test project.</summary>
public sealed class EspeakDataTests
{
    /// <summary>The G2P package copies <c>espeak-ng-data</c> next to the test assembly (research.md R12).</summary>
    [Fact]
    public void BuildOutput_EspeakDataFolder_IsPresent()
    {
        // Arrange & Act
        string data = Path.Combine(AppContext.BaseDirectory, "espeak-ng-data");

        // Assert
        Assert.True(Directory.Exists(data), "espeak-ng-data is not in the build output");
        Assert.NotEmpty(Directory.EnumerateFiles(data, "*_dict"));
    }
}
