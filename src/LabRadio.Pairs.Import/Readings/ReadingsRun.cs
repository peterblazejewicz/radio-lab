// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using DotNetG2P;
using DotNetG2P.MeCab;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>
/// One run of the readings command with valid settings: the pool and the log are read, the words of each sentence to do are found, the
/// model server is checked when a word needs it, and the licence text of the dictionary is stored. Then each sentence is judged and
/// written, the pool before the log: a stop between the two does one sentence again, the other order would lose its readings.
/// </summary>
/// <param name="settings">The validated settings.</param>
/// <param name="analyser">The analyser with its dictionary.</param>
/// <param name="judge">The model that judges the readings.</param>
/// <param name="time">The clock.</param>
/// <param name="console">The console of the progress lines, which hold no text of a sentence.</param>
/// <param name="logger">The logger of the failures.</param>
internal sealed class ReadingsRun(ReadingSettings settings, ITokenizer analyser, ReadingJudge judge, TimeProvider time, TextWriter console, ILogger logger)
{
    /// <summary>The reason of every word of a sentence for which the model gave no usable answer.</summary>
    private const string NotJudged = "not_judged";

    /// <summary>
    /// The version of the closed table, the finding of words and the alignment. Raise it with each change of them, except one that changes no
    /// sentence of a pool made with this version: the next run then does every sentence again.
    /// </summary>
    private const int RulesVersion = 1;

    private readonly ImportPaths _paths = new(settings.StateRoot);

    /// <summary>Runs the command to its exit code.</summary>
    /// <param name="cancellationToken">The token of Ctrl+C.</param>
    /// <returns>The exit code.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        (IReadOnlyList<PairRecord> records, int skipped) = JsonLines.ReadCounted<PairRecord>(this._paths.Pool, logger);
        if (skipped > 0)
        {
            logger.LogError("The pool has a line that does not parse, and a write would delete it.");
            return ImportApp.ConfigurationError;
        }

        ReadingVersions versions = this.Versions();
        Dictionary<long, ReadingVersions> recorded = [];

        // The lines of the other events lack the fields of this record, so they are skipped; their count says nothing.
        foreach (ReadingsRecord record in JsonLines.Read<ReadingsRecord>(this._paths.Log, NullLogger.Instance))
        {
            recorded[record.PairId] = record.Versions;
        }

        PairRecord[] pool = [.. records];
        List<(int Index, IReadOnlyList<SentenceWord> Words)> todo = [];
        for (int i = 0; i < pool.Length; i++)
        {
            PairRecord pair = pool[i];
            bool done = pair.Readings is not null && ReadingPart.TextOf(pair.Readings) == pair.Ja && recorded.GetValueOrDefault(pair.PairId) == versions;
            if (!done)
            {
                todo.Add((i, ReadingAlignment.Align(pair.Ja, SentenceWords.Of(pair.Ja, analyser.Tokenize(pair.Ja))).Words));
            }
        }

        await console.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"Readings: {pool.Length} pairs, {todo.Count} to do.")).ConfigureAwait(false);
        ImportLog log = new(this._paths.Log, time);
        int finished = 0;
        int notJudged = 0;
        int exitCode = ImportApp.Success;
        string stop = "none";
        try
        {
            if (todo.Any(sentence => sentence.Words.Any(ReadingJudge.IsJudged)) && !await judge.HasModelAsync(cancellationToken).ConfigureAwait(false))
            {
                logger.LogError("{Key} is not a model that the server reports.", ReadingSettings.JudgeModelKey);
                return ImportApp.ConfigurationError;
            }

            if (todo.Count > 0)
            {
                byte[] notice = await File.ReadAllBytesAsync(Path.Combine(settings.DictionaryPath, ReadingSettings.NoticeFile), cancellationToken).ConfigureAwait(false);
                await AtomicFile.WriteAsync(this._paths.ReadingsNotice, (stream, token) => stream.WriteAsync(notice, token).AsTask(), CancellationToken.None).ConfigureAwait(false);
            }

            foreach ((int index, IReadOnlyList<SentenceWord> found) in todo)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PairRecord pair = pool[index];
                IReadOnlyList<SentenceWord>? judged = await judge.JudgeAsync(pair.Ja, found, cancellationToken).ConfigureAwait(false);
                IReadOnlyList<ReadingPart>? parts = judged is null ? null : ReadingAlignment.Align(pair.Ja, judged).Parts;
                IReadOnlyList<SentenceWord> words = judged ?? [.. found.Select(word => word with { Reading = null, Reason = NotJudged })];
                WordWithoutReading[] without = [.. words.Where(word => word.Reason is not null).Select(word => new WordWithoutReading(word.Start, word.Text, word.Reason!))];

                pool[index] = pair with { Readings = parts };
                await JsonLines.WriteAllAsync(this._paths.Pool, pool, CancellationToken.None).ConfigureAwait(false);
                await log.ReadingsAsync(pair.PairId, versions, without).ConfigureAwait(false);

                finished++;
                notJudged += judged is null ? 1 : 0;
                string reasons = without.Length == 0 ? string.Empty : $" ({string.Join(", ", without.Select(word => word.Reason).Distinct())})";
                await console.WriteLineAsync(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{finished}/{todo.Count}] pair {pair.PairId}: {words.Count - without.Length} words with a reading, {without.Length} without{reasons}")).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException)
        {
            // The message of the exception can hold the address.
            logger.LogError("{Key}: the model server does not answer.", ReadingSettings.JudgeUrlKey);
            exitCode = ReadingsApp.ModelServerUnreachable;
            stop = "model server unreachable";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            exitCode = ImportApp.Interrupted;
            stop = "interrupted";
        }

        await console.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Readings ended: done {finished - notJudged}, not judged {notJudged}, left {todo.Count - finished}; stop {stop}.")).ConfigureAwait(false);
        return exitCode;
    }

    private ReadingVersions Versions()
    {
        using FileStream dictionary = File.OpenRead(Path.Combine(settings.DictionaryPath, ReadingSettings.WordsFile));
        return new ReadingVersions(
            typeof(MeCabTokenizer).Assembly.GetName().Version!.ToString(),
            Convert.ToHexStringLower(SHA256.HashData(dictionary)),
            RulesVersion,
            judge.PromptSha256,
            settings.JudgeModel);
    }
}
