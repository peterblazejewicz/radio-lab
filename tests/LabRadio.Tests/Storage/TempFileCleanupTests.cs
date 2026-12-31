// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Storage;

/// <summary>Tests for the start-up clean-up of the state root.</summary>
public sealed class TempFileCleanupTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string SourceFolder = "source";
    private const string FeedId = "mainichi-en";
    private const string NewsFolder = "news";
    private static readonly DateTimeOffset s_t0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly Uri s_enclosure1 = new("https://podcast.example/episodes/1.mp3");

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
        AudioDownloader downloader = new(http, TestSettings.CreateSpeechFiles(paths.Root, TimeProvider.System), TimeSpan.FromSeconds(1), TimeProvider.System, new CallLocks(), NullLogger<AudioDownloader>.Instance);
        using EpisodeStore episodes = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = new(paths, downloader, episodes);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(deleted, file => Assert.False(File.Exists(file), file));
        Assert.All(kept, file => Assert.True(File.Exists(file), file));
    }

    /// <summary>At start-up the files of the data-protection key ring stay: the sweep deletes only temp and part files.</summary>
    [Fact]
    public async Task StartAsync_KeyRingFiles_StayAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        string keys = Path.Combine(this._folder, "keys");
        Directory.CreateDirectory(keys);
        string key = Path.Combine(keys, "key-0f8fad5b-d9cb-469f-a165-70867728950e.xml");
        await File.WriteAllTextAsync(key, "<key />", TestContext.Current.CancellationToken);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, TestSettings.CreateSpeechFiles(paths.Root, TimeProvider.System), TimeSpan.FromSeconds(1), TimeProvider.System, new CallLocks(), NullLogger<AudioDownloader>.Instance);
        using EpisodeStore episodes = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = new(paths, downloader, episodes);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(key));
    }

    /// <summary>
    /// At start-up every <c>*.part.mp3</c> file of the episodes folder, and a <c>*.part</c> file of an earlier build, is deleted through the
    /// episode store; the file of the newest episode, which has not aired, stays.
    /// </summary>
    [Fact]
    public async Task StartAsync_EpisodePartFiles_AreDeletedAndEpisodeFilesStayAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        string episodes = Path.Combine(this._folder, "episodes");
        Directory.CreateDirectory(episodes);
        string[] deleted =
        [
            Path.Combine(episodes, new string('a', 64) + ".part.mp3"),
            Path.Combine(episodes, new string('b', 64) + ".part.mp3"),
            Path.Combine(episodes, new string('c', 64) + ".part"),
        ];
        foreach (string file in deleted)
        {
            await File.WriteAllBytesAsync(file, [1], TestContext.Current.CancellationToken);
        }

        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4);
        await EpisodeStoreSeed.WriteAsync(this._folder, episode);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, TestSettings.CreateSpeechFiles(paths.Root, TimeProvider.System), TimeSpan.FromSeconds(1), TimeProvider.System, new CallLocks(), NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = new(paths, downloader, store);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(deleted, file => Assert.False(File.Exists(file), file));
        Assert.True(File.Exists(Path.Combine(episodes, episode.Sha256 + ".mp3")));
    }

    /// <summary>
    /// At start-up every episode file stays and the part files go: a file that has not aired, one that aired, one of a dated show that
    /// aired, one of a show that is not configured, and one that no record names. No store is read, so a damaged one changes nothing.
    /// </summary>
    [Fact]
    public async Task StartAsync_EpisodeArchive_EveryEpisodeFileStaysAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        EpisodeRecord fresh = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4, tag: "fresh");
        EpisodeRecord aired = EpisodeStoreSeed.Episode(this._folder, 2, s_enclosure1, s_t0, storedFrames: 4, tag: "aired");
        EpisodeRecord gone = EpisodeStoreSeed.Episode(this._folder, 3, s_enclosure1, s_t0, storedFrames: 4, tag: "gone");
        await EpisodeStoreSeed.WriteAsync(this._folder, fresh, aired);
        await EpisodeStoreSeed.WriteShowAsync(this._folder, "show-gone", gone);
        await EpisodeStoreSeed.WriteShowAsync(this._folder, "show-damaged");
        await File.WriteAllTextAsync(paths.EpisodeStore("show-damaged"), "{", TestContext.Current.CancellationToken);
        await EpisodeStoreSeed.AsRunAsync(this._folder, "2026-12-14", s_t0.AddDays(-1), aired.EpisodeId);
        string unnamed = new('c', 64);
        await File.WriteAllBytesAsync(paths.EpisodeFile(unnamed), [1], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(paths.EpisodePart(new string('a', 64)), [1], TestContext.Current.CancellationToken);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, TestSettings.CreateSpeechFiles(paths.Root, TimeProvider.System), TimeSpan.FromSeconds(1), TimeProvider.System, new CallLocks(), NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = new(paths, downloader, store);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new[] { fresh.Sha256, aired.Sha256, gone.Sha256, unnamed }.Select(sha256 => sha256 + ".mp3").Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(paths.Episodes).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }
}
