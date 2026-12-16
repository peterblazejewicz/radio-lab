// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Storage;

/// <summary>Tests for the atomic JSON write and the start-up clean-up of the state root.</summary>
public sealed class AtomicFileTests : IDisposable
{
    private const string ItemsFile = "items.json";
    private const string SourceFolder = "source";
    private const string FeedId = "mainichi-en";
    private const string NewsFolder = "news";
    private const string BriefFile = "brief.json";

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-atomic-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>A written value reads back whole, and the folder is created on first write.</summary>
    [Fact]
    public async Task WriteJsonAsync_Value_ReadsBackWholeAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, NewsFolder, BriefFile);

        // Act
        await AtomicFile.WriteJsonAsync(path, new Brief("a", "b"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Brief("a", "b"), await AtomicFile.ReadJsonAsync<Brief>(path, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(path + ".tmp"));
    }

    /// <summary>
    /// A read succeeds while another handle with delete access is open on the file, as the handle of a rename into place is for a
    /// moment after the new name appears (Windows sharing rules).
    /// </summary>
    [Fact]
    public async Task ReadJsonAsync_HandleWithDeleteAccessOpen_ReadsTheValueAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, BriefFile);
        await AtomicFile.WriteJsonAsync(path, new Brief("a", "b"), TestContext.Current.CancellationToken);
        using Microsoft.Win32.SafeHandles.SafeFileHandle renaming = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, FileOptions.DeleteOnClose);

        // Act
        Brief? brief = await AtomicFile.ReadJsonAsync<Brief>(path, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Brief("a", "b"), brief);
    }

    /// <summary>A JSON file with a missing required field is unreadable as a whole.</summary>
    [Fact]
    public async Task ReadJsonAsync_MissingRequiredField_ThrowsJsonExceptionAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, BriefFile);
        await File.WriteAllTextAsync(path, """{"item_id":"a"}""", TestContext.Current.CancellationToken);

        // Act & Assert
        await Assert.ThrowsAsync<JsonException>(() => AtomicFile.ReadJsonAsync<Brief>(path, TestContext.Current.CancellationToken));
    }

    /// <summary>A write cut before the rename leaves the old file whole.</summary>
    [Fact]
    public async Task WriteAsync_CutBeforeRename_LeavesOldFileWholeAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, ItemsFile);
        const string Old = """{"item_id":"old","text":"whole"}""";
        await File.WriteAllTextAsync(path, Old, TestContext.Current.CancellationToken);

        // Act
        IOException ex = await Assert.ThrowsAsync<IOException>(() => AtomicFile.WriteAsync(
            path,
            async (stream, cancellationToken) =>
            {
                await stream.WriteAsync("""{"item_id":"new","te"""u8.ToArray(), cancellationToken).ConfigureAwait(false);
                throw new IOException("cut");
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("cut", ex.Message);
        Assert.Equal(Old, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    /// <summary>The temporary file is <c>&lt;name&gt;.tmp</c> in the same folder.</summary>
    [Fact]
    public async Task WriteAsync_TemporaryFile_IsNameDotTmpInSameFolderAsync()
    {
        // Arrange
        string path = Path.Combine(this._folder, ItemsFile);
        string? written = null;

        // Act
        await AtomicFile.WriteAsync(
            path,
            (stream, cancellationToken) =>
            {
                written = ((FileStream)stream).Name;
                return stream.WriteAsync("{}"u8.ToArray(), cancellationToken).AsTask();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Path.Combine(this._folder, "items.json.tmp"), written);
        Assert.Equal("{}", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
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
        TempFileCleanup cleanup = new(paths, downloader);

        // Act
        await cleanup.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.All(deleted, file => Assert.False(File.Exists(file), file));
        Assert.All(kept, file => Assert.True(File.Exists(file), file));
    }
}
