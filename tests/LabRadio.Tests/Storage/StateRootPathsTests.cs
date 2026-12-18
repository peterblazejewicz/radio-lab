// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;

namespace LabRadio.Tests.Storage;

/// <summary>Tests for the layout of the state root.</summary>
public sealed class StateRootPathsTests
{
    /// <summary>The fetch state of a host is one JSON file under the source folder, named by the host.</summary>
    [Fact]
    public void HostState_Host_IsOneJsonFileUnderSourceHosts()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        string relative = paths.Relative(paths.HostState("feeds.example"));

        // Assert
        Assert.Equal("source/hosts/feeds.example.json", relative);
    }

    /// <summary>The pair pool and a clip lie at the relative paths that the copy step and the import write.</summary>
    [Fact]
    public void PairPoolAndAudioFile_Root_AreTheSharedRelativePaths()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));
        string key = new('a', 64);

        // Act
        (string Pool, string Clip) relative = (paths.Relative(paths.PairPool), paths.Relative(paths.AudioFile(key)));

        // Assert
        Assert.Equal(("pairs/pool.jsonl", "audio/" + key + ".wav"), relative);
    }
}
