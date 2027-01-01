// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using Microsoft.Extensions.Logging;

namespace LabRadio.Shared.Storage;

/// <summary>Appends and reads JSONL files of the state root. One writer per file.</summary>
public static class JsonLines
{
    /// <summary>The end of a line.</summary>
    internal const byte NewLine = (byte)'\n';

    /// <summary>Appends one JSON object and <c>\n</c>, then flushes to disk. A file that does not end with <c>\n</c> gets <c>\n</c> first.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="path">The file path; its folder is created when missing.</param>
    /// <param name="record">The record.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the line is on disk.</returns>
    public static async Task AppendAsync<T>(string path, T record, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(record, RecordJson.Options);
        FileStream stream = new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 4096, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            bool torn = false;
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                torn = stream.ReadByte() != NewLine;
            }

            stream.Seek(0, SeekOrigin.End);
            if (torn)
            {
                stream.WriteByte(NewLine);
            }

            await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
            stream.WriteByte(NewLine);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }
    }

    /// <summary>Writes a whole file, one JSON object and <c>\n</c> per record in order, through <see cref="AtomicFile"/>: a write cut before the rename leaves the old file whole.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="path">The file path; its folder is created when missing.</param>
    /// <param name="records">The records.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the file is renamed into place.</returns>
    public static Task WriteAllAsync<T>(string path, IEnumerable<T> records, CancellationToken cancellationToken) =>
        AtomicFile.WriteAsync(
            path,
            async (stream, token) =>
            {
                foreach (T record in records)
                {
                    await JsonSerializer.SerializeAsync(stream, record, RecordJson.Options, token).ConfigureAwait(false);
                    stream.WriteByte(NewLine);
                }
            },
            cancellationToken);

    /// <summary>Reads every record; unknown fields are ignored, blank lines are passed over, and a line that does not parse or holds an incomplete record (<see cref="StateJson"/>) is skipped and counted in one log line without its content.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="logger">The logger of the skipped-line count.</param>
    /// <returns>The records in file order; empty when the file does not exist.</returns>
    public static IReadOnlyList<T> Read<T>(string path, ILogger logger)
        where T : class => ReadCounted<T>(path, logger).Records;

    /// <summary>Reads every record as <see cref="Read{T}"/> does, and also returns the number of skipped lines.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="path">The file path.</param>
    /// <param name="logger">The logger of the skipped-line count.</param>
    /// <returns>The records in file order and the skipped lines; empty and 0 when the file does not exist.</returns>
    public static (IReadOnlyList<T> Records, int Skipped) ReadCounted<T>(string path, ILogger logger)
        where T : class
    {
        if (!File.Exists(path))
        {
            return ([], 0);
        }

        List<T> records = [];
        int skipped = 0;
        using (StreamReader reader = new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            while (reader.ReadLine() is string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (Parse<T>(line) is { } record)
                {
                    records.Add(record);
                }
                else
                {
                    skipped++;
                }
            }
        }

        LogSkipped(logger, path, skipped);
        return (records, skipped);
    }

    /// <summary>Reads the record of one line; unknown fields are ignored.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="line">The line, not blank.</param>
    /// <returns>The record; null when the line does not parse or holds an incomplete record.</returns>
    internal static T? Parse<T>(string line)
        where T : class
    {
        try
        {
            T? parsed = JsonSerializer.Deserialize<T>(line, StateJson.Options);
            if (parsed is not null)
            {
                StateJson.EnsureComplete(parsed);
            }

            return parsed;
        }
        catch (JsonException)
        {
            // The caller counts it; the content is never logged.
            return null;
        }
    }

    /// <summary>Logs the number of skipped lines, if any, without their content.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="path">The file path.</param>
    /// <param name="skipped">The number of skipped lines.</param>
    internal static void LogSkipped(ILogger logger, string path, int skipped)
    {
        if (skipped > 0)
        {
            logger.LogWarning("{File}: skipped {Count} line(s) that do not parse.", Path.GetFileName(path), skipped);
        }
    }
}
