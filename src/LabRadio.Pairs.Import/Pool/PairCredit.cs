// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Pairs.Import.Exports;

namespace LabRadio.Pairs.Import.Pool;

/// <summary>The public sentence URL and the credit line of a pair.</summary>
internal static class PairCredit
{
    /// <summary>The path of the public sentence page, followed by the pair id.</summary>
    public const string SentencePath = "/en/sentences/show/";

    /// <summary>The public sentence URL on the clip host.</summary>
    /// <param name="clipHost">The clip host origin.</param>
    /// <param name="pairId">The pair id.</param>
    /// <returns>The URL.</returns>
    public static string SourceUrl(Uri clipHost, long pairId) =>
        clipHost.GetLeftPart(UriPartial.Authority) + SentencePath + pairId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The credit line of a pair.</summary>
    /// <param name="sourceUrl">The public sentence URL.</param>
    /// <param name="pair">The pair.</param>
    /// <returns>The credit line.</returns>
    public static string Credit(string sourceUrl, JoinedPair pair) =>
        $"Tatoeba, {sourceUrl}; audio: {pair.Contributor}, {pair.AudioLicence}, loudness-normalised; text: {pair.TextLicence}";
}
