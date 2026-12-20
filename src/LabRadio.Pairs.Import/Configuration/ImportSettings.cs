// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace LabRadio.Pairs.Import.Configuration;

/// <summary>The import settings. Failures name the key, never the value.</summary>
internal sealed class ImportSettings
{
    /// <summary>Configuration key of the origin of the audio route and of robots.txt.</summary>
    public const string ClipHostKey = "LabRadio:Import:ClipHost";

    /// <summary>Configuration key of the longest redirect chain.</summary>
    public const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";

    /// <summary>Configuration key of the largest body of a clip and of robots.txt.</summary>
    public const string MaxClipBytesKey = "LabRadio:Import:MaxClipBytes";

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
    private const double MinLoudnessFloor = -30;
    private const double MaxLoudnessFloor = -16;
    private static readonly TimeSpan s_minRequestTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxRequestTimeout = TimeSpan.FromSeconds(120);
    private static readonly string[] s_durationForms = [@"hh\:mm\:ss", @"d\.hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF", @"d\.hh\:mm\:ss\.FFFFFFF"];

    /// <summary>Gets the origin of the audio route and of robots.txt: <c>https</c>, no path, query or fragment.</summary>
    public Uri ClipHost { get; private set; } = null!;

    /// <summary>Gets the longest redirect chain (0 to 10).</summary>
    public int RedirectLimit { get; private set; }

    /// <summary>Gets the largest body in bytes (524288 to 16777216).</summary>
    public int MaxClipBytes { get; private set; }

    /// <summary>Gets the lowest loudness in LUFS of a kept clip after normalisation (-30 to -16).</summary>
    public double LoudnessFloor { get; private set; }

    /// <summary>Gets the timeout of one request (1 to 120 s).</summary>
    public TimeSpan RequestTimeout { get; private set; }

    /// <summary>Gets the absolute path of an existing FFmpeg file.</summary>
    public string FfmpegPath { get; private set; } = string.Empty;

    /// <summary>Gets the absolute path of the existing import state root.</summary>
    public string StateRoot { get; private set; } = string.Empty;

    /// <summary>Gets the absolute <c>https</c> info URL, or null when unset (the User-Agent then has no comment).</summary>
    public Uri? InfoUrl { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        if (TryHttps(configuration[ClipHostKey], out Uri? host) && host.AbsolutePath == "/" && host.Query.Length == 0 && host.Fragment.Length == 0)
        {
            this.ClipHost = host;
        }
        else
        {
            failures.Add($"{ClipHostKey} is missing or not an https origin without path, query or fragment.");
        }

        if (TryInt(configuration[RedirectLimitKey], out int redirects) && redirects is >= MinRedirectLimit and <= MaxRedirectLimit)
        {
            this.RedirectLimit = redirects;
        }
        else
        {
            failures.Add($"{RedirectLimitKey} is missing or not a whole number from {MinRedirectLimit} to {MaxRedirectLimit}.");
        }

        if (TryInt(configuration[MaxClipBytesKey], out int bytes) && bytes is >= MinClipBytes and <= MaxClipBytesLimit)
        {
            this.MaxClipBytes = bytes;
        }
        else
        {
            failures.Add($"{MaxClipBytesKey} is missing or not a whole number of bytes from {MinClipBytes} to {MaxClipBytesLimit}.");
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

        if (TimeSpan.TryParseExact(configuration[RequestTimeoutKey], s_durationForms, CultureInfo.InvariantCulture, out TimeSpan timeout)
            && timeout >= s_minRequestTimeout && timeout <= s_maxRequestTimeout)
        {
            this.RequestTimeout = timeout;
        }
        else
        {
            failures.Add($"{RequestTimeoutKey} is missing or not a duration from {s_minRequestTimeout:c} to {s_maxRequestTimeout:c}.");
        }

        string? ffmpeg = configuration[FfmpegPathKey];
        if (ffmpeg is not null && Path.IsPathFullyQualified(ffmpeg) && File.Exists(ffmpeg))
        {
            this.FfmpegPath = ffmpeg;
        }
        else
        {
            failures.Add($"{FfmpegPathKey} is missing or not the absolute path of an existing file.");
        }

        string? root = configuration[StateRootKey];
        if (root is not null && Path.IsPathFullyQualified(root) && Directory.Exists(root))
        {
            this.StateRoot = root;
        }
        else
        {
            failures.Add($"{StateRootKey} is missing or not the absolute path of an existing folder.");
        }

        string? info = configuration[InfoUrlKey];
        if (!string.IsNullOrEmpty(info))
        {
            if (TryHttps(info, out Uri? infoUrl))
            {
                this.InfoUrl = infoUrl;
            }
            else
            {
                failures.Add($"{InfoUrlKey} is set but not an absolute https URL.");
            }
        }

        return failures;
    }

    private static bool TryHttps(string? text, [NotNullWhen(true)] out Uri? url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps;

    private static bool TryInt(string? text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
