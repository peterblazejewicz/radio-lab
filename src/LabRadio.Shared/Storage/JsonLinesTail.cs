// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.Extensions.Logging;

namespace LabRadio.Shared.Storage;

/// <summary>
/// Reads a JSONL file that only grows: each call gives the records that were added since the one before, one at a time, by the line rules
/// of <see cref="JsonLines"/>. A line is taken only when it has its end, because the writer ends a torn one before it adds the next
/// record. Not safe for calls at the same time.
/// </summary>
/// <typeparam name="T">The record type.</typeparam>
/// <param name="path">The file path; the file can come later.</param>
/// <param name="logger">The logger of the skipped-line count.</param>
public sealed class JsonLinesTail<T>(string path, ILogger logger)
    where T : class
{
    /// <summary>The bytes of one piece of a read; a longer line makes the piece longer.</summary>
    private const int PieceSize = 64 * 1024;

    /// <summary>The place after the last whole line that was taken.</summary>
    private long _offset;

    /// <summary>Gets how often the file was read from its start: 1 after the first whole line, and 1 more each time that it got shorter.</summary>
    public int CompleteReads { get; private set; }

    /// <summary>Gets the lines of the present file that do not parse or hold an incomplete record; each is counted once.</summary>
    public int SkippedLines { get; private set; }

    /// <summary>Gives the records that were added since the last call. A file that is shorter than then, or gone, is read again from its start.</summary>
    /// <param name="startAgain">Called before the first record when the file is read again: what the earlier records gave is void.</param>
    /// <param name="add">Takes one record, in file order.</param>
    public void Read(Action startAgain, Action<T> add)
    {
        using FileStream? stream = File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite) : null;
        long length = stream?.Length ?? 0;
        if (length < this._offset)
        {
            this._offset = 0;
            this.SkippedLines = 0;
            startAgain();
        }

        if (stream is null)
        {
            return;
        }

        int skippedBefore = this.SkippedLines;
        stream.Position = this._offset;
        byte[] buffer = new byte[Math.Min(length - this._offset, PieceSize)];
        int filled = 0;
        int read;
        while ((read = stream.Read(buffer, filled, buffer.Length - filled)) > 0)
        {
            filled += read;
            int start = 0;
            int lineLength;
            while ((lineLength = buffer.AsSpan(start, filled - start).IndexOf(JsonLines.NewLine)) >= 0)
            {
                string line = Encoding.UTF8.GetString(buffer, start, lineLength);
                if (this._offset == 0)
                {
                    this.CompleteReads++;
                }

                start += lineLength + 1;
                this._offset += lineLength + 1;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (JsonLines.Parse<T>(line) is { } record)
                {
                    add(record);
                }
                else
                {
                    this.SkippedLines++;
                }
            }

            // What is left is the beginning of a line; its rest comes with the next piece.
            filled -= start;
            buffer.AsSpan(start, filled).CopyTo(buffer);
            if (filled == buffer.Length)
            {
                Array.Resize(ref buffer, 2 * buffer.Length);
            }
        }

        JsonLines.LogSkipped(logger, path, this.SkippedLines - skippedBefore);
    }
}
