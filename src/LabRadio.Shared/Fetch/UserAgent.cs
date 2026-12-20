// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Shared.Fetch;

/// <summary>The User-Agent of every request: <c>LabRadio/&lt;major.minor.patch&gt;</c>, with the comment <c>(+&lt;info-url&gt;)</c> when an info URL is set.</summary>
public static class UserAgent
{
    /// <summary>The product token of the User-Agent and of robots.txt groups (policy value).</summary>
    public const string ProductToken = "LabRadio";

    /// <summary>Formats the User-Agent.</summary>
    /// <param name="version">The version; its revision is left out.</param>
    /// <param name="infoUrl">The info URL, or null.</param>
    /// <returns>The header value.</returns>
    public static string Format(Version version, Uri? infoUrl)
    {
        string product = string.Create(CultureInfo.InvariantCulture, $"{ProductToken}/{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");
        return infoUrl is null ? product : $"{product} (+{infoUrl.AbsoluteUri})";
    }
}
