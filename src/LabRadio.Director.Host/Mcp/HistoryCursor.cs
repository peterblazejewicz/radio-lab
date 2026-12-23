// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The continuation of <c>history</c>: base64url without padding of <c>1.&lt;offset&gt;.&lt;fingerprint&gt;</c>, where the offset
/// counts the matching records already returned and the fingerprint is the first 16 lower-case hex digits of the SHA-256 of the
/// filter text.
/// </summary>
internal static class HistoryCursor
{
    private const string Version = "1";
    private const char Separator = '.';
    private const int FingerprintLength = 16;

    /// <summary>Encodes a continuation.</summary>
    /// <param name="offset">The matching records already returned.</param>
    /// <param name="filter">The filter text.</param>
    /// <returns>The continuation.</returns>
    public static string Encode(int offset, string filter) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(string.Join(Separator, Version, offset.ToString(CultureInfo.InvariantCulture), Fingerprint(filter))));

    /// <summary>Decodes a continuation of a filter.</summary>
    /// <param name="continuation">The continuation.</param>
    /// <param name="filter">The filter text of the request.</param>
    /// <param name="offset">The offset when valid.</param>
    /// <returns>True when it decodes, has version 1, an offset of 0 or more and the fingerprint of the filter.</returns>
    public static bool TryDecode(string continuation, string filter, out int offset)
    {
        offset = 0;
        string text;
        try
        {
            text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(continuation));
        }
        catch (FormatException)
        {
            return false;
        }

        string[] parts = text.Split(Separator);
        return parts.Length == 3
            && parts[0] == Version
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out offset)
            && parts[2] == Fingerprint(filter);
    }

    private static string Fingerprint(string filter) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(filter)))[..FingerprintLength];
}
