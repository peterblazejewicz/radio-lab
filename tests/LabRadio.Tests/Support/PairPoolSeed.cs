// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Pairs.Import.Exports;
using LabRadio.Pairs.Import.Pool;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// Writes a hand-written pair pool into a director state root: invented ids and placeholder text, never Tatoeba data, and a generated
/// clip per record under <c>audio/&lt;audio_key&gt;.wav</c>.
/// </summary>
internal static class PairPoolSeed
{
    /// <summary>The sample rate of the generated clips.</summary>
    public const int SampleRate = 24000;

    /// <summary>The placeholder origin of the sentence URLs.</summary>
    public const string ClipHost = "https://tatoeba.example";

    /// <summary>The start of every placeholder English text.</summary>
    public const string EnglishPrefix = "Placeholder sentence ";

    /// <summary>A record with placeholder text: the Japanese text has <paramref name="jaLength"/> code points, the English names the id.</summary>
    /// <param name="pairId">The pair id.</param>
    /// <param name="jaLength">The code points of the Japanese text.</param>
    /// <param name="audioKey">The clip's audio key.</param>
    /// <param name="seconds">The clip's length.</param>
    /// <returns>The record.</returns>
    public static PairRecord Record(long pairId, int jaLength, string audioKey, double seconds)
    {
        string sourceUrl = PairCredit.SourceUrl(new Uri(ClipHost), pairId);
        JoinedPair pair = new(pairId, new string('ア', jaLength), EnglishPrefix + pairId + ".", pairId + 100000, pairId + 200000, "<contributor>", "CC BY 4.0", jaLength, TextLicence.CcBy);
        return new PairRecord(
            pairId,
            pair.Ja,
            pair.En,
            pair.EnId,
            pair.AudioId,
            audioKey,
            seconds,
            jaLength,
            sourceUrl,
            PairCredit.Credit(sourceUrl, pair),
            pair.TextLicence,
            pair.AudioLicence,
            -16.0,
            -2.3);
    }

    /// <summary>
    /// Writes one record and one mono clip per pair, then the pool file with one record per line. Each clip is one second plus as
    /// many samples as its position, so every clip has its own audio key.
    /// </summary>
    /// <param name="stateRoot">The director state root.</param>
    /// <param name="pairs">The pair ids and Japanese lengths, in pool order.</param>
    /// <param name="withoutClip">A pair whose clip is not written.</param>
    /// <param name="wrongRiffSize">A pair whose clip's RIFF size does not match its file length.</param>
    /// <returns>The records, in pool order.</returns>
    public static async Task<IReadOnlyList<PairRecord>> WriteAsync(
        string stateRoot,
        IReadOnlyList<(long PairId, int JaLength)> pairs,
        long? withoutClip = null,
        long? wrongRiffSize = null)
    {
        StateRootPaths paths = new(stateRoot);
        List<PairRecord> records = [];
        for (int i = 0; i < pairs.Count; i++)
        {
            (long pairId, int jaLength) = pairs[i];
            int samples = SampleRate + i;
            string key = TestClips.Write(paths.Audio, channels: 1, SampleRate, samples);
            if (pairId == withoutClip)
            {
                File.Delete(paths.AudioFile(key));
            }
            else if (pairId == wrongRiffSize)
            {
                byte[] wav = await File.ReadAllBytesAsync(paths.AudioFile(key), TestContext.Current.CancellationToken).ConfigureAwait(false);
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8 + 4);
                await File.WriteAllBytesAsync(paths.AudioFile(key), wav, TestContext.Current.CancellationToken).ConfigureAwait(false);
            }

            records.Add(Record(pairId, jaLength, key, samples / (double)SampleRate));
        }

        await WritePoolAsync(stateRoot, records.Select(r => JsonSerializer.Serialize(r, RecordJson.Options))).ConfigureAwait(false);
        return records;
    }

    /// <summary>Writes the pool file from raw lines, each ended by <c>\n</c>.</summary>
    /// <param name="stateRoot">The director state root.</param>
    /// <param name="lines">The lines.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public static Task WritePoolAsync(string stateRoot, IEnumerable<string> lines)
    {
        string pool = new StateRootPaths(stateRoot).PairPool;
        Directory.CreateDirectory(Path.GetDirectoryName(pool)!);
        return File.WriteAllTextAsync(pool, string.Concat(lines.Select(l => l + "\n")), TestContext.Current.CancellationToken);
    }
}
