// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace LabRadio.Speech.Host.FrontEnd;

/// <summary>The phoneme symbols of the model's <c>tokens.txt</c> (lines <c>&lt;symbol&gt; &lt;id&gt;</c>), as codepoints.</summary>
internal sealed class TokenMap
{
    private const int CombiningCedilla = 0x0327;
    private const int CCedilla = 0x00E7;

    private readonly HashSet<int> _codepoints;

    private TokenMap(HashSet<int> codepoints) => this._codepoints = codepoints;

    /// <summary>Gets the number of symbols.</summary>
    public int Count => this._codepoints.Count;

    /// <summary>Reads a token file; the symbol is everything before the last space, so the space symbol is kept.</summary>
    /// <param name="path">The token file.</param>
    public static TokenMap Load(string path)
    {
        HashSet<int> codepoints = [];
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            int split = line.LastIndexOf(' ');
            if (split <= 0)
            {
                continue;
            }

            foreach (Rune rune in line[..split].EnumerateRunes())
            {
                codepoints.Add(rune.Value);
            }
        }

        return new TokenMap(codepoints);
    }

    /// <summary>Converts phonemes to codepoints and merges <c>c</c> + U+0327 into <c>ç</c>, as sherpa-onnx does.</summary>
    /// <param name="phonemes">The IPA string.</param>
    /// <returns>The codepoints.</returns>
    public static int[] ToCodepoints(string phonemes)
    {
        List<int> codepoints = [];
        foreach (Rune rune in phonemes.EnumerateRunes())
        {
            if (rune.Value == CombiningCedilla && codepoints.Count > 0 && codepoints[^1] == 'c')
            {
                codepoints[^1] = CCedilla;
            }
            else
            {
                codepoints.Add(rune.Value);
            }
        }

        return [.. codepoints];
    }

    /// <summary>Checks whether the model has a token for the codepoint.</summary>
    /// <param name="codepoint">The codepoint.</param>
    public bool Contains(int codepoint) => this._codepoints.Contains(codepoint);
}
