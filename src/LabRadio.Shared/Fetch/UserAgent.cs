// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Reflection;

namespace LabRadio.Shared.Fetch;

/// <summary>The User-Agent of every request: <c>LabRadio/&lt;major.minor.patch&gt;</c>, with the comment <c>(+&lt;info-url&gt;)</c> when an info URL is set.</summary>
public static class UserAgent
{
    /// <summary>The product token of the User-Agent and of robots.txt groups (policy value).</summary>
    public const string ProductToken = "LabRadio";

    /// <summary>Formats the User-Agent of a program from the version of its assembly.</summary>
    /// <param name="assembly">The assembly; one without a version counts as 0.0.0.</param>
    /// <param name="infoUrl">The info URL, or null.</param>
    /// <returns>The header value.</returns>
    public static string Format(Assembly assembly, Uri? infoUrl) => Format(assembly.GetName().Version, infoUrl);

    /// <summary>Formats the User-Agent.</summary>
    /// <param name="version">The version; its revision is left out. Null gives 0.0.0.</param>
    /// <param name="infoUrl">The info URL, or null.</param>
    /// <returns>The header value.</returns>
    public static string Format(Version? version, Uri? infoUrl)
    {
        string product = $"{ProductToken}/{VersionText(version)}";
        return infoUrl is null ? product : $"{product} (+{infoUrl.AbsoluteUri})";
    }

    /// <summary>The text of a version: <c>major.minor.patch</c>.</summary>
    /// <param name="version">The version; its revision is left out. Null gives 0.0.0.</param>
    /// <returns>The text.</returns>
    public static string VersionText(Version? version) =>
        version is null ? "0.0.0" : string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");
}
