// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Shared.Storage;

/// <summary>Tests for the atomic JSON write.</summary>
public sealed class AtomicFileTests : IDisposable
{
    private const string ItemsFile = "items.json";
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

    /// <summary>A root that does not exist is left alone and does not throw.</summary>
    [Fact]
    public void DeleteTempFiles_MissingRoot_DoesNothing()
    {
        // Arrange
        string root = Path.Combine(this._folder, "missing");

        // Act
        AtomicFile.DeleteTempFiles(root);

        // Assert
        Assert.False(Directory.Exists(root));
    }

    /// <summary>A nested <c>*.tmp</c> file is deleted and a file of another extension is kept.</summary>
    [Fact]
    public void DeleteTempFiles_NestedTempAndOtherFile_DeletesOnlyTheTempFile()
    {
        // Arrange
        string nested = Path.Combine(this._folder, NewsFolder, "deep");
        Directory.CreateDirectory(nested);
        string temp = Path.Combine(nested, "brief.json.tmp");
        string kept = Path.Combine(nested, BriefFile);
        File.WriteAllText(temp, "x");
        File.WriteAllText(kept, "x");

        // Act
        AtomicFile.DeleteTempFiles(this._folder);

        // Assert
        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(kept));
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
}
