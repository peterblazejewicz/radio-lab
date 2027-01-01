// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Configuration;

namespace LabRadio.Pairs.Import.Configuration;

/// <summary>The settings of the import of the pairs and of that of the stories. Failures name the key, never the value.</summary>
internal sealed class ImportSettings
{
    /// <summary>Configuration key of the origin of the audio route and of robots.txt.</summary>
    public const string ClipHostKey = "LabRadio:Import:ClipHost";

    /// <summary>Configuration key of the longest redirect chain.</summary>
    public const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";

    /// <summary>Configuration key of the largest body of a clip and of robots.txt.</summary>
    public const string MaxClipBytesKey = "LabRadio:Import:MaxClipBytes";

    /// <summary>Configuration key of the hand-written list of the stories.</summary>
    public const string StoryListKey = "LabRadio:Import:StoryList";

    /// <summary>Configuration key of the largest body of a story and of robots.txt of its host.</summary>
    public const string MaxStoryBytesKey = "LabRadio:Import:MaxStoryBytes";

    /// <summary>Configuration key of the lowest loudness of a kept clip after normalisation.</summary>
    public const string LoudnessFloorKey = "LabRadio:Import:LoudnessFloor";

    /// <summary>Configuration key of the timeout of one request.</summary>
    public const string RequestTimeoutKey = "LabRadio:Import:RequestTimeout";

    /// <summary>Configuration key of the FFmpeg program path.</summary>
    public const string FfmpegPathKey = "LabRadio:Import:FfmpegPath";

    /// <summary>Configuration key of the import state root.</summary>
    public const string StateRootKey = "LabRadio:Import:StateRoot";

    /// <summary>Configuration key of the optional info URL of the User-Agent comment.</summary>
    public const string InfoUrlKey = "LabRadio:Import:InfoUrl";

    private const int MinRedirectLimit = 0;
    private const int MaxRedirectLimit = 10;
    private const int MinClipBytes = 524288;
    private const int MaxClipBytesLimit = 16777216;
    private const int MinStoryBytes = 1;
    private const int MaxStoryBytesLimit = 67108864;
    private const double MinLoudnessFloor = -30;
    private const double MaxLoudnessFloor = -16;
    private static readonly TimeSpan s_minRequestTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxRequestTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Gets the origin of the audio route and of robots.txt: <c>https</c>, no path, query or fragment.</summary>
    public Uri ClipHost { get; private set; } = null!;

    /// <summary>Gets the longest redirect chain (0 to 10).</summary>
    public int RedirectLimit { get; private set; }

    /// <summary>Gets the largest body in bytes (524288 to 16777216).</summary>
    public int MaxClipBytes { get; private set; }

    /// <summary>Gets the absolute path of the existing list of the stories.</summary>
    public string StoryList { get; private set; } = string.Empty;

    /// <summary>Gets the largest body in bytes of a story (1 to 67108864).</summary>
    public int MaxStoryBytes { get; private set; }

    /// <summary>Gets the lowest loudness in LUFS of a kept clip after normalisation (-30 to -16).</summary>
    public double LoudnessFloor { get; private set; }

    /// <summary>Gets the timeout of one request (1 to 120 s).</summary>
    public TimeSpan RequestTimeout { get; private set; }

    /// <summary>Gets the absolute path of an existing FFmpeg file.</summary>
    public string FfmpegPath { get; private set; } = string.Empty;

    /// <summary>Gets the absolute path of the existing, writable import state root.</summary>
    public string StateRoot { get; private set; } = string.Empty;

    /// <summary>Gets the absolute <c>https</c> info URL, or null when unset (the User-Agent then has no comment).</summary>
    public Uri? InfoUrl { get; private set; }

    /// <summary>Reads the settings of the pairs import from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        if (SettingParser.TryHttpsUrl(configuration[ClipHostKey], out Uri? host) && SettingParser.HasNoPath(host) && SettingParser.HasNoQueryFragmentOrUserInfo(host))
        {
            this.ClipHost = host;
        }
        else
        {
            failures.Add($"{ClipHostKey} is missing or not an https origin without path, query, fragment or user information.");
        }

        this.MaxClipBytes = ReadBytes(configuration, MaxClipBytesKey, MinClipBytes, MaxClipBytesLimit, failures);
        this.PopulateShared(configuration, failures);
        return failures;
    }

    /// <summary>Reads the settings of the stories import from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> PopulateStories(IConfiguration configuration)
    {
        List<string> failures = [];
        this.StoryList = ReadExistingFile(configuration, StoryListKey, failures);
        this.MaxStoryBytes = ReadBytes(configuration, MaxStoryBytesKey, MinStoryBytes, MaxStoryBytesLimit, failures);
        this.PopulateShared(configuration, failures);
        return failures;
    }

    private static int ReadBytes(IConfiguration configuration, string key, int min, int max, List<string> failures)
    {
        if (SettingParser.TryWholeNumber(configuration[key], out int bytes) && bytes >= min && bytes <= max)
        {
            return bytes;
        }

        failures.Add($"{key} is missing or not a whole number of bytes from {min} to {max}.");
        return default;
    }

    private static string ReadExistingFile(IConfiguration configuration, string key, List<string> failures)
    {
        string? path = configuration[key];
        if (path is not null && Path.IsPathFullyQualified(path) && File.Exists(path))
        {
            return path;
        }

        failures.Add($"{key} is missing or not the absolute path of an existing file.");
        return string.Empty;
    }

    /// <summary>Reads the settings that both imports need.</summary>
    private void PopulateShared(IConfiguration configuration, List<string> failures)
    {
        if (SettingParser.TryWholeNumber(configuration[RedirectLimitKey], out int redirects) && redirects is >= MinRedirectLimit and <= MaxRedirectLimit)
        {
            this.RedirectLimit = redirects;
        }
        else
        {
            failures.Add($"{RedirectLimitKey} is missing or not a whole number from {MinRedirectLimit} to {MaxRedirectLimit}.");
        }

        if (double.TryParse(configuration[LoudnessFloorKey], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double floor)
            && floor is >= MinLoudnessFloor and <= MaxLoudnessFloor)
        {
            this.LoudnessFloor = floor;
        }
        else
        {
            failures.Add($"{LoudnessFloorKey} is missing or not a loudness from {MinLoudnessFloor} to {MaxLoudnessFloor} LUFS.");
        }

        this.RequestTimeout = SettingParser.ReadDuration(configuration, RequestTimeoutKey, s_minRequestTimeout, s_maxRequestTimeout, failures) ?? default;

        this.FfmpegPath = ReadExistingFile(configuration, FfmpegPathKey, failures);

        string? root = configuration[StateRootKey];
        if (SettingParser.IsWritableFolder(root))
        {
            this.StateRoot = root;
        }
        else
        {
            failures.Add($"{StateRootKey} is missing or not the absolute path of an existing, writable folder.");
        }

        string? info = configuration[InfoUrlKey];
        if (!string.IsNullOrEmpty(info))
        {
            if (SettingParser.TryHttpsUrl(info, out Uri? infoUrl))
            {
                this.InfoUrl = infoUrl;
            }
            else
            {
                failures.Add($"{InfoUrlKey} is set but not an absolute https URL.");
            }
        }
    }
}
