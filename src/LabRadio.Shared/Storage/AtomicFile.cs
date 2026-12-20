// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Shared.Storage;

/// <summary>Writes a JSON file of the state root atomically: <c>&lt;name&gt;.tmp</c> in the same folder, flush to disk, rename.</summary>
public static class AtomicFile
{
    /// <summary>The extension of the temporary file; such files are deleted at start-up.</summary>
    internal const string TempExtension = ".tmp";

    /// <summary>Writes a file through a temporary file; a write cut before the rename leaves the old file whole.</summary>
    /// <param name="path">The file path; its folder is created when missing.</param>
    /// <param name="write">Writes the content to the temporary file.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is renamed into place.</returns>
    public static async Task WriteAsync(string path, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + TempExtension;
        FileStream stream = new(temp, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            await write(stream, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Deletes every <c>*.tmp</c> file under a root, left by writes that were cut before the rename.</summary>
    /// <param name="root">The root folder; nothing happens when it does not exist.</param>
    public static void DeleteTempFiles(string root)
    {
        if (Directory.Exists(root))
        {
            foreach (string temp in Directory.EnumerateFiles(root, "*" + TempExtension, SearchOption.AllDirectories))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>Writes a value as JSON with <see cref="RecordJson.Options"/>, atomically.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is renamed into place.</returns>
    public static Task WriteJsonAsync<T>(string path, T value, CancellationToken cancellationToken) =>
        WriteAsync(path, (stream, token) => JsonSerializer.SerializeAsync(stream, value, RecordJson.Options, token), cancellationToken);

    /// <summary>
    /// Reads a JSON file strictly through <see cref="StateJson"/>; unknown fields are ignored. Malformed JSON and an incomplete record
    /// (a missing field, or a null its type does not allow) both throw <see cref="JsonException"/>.
    /// </summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or null when the file does not exist.</returns>
    /// <exception cref="JsonException">The file does not hold a complete record.</exception>
    public static async Task<T?> ReadJsonAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        // Delete sharing: a rename into place holds a handle with delete access for a moment after the new name appears.
        FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            T value = await JsonSerializer.DeserializeAsync<T>(stream, StateJson.Options, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException("The state file holds null.");
            StateJson.EnsureComplete(value);
            return value;
        }
    }
}
