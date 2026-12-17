// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Storage;

/// <summary>Tests for the start-up clean-up of the state root.</summary>
public sealed class TempFileCleanupTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string SourceFolder = "source";
    private const string FeedId = "mainichi-en";
    private const string NewsFolder = "news";

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-atomic-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>
    /// At start-up every <c>*.tmp</c> file of the state root and every <c>*.part</c> file of the audio folder is deleted; other files
    /// stay, an item store renamed aside included.
    /// </summary>
    [Fact]
    public async Task StartAsync_TempAndPartFiles_AreDeletedAndOtherFilesStayAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        Directory.CreateDirectory(paths.Audio);
        Directory.CreateDirectory(Path.Combine(this._folder, NewsFolder));
        Directory.CreateDirectory(Path.Combine(this._folder, SourceFolder, FeedId));
        string[] deleted =
        [
            Path.Combine(this._folder, NewsFolder, "last-good-bulletin.json.tmp"),
            Path.Combine(this._folder, "top.json.tmp"),
            Path.Combine(paths.Audio, new string('e', 64) + ".part"),
        ];
        string[] kept =
        [
            Path.Combine(this._folder, NewsFolder, "last-good-bulletin.json"),
            Path.Combine(paths.Audio, new string('e', 64) + ".wav"),
            Path.Combine(this._folder, SourceFolder, FeedId, ItemsFile + ".bad-20261215T030405678Z"),
        ];
        foreach (string file in deleted.Concat(kept))
        {
            await File.WriteAllBytesAsync(file, [1], TestContext.Current.CancellationToken);
        }

        using HttpClient http = new();
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        TempFileCleanup cleanup = new(paths, downloader);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(deleted, file => Assert.False(File.Exists(file), file));
        Assert.All(kept, file => Assert.True(File.Exists(file), file));
    }
}
