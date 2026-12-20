// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace LabRadio.Pairs.Import.Exports;

/// <summary>A recording row of the audio export.</summary>
/// <param name="SentenceId">The sentence id.</param>
/// <param name="AudioId">The audio id.</param>
/// <param name="Contributor">The recording contributor, as exported.</param>
/// <param name="Licence">The recording licence, as exported.</param>
internal sealed record AudioRow(long SentenceId, long AudioId, string Contributor, string Licence);

/// <summary>The rows of the exports that the join uses.</summary>
/// <param name="Japanese">The Japanese sentences by id, text as exported.</param>
/// <param name="English">The English sentences by id, text as exported.</param>
/// <param name="Links">The link rows, two sentence ids in either order.</param>
/// <param name="Audio">The recording rows.</param>
/// <param name="Cc0">The ids of the CC0 sentences, or null when the CC0 export is absent.</param>
/// <param name="LinesSkipped">The skipped lines per file name.</param>
internal sealed record ExportRows(
    IReadOnlyDictionary<long, string> Japanese,
    IReadOnlyDictionary<long, string> English,
    IReadOnlyList<(long First, long Second)> Links,
    IReadOnlyList<AudioRow> Audio,
    IReadOnlySet<long>? Cc0,
    IReadOnlyDictionary<string, int> LinesSkipped);

/// <summary>
/// Reads the unpacked exports under their fixed names: tab-separated UTF-8, a leading byte order mark ignored, <c>\n</c> or
/// <c>\r\n</c>. A line with the wrong column count, an id that is not a number or an empty text is skipped and counted per file. A
/// missing required file, or a file with no valid line, is an <see cref="InvalidDataException"/> that names the file.
/// </summary>
internal static class ExportReader
{
    /// <summary>The file name of the Japanese sentences.</summary>
    public const string JapaneseFile = "jpn_sentences.tsv";

    /// <summary>The file name of the English sentences.</summary>
    public const string EnglishFile = "eng_sentences.tsv";

    /// <summary>The file name of the links between Japanese and English sentences.</summary>
    public const string LinksFile = "jpn-eng_links.tsv";

    /// <summary>The file name of the recordings, tab-separated as exported.</summary>
    public const string AudioFile = "sentences_with_audio.csv";

    /// <summary>The file name of the optional CC0 sentence list, tab-separated as exported.</summary>
    public const string Cc0File = "sentences_CC0.csv";

    private const int SentenceColumns = 3;
    private const int LinkColumns = 2;
    private const int AudioColumns = 5;
    private const int Cc0Columns = 4;

    /// <summary>Reads the exports of a folder.</summary>
    /// <param name="folder">The export folder.</param>
    /// <returns>The rows.</returns>
    /// <exception cref="InvalidDataException">A required file is missing, or a file has no valid line.</exception>
    public static ExportRows Read(string folder)
    {
        Dictionary<string, int> skipped = new(StringComparer.Ordinal);
        Dictionary<long, string> japanese = ReadSentences(folder, JapaneseFile, skipped);
        Dictionary<long, string> english = ReadSentences(folder, EnglishFile, skipped);
        List<(long, long)> links = [];
        ReadLines(folder, LinksFile, LinkColumns, skipped, c => TryId(c[0], out long a) & TryId(c[1], out long b) && Added(links, (a, b)));
        List<AudioRow> audio = [];
        ReadLines(folder, AudioFile, AudioColumns, skipped, c => TryId(c[0], out long sentence) & TryId(c[1], out long id) && Added(audio, new AudioRow(sentence, id, c[2], c[3])));
        HashSet<long>? cc0 = null;
        if (File.Exists(Path.Combine(folder, Cc0File)))
        {
            cc0 = [];
            ReadLines(folder, Cc0File, Cc0Columns, skipped, c => TryId(c[0], out long id) && Added(cc0, id));
        }

        return new ExportRows(japanese, english, links, audio, cc0, skipped);
    }

    private static Dictionary<long, string> ReadSentences(string folder, string file, Dictionary<string, int> skipped)
    {
        Dictionary<long, string> sentences = [];
        ReadLines(folder, file, SentenceColumns, skipped, c =>
        {
            bool valid = TryId(c[0], out long id) && c[2].Length > 0;
            if (valid)
            {
                sentences[id] = c[2];
            }

            return valid;
        });
        return sentences;
    }

    /// <summary>Reads the lines of a file; a line with the wrong column count, or that <paramref name="take"/> refuses, is counted as skipped.</summary>
    private static void ReadLines(string folder, string file, int columns, Dictionary<string, int> skipped, Func<string[], bool> take)
    {
        string path = Path.Combine(folder, file);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"The export {file} is missing.");
        }

        int taken = 0;
        int count = 0;
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            string[] cells = line.Split('\t');
            if (cells.Length == columns && take(cells))
            {
                taken++;
            }
            else
            {
                count++;
            }
        }

        skipped[file] = count;
        if (taken == 0)
        {
            throw new InvalidDataException($"The export {file} has no valid line.");
        }
    }

    private static bool Added<T>(ICollection<T> rows, T row)
    {
        rows.Add(row);
        return true;
    }

    private static bool TryId(string text, out long id) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
}
