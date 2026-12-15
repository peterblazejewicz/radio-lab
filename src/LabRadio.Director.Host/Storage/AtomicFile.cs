// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Storage;

/// <summary>Writes a JSON file of the state root atomically: <c>&lt;name&gt;.tmp</c> in the same folder, flush to disk, rename (contracts/state-root.md "Write rules").</summary>
internal static class AtomicFile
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

    /// <summary>Writes a value as JSON with <see cref="RecordJson.Options"/>, atomically.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is renamed into place.</returns>
    public static Task WriteJsonAsync<T>(string path, T value, CancellationToken cancellationToken) =>
        WriteAsync(path, (stream, token) => JsonSerializer.SerializeAsync(stream, value, RecordJson.Options, token), cancellationToken);

    /// <summary>Reads a JSON file with <see cref="RecordJson.Options"/>; unknown fields are ignored.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value, or null when the file does not exist.</returns>
    public static async Task<T?> ReadJsonAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync<T>(stream, RecordJson.Options, cancellationToken).ConfigureAwait(false);
        }
    }
}
