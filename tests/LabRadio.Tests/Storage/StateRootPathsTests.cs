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

    /// <summary>A downloaded episode is an MP3 file in the episodes folder, named by the SHA-256 of its bytes.</summary>
    [Fact]
    public void EpisodeFile_Sha256_IsAnMp3FileUnderEpisodes()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));
        string sha256 = new('b', 64);

        // Act
        (string Folder, string File) relative = (paths.Relative(paths.Episodes), paths.Relative(paths.EpisodeFile(sha256)));

        // Assert
        Assert.Equal(("episodes", "episodes/" + sha256 + ".mp3"), relative);
    }

    /// <summary>
    /// A download in progress is a part file in the episodes folder, named by the SHA-256 of the enclosure URL. It ends in <c>.mp3</c>,
    /// because the decoder goes by the name when it does not know the first bytes.
    /// </summary>
    [Fact]
    public void EpisodePart_UrlHash_IsAPartFileUnderEpisodes()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));
        string urlHash = new('c', 64);

        // Act
        string relative = paths.Relative(paths.EpisodePart(urlHash));

        // Assert
        Assert.Equal("episodes/" + urlHash + ".part.mp3", relative);
    }

    /// <summary>The episode store of a podcast feed is one JSON file in the feed's source folder.</summary>
    [Fact]
    public void EpisodeStore_FeedId_IsEpisodesJsonUnderTheFeedFolder()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        string relative = paths.Relative(paths.EpisodeStore("podcast-a"));

        // Assert
        Assert.Equal("source/podcast-a/episodes.json", relative);
    }

    /// <summary>The mute file, the segment summary of a programme and the key folder lie at their contract paths.</summary>
    [Fact]
    public void MuteSegmentsAndKeys_Root_AreTheContractRelativePaths()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        (string Mute, string Segments, string Keys) relative = (paths.Relative(paths.Mute), paths.Relative(paths.Segments("2026-12-15")), paths.Relative(paths.Keys));

        // Assert
        Assert.Equal(("playout/mute.json", "programmes/2026-12-15.segments.json", "keys"), relative);
    }

    /// <summary>The file whose write time says when the entry on air was last heard lies beside the other files of playout.</summary>
    [Fact]
    public void OnAir_Always_IsAFileOfPlayout()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        string relative = paths.Relative(paths.OnAir);

        // Assert
        Assert.Equal("playout/on-air", relative);
    }

    /// <summary>The checkpoints of a programme lie in a folder of their own, named by the programme id.</summary>
    [Fact]
    public void ProgrammeCheckpoints_ProgrammeId_IsAFolderUnderCheckpoints()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        (string All, string One) relative = (paths.Relative(paths.Checkpoints), paths.Relative(paths.ProgrammeCheckpoints("2026-12-15")));

        // Assert
        Assert.Equal(("checkpoints", "checkpoints/2026-12-15"), relative);
    }

    /// <summary>The choice file of a programme lies in the folder of its checkpoints.</summary>
    [Fact]
    public void Choices_ProgrammeId_IsAFileBesideTheCheckpoints()
    {
        // Arrange
        StateRootPaths paths = new(Path.Combine(Path.GetTempPath(), "labradio-state-root"));

        // Act
        string relative = paths.Relative(paths.Choices("2026-12-15T0930"));

        // Assert
        Assert.Equal("checkpoints/2026-12-15T0930/choices.json", relative);
    }
}
