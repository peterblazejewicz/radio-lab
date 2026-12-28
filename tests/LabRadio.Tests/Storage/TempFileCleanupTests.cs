// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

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
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;

    /// <summary>Initializes a new instance of the <see cref="TempFileCleanupTests"/> class.</summary>
    public TempFileCleanupTests() => this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._folder, recursive: true);
    }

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
        using EpisodeStore episodes = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, episodes);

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
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        using EpisodeStore episodes = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, episodes);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(key));
    }

    /// <summary>
    /// At start-up every <c>*.part</c> file of the episodes folder is deleted through the episode store; the file of the newest episode,
    /// which has not aired, stays.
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
            Path.Combine(episodes, new string('a', 64) + ".part"),
            Path.Combine(episodes, new string('b', 64) + ".part"),
        ];
        foreach (string file in deleted)
        {
            await File.WriteAllBytesAsync(file, [1], TestContext.Current.CancellationToken);
        }

        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4);
        await EpisodeStoreSeed.WriteAsync(this._folder, episode);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, store);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(deleted, file => Assert.False(File.Exists(file), file));
        Assert.True(File.Exists(Path.Combine(episodes, episode.Sha256 + ".mp3")));
    }

    /// <summary>
    /// At start-up the retention sweep of the podcast feed runs: the file of an episode that aired in a scheduled programme and a file
    /// that no record names are deleted.
    /// </summary>
    [Fact]
    public async Task StartAsync_AiredAndUnnamedEpisodeFiles_AreDeletedAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        EpisodeRecord aired = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4);
        await EpisodeStoreSeed.WriteAsync(this._folder, aired);
        await EpisodeStoreSeed.AsRunAsync(this._folder, "2026-12-15", s_t0, "https://podcast.example/episodes/1");
        string unnamed = Path.Combine(this._folder, "episodes", new string('c', 64) + ".mp3");
        await File.WriteAllBytesAsync(unnamed, [1], TestContext.Current.CancellationToken);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, store);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(Path.Combine(this._folder, "episodes", aired.Sha256 + ".mp3")));
        Assert.False(File.Exists(unnamed));
    }

    /// <summary>
    /// At start-up the sweep runs once over all shows and keeps the files of each that have not aired. A record of the as-run log
    /// without a feed id counts for the first dated show, although a lasting show stands before it in the list, and for no show when the
    /// list has no dated one.
    /// </summary>
    /// <param name="withDatedShow">Whether the list has the dated show; else a second lasting show has its place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartAsync_TwoShows_KeepsTheFilesThatHaveNotAiredAsync(bool withDatedShow)
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        FeedDefinition lasting = DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null };
        FeedDefinition other = withDatedShow ? DirectorTestHost.PodcastShow : DirectorTestHost.PodcastShow with { Kind = ShowKind.Lasting, MaxItemAge = null };
        EpisodeRecord lastingOlder = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4, tag: "lasting-older");
        EpisodeRecord lastingNewer = EpisodeStoreSeed.Episode(this._folder, 2, s_enclosure1, s_t0.AddHours(1), storedFrames: 4, tag: "lasting-newer");
        EpisodeRecord otherOlder = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4, tag: "other-older");
        EpisodeRecord otherNewer = EpisodeStoreSeed.Episode(this._folder, 2, s_enclosure1, s_t0.AddHours(1), storedFrames: 4, tag: "other-newer");
        await EpisodeStoreSeed.WriteShowAsync(this._folder, lasting.Id, lastingOlder, lastingNewer);
        await EpisodeStoreSeed.WriteShowAsync(this._folder, other.Id, otherOlder, otherNewer);
        await EpisodeStoreSeed.AsRunAsync(this._folder, "2026-12-14", s_t0.AddDays(-1), EpisodeStoreSeed.EpisodeId(2));
        IOptions<FeedListSettings> feeds = TestSettings.FeedList(
            TestSettings.Configuration(this._folder, values =>
            {
                DirectorTestHost.AddShow(values, 2, lasting);
                DirectorTestHost.AddShow(values, 3, other);
            }),
            TimeProvider.System);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, store, feeds);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        List<string> kept = [lastingOlder.Sha256!, lastingNewer.Sha256!, otherOlder.Sha256!];
        if (!withDatedShow)
        {
            kept.Add(otherNewer.Sha256!);
        }

        Assert.Equal(kept.Order(StringComparer.Ordinal), Directory.EnumerateFiles(paths.Episodes).Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An episode store that cannot be opened does not stop start-up: the podcast sweep is skipped with one warning that names the
    /// exception type, the episode files stay, and the part files are deleted before it.
    /// </summary>
    [Fact]
    public async Task StartAsync_EpisodeStoreLocked_StartsAndKeepsTheEpisodeFilesAsync()
    {
        // Arrange
        StateRootPaths paths = new(this._folder);
        EpisodeRecord episode = EpisodeStoreSeed.Episode(this._folder, 1, s_enclosure1, s_t0, storedFrames: 4);
        await EpisodeStoreSeed.WriteAsync(this._folder, episode);
        await EpisodeStoreSeed.AsRunAsync(this._folder, "2026-12-15", s_t0, EpisodeStoreSeed.EpisodeId(1));
        string part = Path.Combine(this._folder, "episodes", new string('a', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1], TestContext.Current.CancellationToken);
        using HttpClient http = new();
        AudioDownloader downloader = new(http, paths.Audio, TimeSpan.FromSeconds(1), TimeProvider.System, NullLogger<AudioDownloader>.Instance);
        using EpisodeStore store = TestSettings.CreateEpisodeStore(this._folder, NullLogger<EpisodeStore>.Instance);
        TempFileCleanup cleanup = this.Cleanup(paths, downloader, store);
        using FileStream locked = new(paths.EpisodeStore(EpisodeStoreSeed.FeedId), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(Path.Combine(this._folder, "episodes", episode.Sha256 + ".mp3")));
        Assert.Equal(["Start-up sweep of the episode files failed (IOException); start-up goes on without it."], this._logs.Messages);
    }

    private TempFileCleanup Cleanup(StateRootPaths paths, AudioDownloader downloader, EpisodeStore store, IOptions<FeedListSettings>? feeds = null) =>
        new(paths, downloader, store, new AsRunReader(paths, NullLogger<AsRunReader>.Instance), feeds ?? TestSettings.FeedList(TestSettings.Configuration(this._folder), TimeProvider.System), this._loggers.CreateLogger<TempFileCleanup>());
}
