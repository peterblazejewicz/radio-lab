// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using LabRadio.Shared.Storage;

namespace LabRadio.Writer.Host.Replay;

/// <summary>One answered writer call.</summary>
/// <param name="Key">The replay key (<see cref="ReplayCorpus.Key"/>).</param>
/// <param name="PromptSha256">The frozen prompt hash.</param>
/// <param name="Input">The writer input text: the rendered user message.</param>
/// <param name="Response">The reply text.</param>
/// <param name="Reasoning">The reasoning text, when the reply had any.</param>
/// <param name="FinishReason">The finish reason as returned.</param>
/// <param name="ModelFile">The model file name (<c>LabRadio:Model:File</c>).</param>
/// <param name="At">The time of the record.</param>
internal sealed record ReplayRecord(string Key, string PromptSha256, string Input, string Response, string? Reasoning, string? FinishReason, string ModelFile, DateTimeOffset At);

/// <summary>
/// The writer replay corpus <c>replay/writer.jsonl</c>: appended by the recording client,
/// read by the replay client; on load the last record per key wins.
/// </summary>
/// <param name="stateRoot">The state root folder.</param>
/// <param name="logger">The logger of skipped lines and of a corpus that cannot be read.</param>
internal sealed class ReplayCorpus(string stateRoot, ILogger<ReplayCorpus> logger)
{
    private readonly string _path = Path.Combine(stateRoot, "replay", "writer.jsonl");

    /// <summary>
    /// The replay key: lower-case hex SHA-256 over UTF-8 <c>&lt;prompt sha256&gt;\n&lt;writer input text&gt;\n&lt;model file&gt;</c>; no
    /// programme id and no time, so two preparations from the same items share their keys.
    /// </summary>
    /// <param name="promptSha256">The frozen prompt hash.</param>
    /// <param name="input">The writer input text (the rendered user message).</param>
    /// <param name="modelFile">The model file name.</param>
    /// <returns>The key.</returns>
    public static string Key(string promptSha256, string input, string modelFile) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(promptSha256 + "\n" + input + "\n" + modelFile)));

    /// <summary>Appends one record.</summary>
    /// <param name="record">The record.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>A task that completes when the line is flushed.</returns>
    public Task AppendAsync(ReplayRecord record, CancellationToken cancellationToken) =>
        JsonLines.AppendAsync(this._path, record, cancellationToken);

    /// <summary>Reads the records by key; the last record per key wins, and a line that does not parse is skipped and counted.</summary>
    /// <returns>The records by key; empty when the corpus does not exist or cannot be read.</returns>
    public IReadOnlyDictionary<string, ReplayRecord> Load()
    {
        Dictionary<string, ReplayRecord> records = new(StringComparer.Ordinal);
        try
        {
            foreach (ReplayRecord record in JsonLines.Read<ReplayRecord>(this._path, logger))
            {
                records[record.Key] = record;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type only: the message of a file error holds a path, and as an exception it would reach the spans of the call.
            logger.LogWarning("The replay corpus cannot be read, so it gives no record ({Failure}).", ex.GetType().Name);
        }

        return records;
    }
}
