// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace LabRadio.Shared.Configuration;

/// <summary>The forms a setting value of any host may take. Each caller keeps its own range and, except for a duration range, its own message.</summary>
public static class SettingParser
{
    /// <summary>The written form of a duration setting, as failure messages name it.</summary>
    public const string DurationForm = "[d.]hh:mm:ss[.fff]";

    private const string LocalTimeFormat = "HH:mm";
    private const int MinTokenLength = 32;
    private const int MaxNodeNameLength = 256;

    /// <summary>The accepted forms of a duration. The standard format <c>c</c> would also read a bare number as days and <c>hh:mm</c> as hours and minutes.</summary>
    private static readonly string[] s_durationForms = [@"hh\:mm\:ss", @"d\.hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF", @"d\.hh\:mm\:ss\.FFFFFFF"];

    /// <summary>
    /// Reads a duration in the form <c>[d.]hh:mm:ss[.fff]</c> (invariant culture). A bare number, <c>hh:mm</c>, a sign or blank text is
    /// refused.
    /// </summary>
    /// <param name="text">The configured text.</param>
    /// <param name="value">The duration; zero when the text is refused.</param>
    /// <returns>True when the text is a duration in the accepted form.</returns>
    public static bool TryDuration(string? text, out TimeSpan value) =>
        TimeSpan.TryParseExact(text, s_durationForms, CultureInfo.InvariantCulture, out value);

    /// <summary>Reads a duration within an inclusive range, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="min">The smallest valid value.</param>
    /// <param name="max">The largest valid value.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The value, or null when it is missing or invalid.</returns>
    public static TimeSpan? ReadDuration(IConfiguration configuration, string key, TimeSpan min, TimeSpan max, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (TryDuration(configuration[key], out TimeSpan value) && value >= min && value <= max)
        {
            return value;
        }

        failures.Add($"{key} is missing or not a duration ({DurationForm}) from {min.TotalSeconds:0.###} to {max.TotalSeconds:0.###} s.");
        return null;
    }

    /// <summary>Reads a local time in the form <c>HH:mm</c>, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The value, or null when it is missing or invalid.</returns>
    public static TimeOnly? ReadLocalTime(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (TimeOnly.TryParseExact(configuration[key], LocalTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly value))
        {
            return value;
        }

        failures.Add($"{key} is missing or not a local time ({LocalTimeFormat}).");
        return null;
    }

    /// <summary>Reads an IANA time zone, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The time zone, or null when it is missing or invalid.</returns>
    public static TimeZoneInfo? ReadTimeZone(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        // A Windows id resolves on Windows and, through ICU, elsewhere too; only an IANA id is valid.
        if (TimeZoneInfo.TryFindSystemTimeZoneById(configuration[key] ?? string.Empty, out TimeZoneInfo? zone) && zone.HasIanaId)
        {
            return zone;
        }

        failures.Add($"{key} is missing or not an IANA time zone id.");
        return null;
    }

    /// <summary>Reads the node name of an audio sink, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The node name, or null when it is missing or invalid.</returns>
    public static string? ReadNodeName(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (configuration[key] is { Length: > 0 and <= MaxNodeNameLength } name
            && name[0] != '-'
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':'))
        {
            return name;
        }

        failures.Add($"{key} is missing or not a node name (1 to {MaxNodeNameLength} letters, digits, '.', '_', '-' or ':', not starting with '-').");
        return null;
    }

    /// <summary>Reads a token of at least 32 characters, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The token, or null when it is missing or too short.</returns>
    public static string? ReadToken(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (configuration[key] is { Length: >= MinTokenLength } token)
        {
            return token;
        }

        failures.Add($"{key} is missing or shorter than {MinTokenLength} characters.");
        return null;
    }

    /// <summary>Reads a boolean, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The value, or null when it is missing or invalid.</returns>
    public static bool? ReadBool(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (bool.TryParse(configuration[key], out bool value))
        {
            return value;
        }

        failures.Add($"{key} is missing or not a boolean.");
        return null;
    }

    /// <summary>Reads a whole number written as digits only: no sign and no white space.</summary>
    /// <param name="text">The configured text.</param>
    /// <param name="value">The number; zero when the text is refused.</param>
    /// <returns>True when the text is a whole number.</returns>
    public static bool TryWholeNumber(string? text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>Reads the index of a list entry from its configuration key: <c>0</c>, or digits with no leading zero.</summary>
    /// <param name="key">The key of the entry under its list.</param>
    /// <param name="index">The index.</param>
    /// <returns>True when the key is an index in that form.</returns>
    public static bool TryListIndex(string key, out int index)
    {
        ArgumentNullException.ThrowIfNull(key);
        return TryWholeNumber(key, out index) && (key.Length == 1 || key[0] != '0');
    }

    /// <summary>
    /// Reads the entry indices of a list that is numbered from 0 with no gap; adds a failure for each child key that is not an index and for
    /// each missing entry before the last one.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="listKey">The key of the list.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The indices that are there, in ascending order.</returns>
    public static SortedSet<int> ReadListIndices(IConfiguration configuration, string listKey, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        SortedSet<int> indices = [];
        foreach (IConfigurationSection entry in configuration.GetSection(listKey).GetChildren())
        {
            if (TryListIndex(entry.Key, out int index))
            {
                indices.Add(index);
            }
            else
            {
                failures.Add(NotAnIndex(listKey, entry.Key));
            }
        }

        for (int index = 0; index < indices.Max; index++)
        {
            if (!indices.Contains(index))
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{listKey}:{index} is missing; the list is numbered from 0 with no gap."));
            }
        }

        return indices;
    }

    /// <summary>The failure message for a child key of a list that is not an entry index.</summary>
    /// <param name="listKey">The key of the list.</param>
    /// <param name="entryKey">The child key.</param>
    /// <returns>The message.</returns>
    public static string NotAnIndex(string listKey, string entryKey) => $"{listKey}:{entryKey} is not an entry index (0, 1, 2, ...).";

    /// <summary>Reads an absolute <c>https</c> URL.</summary>
    /// <param name="text">The configured text.</param>
    /// <param name="url">The URL, or null when the text is not one.</param>
    /// <returns>True when the text is an absolute <c>https</c> URL.</returns>
    public static bool TryHttpsUrl(string? text, [NotNullWhen(true)] out Uri? url)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>Reads an absolute <c>http</c> or <c>https</c> URL.</summary>
    /// <param name="text">The configured text.</param>
    /// <param name="url">The URL, or null when the text is not one.</param>
    /// <returns>True when the text is an absolute <c>http</c> or <c>https</c> URL.</returns>
    public static bool TryHttpOrHttpsUrl(string? text, [NotNullWhen(true)] out Uri? url)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>
    /// Reads the base URL of a service on the same machine: <c>http</c> or <c>https</c>, a loopback host, and no path, query, fragment or
    /// user information.
    /// </summary>
    /// <param name="text">The configured text.</param>
    /// <param name="url">The URL, or null when the text is not one.</param>
    /// <returns>True when the text is such a URL.</returns>
    public static bool TryLoopbackBaseUrl(string? text, [NotNullWhen(true)] out Uri? url)
    {
        if (TryHttpOrHttpsUrl(text, out url) && url.IsLoopback && HasNoPath(url) && HasNoQueryFragmentOrUserInfo(url))
        {
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>The form a base URL is used in: no query, no fragment and one trailing slash.</summary>
    /// <param name="url">An absolute URL.</param>
    /// <returns>The base URL.</returns>
    public static Uri BaseUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return new Uri(url.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    /// <summary>Whether the path of a URL is <c>/</c>.</summary>
    /// <param name="url">An absolute URL.</param>
    /// <returns>True when the URL names no path.</returns>
    public static bool HasNoPath(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.AbsolutePath == "/";
    }

    /// <summary>Whether a URL has no query, no fragment (an empty one counts) and no user information.</summary>
    /// <param name="url">An absolute URL.</param>
    /// <returns>True when the URL has none of them.</returns>
    public static bool HasNoQueryFragmentOrUserInfo(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.Query.Length == 0 && url.Fragment.Length == 0 && url.UserInfo.Length == 0;
    }

    /// <summary>Whether a configured path is the absolute path of an existing folder.</summary>
    /// <param name="path">The configured path.</param>
    /// <returns>True when it is.</returns>
    public static bool IsExistingFolder([NotNullWhen(true)] string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path);

    /// <summary>Whether a configured path is an absolute path of an existing folder in which a file can be created; a probe file is made and removed.</summary>
    /// <param name="path">The configured path.</param>
    /// <returns>True when it is.</returns>
    public static bool IsWritableFolder([NotNullWhen(true)] string? path)
    {
        if (!IsExistingFolder(path))
        {
            return false;
        }

        try
        {
            string probe = Path.Combine(path, $".write-check-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
