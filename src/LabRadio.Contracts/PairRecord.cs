// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>One Japanese–English sentence pair of the pool, with its normalised Japanese clip.</summary>
/// <param name="PairId">The id of the Japanese sentence; unique in the pool.</param>
/// <param name="Ja">The Japanese sentence, NFC-normalised; not empty.</param>
/// <param name="En">The English sentence, as exported; not empty.</param>
/// <param name="EnId">The lowest id of the English sentences linked to the Japanese one.</param>
/// <param name="AudioId">The lowest id of the recordings of the Japanese sentence that may be used.</param>
/// <param name="AudioKey">The SHA-256 of the normalised WAV, 64 lower-case hexadecimal characters; the clip is <c>audio/&lt;audio_key&gt;.wav</c>.</param>
/// <param name="Seconds">The length of the normalised WAV; greater than 0.</param>
/// <param name="JaLength">The Unicode code points of the Japanese sentence; at least 1.</param>
/// <param name="SourceUrl">The public URL of the Japanese sentence.</param>
/// <param name="Credit">The credit line of the pair: source, recording contributor and licence, and text licence.</param>
/// <param name="TextLicence">The licence of the two sentences.</param>
/// <param name="AudioLicence">The licence of the recording, as exported.</param>
/// <param name="LoudnessLufs">The integrated loudness of the clip after normalisation.</param>
/// <param name="TruePeakDbtp">The true peak of the clip after normalisation.</param>
/// <param name="Readings">The Japanese sentence in parts with readings; null and absent on the wire when the pair is not done or not judged.</param>
public sealed record PairRecord(
    long PairId,
    string Ja,
    string En,
    long EnId,
    long AudioId,
    string AudioKey,
    double Seconds,
    int JaLength,
    string SourceUrl,
    string Credit,
    string TextLicence,
    string AudioLicence,
    double LoudnessLufs,
    double TruePeakDbtp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReadingPart>? Readings = null)
{
    /// <summary>The most code points of a Japanese sentence for the listener's level; a longer pair is neither imported nor chosen (policy value).</summary>
    public const int LevelFilter = 20;

    /// <summary>Gets a pair id as text: decimal digits, as the ref id of an entry and in the sentence URL.</summary>
    /// <param name="pairId">The pair id.</param>
    /// <returns>The text.</returns>
    public static string RefId(long pairId) => pairId.ToString(CultureInfo.InvariantCulture);
}
