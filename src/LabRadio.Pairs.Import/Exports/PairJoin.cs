// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;
using LabRadio.Contracts;

namespace LabRadio.Pairs.Import.Exports;

/// <summary>A pair that passes the join, before its clip is stored.</summary>
/// <param name="PairId">The Japanese sentence id.</param>
/// <param name="Ja">The Japanese text, NFC-normalised.</param>
/// <param name="En">The English text, as exported.</param>
/// <param name="EnId">The lowest linked English sentence id.</param>
/// <param name="AudioId">The lowest audio id of a licensed recording with a contributor.</param>
/// <param name="Contributor">The recording contributor.</param>
/// <param name="AudioLicence">The recording licence, as exported.</param>
/// <param name="JaLength">The Unicode code points of <paramref name="Ja"/>.</param>
/// <param name="TextLicence">The text licence.</param>
internal sealed record JoinedPair(long PairId, string Ja, string En, long EnId, long AudioId, string Contributor, string AudioLicence, int JaLength, string TextLicence);

/// <summary>The counts of each join step.</summary>
/// <param name="JapaneseSentences">The Japanese sentences read.</param>
/// <param name="WithLicensedAudio">Of those, the ones with a licensed recording whose contributor is not empty.</param>
/// <param name="LinkedToEnglish">Of those, the ones linked to an English sentence.</param>
/// <param name="WithinLength">Of those, the ones within the length of the level filter.</param>
/// <param name="Pairs">The pairs.</param>
/// <param name="LinesSkipped">The skipped lines per export file.</param>
internal sealed record JoinCounts(int JapaneseSentences, int WithLicensedAudio, int LinkedToEnglish, int WithinLength, int Pairs, IReadOnlyDictionary<string, int> LinesSkipped);

/// <summary>The pairs of a join, by pair id, and its counts.</summary>
/// <param name="Pairs">The pairs in ascending pair id.</param>
/// <param name="Counts">The counts.</param>
internal sealed record JoinResult(IReadOnlyList<JoinedPair> Pairs, JoinCounts Counts);

/// <summary>
/// Joins the exports to pairs. A Japanese sentence is kept when it has a recording whose licence is exactly <c>CC BY</c> or
/// <c>CC BY-NC</c> with a version and whose contributor is not empty (the lowest such audio id), a link in either column order to a
/// sentence of the English file (the lowest such id), and an NFC text within the level filter. One pair per Japanese sentence.
/// </summary>
internal static partial class PairJoin
{
    /// <summary>Joins the exports.</summary>
    /// <param name="rows">The export rows.</param>
    /// <returns>The pairs and the counts.</returns>
    public static JoinResult Join(ExportRows rows)
    {
        Dictionary<long, AudioRow> audio = [];
        foreach (AudioRow row in rows.Audio.Where(r => rows.Japanese.ContainsKey(r.SentenceId) && r.Contributor.Length > 0 && AllowedLicence().IsMatch(r.Licence)))
        {
            if (!audio.TryGetValue(row.SentenceId, out AudioRow? kept) || row.AudioId < kept.AudioId)
            {
                audio[row.SentenceId] = row;
            }
        }

        Dictionary<long, long> english = [];
        foreach ((long first, long second) in rows.Links)
        {
            AddLink(rows, english, first, second);
            AddLink(rows, english, second, first);
        }

        List<JoinedPair> pairs = [];
        int linked = 0;
        foreach ((long id, AudioRow recording) in audio.OrderBy(a => a.Key))
        {
            if (!english.TryGetValue(id, out long enId))
            {
                continue;
            }

            linked++;
            string ja = rows.Japanese[id].Normalize(NormalizationForm.FormC);
            int length = ja.EnumerateRunes().Count();
            if (length <= PairRecord.LevelFilter)
            {
                pairs.Add(new JoinedPair(id, ja, rows.English[enId], enId, recording.AudioId, recording.Contributor, recording.Licence, length, TextLicence.Of(rows.Cc0, id, enId)));
            }
        }

        return new JoinResult(pairs, new JoinCounts(rows.Japanese.Count, audio.Count, linked, pairs.Count, pairs.Count, rows.LinesSkipped));
    }

    /// <summary>Keeps the lowest English id linked to a Japanese id.</summary>
    private static void AddLink(ExportRows rows, Dictionary<long, long> english, long japaneseId, long englishId)
    {
        if (rows.Japanese.ContainsKey(japaneseId) && rows.English.ContainsKey(englishId) && (!english.TryGetValue(japaneseId, out long kept) || englishId < kept))
        {
            english[japaneseId] = englishId;
        }
    }

    [GeneratedRegex(@"^CC BY(-NC)? [0-9]+(\.[0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedLicence();
}
