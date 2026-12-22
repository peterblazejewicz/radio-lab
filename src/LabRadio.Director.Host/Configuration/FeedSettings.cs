// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Director.Host.Configuration;

/// <summary>
/// The fetch settings of every feed and robots.txt read. Failures name the key, never the value. The feed URL and the item age
/// limit moved into the feed list: a present old key, whatever its value, stops start-up and names its feed list key.
/// </summary>
internal sealed class FeedSettings
{
    /// <summary>Configuration key of the optional info URL of the User-Agent comment.</summary>
    public const string InfoUrlKey = "LabRadio:Feed:InfoUrl";

    /// <summary>Configuration key of the timeout of one request.</summary>
    public const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";

    /// <summary>Configuration key of the longest redirect chain.</summary>
    public const string RedirectLimitKey = "LabRadio:Feed:RedirectLimit";

    /// <summary>Configuration key of the largest decompressed body of robots.txt and the feed.</summary>
    public const string MaxBodyBytesKey = "LabRadio:Feed:MaxBodyBytes";

    /// <summary>Configuration key of the time an aired item is kept in the item store, so the as-run log joins to it.</summary>
    public const string JoinWindowKey = "LabRadio:Feed:JoinWindow";

    /// <summary>The removed key of the feed URL, now <c>LabRadio:Feeds:0:Url</c>.</summary>
    private const string RemovedUrlKey = "LabRadio:Feed:Url";

    /// <summary>The removed key of the item age limit, now <c>LabRadio:Feeds:&lt;n&gt;:MaxItemAge</c>.</summary>
    private const string RemovedMaxItemAgeKey = "LabRadio:Feed:MaxItemAge";

    private const int MinRedirectLimit = 0;
    private const int MaxRedirectLimit = 10;
    private const int MinBodyBytes = 524288;
    private const int MaxBodyBytesLimit = 16777216;

    private static readonly TimeSpan s_minRequestTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxRequestTimeout = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan s_minJoinWindow = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_maxJoinWindow = TimeSpan.FromDays(60);

    /// <summary>Gets the absolute <c>https</c> info URL, or null when unset (the User-Agent then has no comment).</summary>
    public Uri? InfoUrl { get; private set; }

    /// <summary>Gets the timeout of one request (1 to 120 s).</summary>
    public TimeSpan RequestTimeout { get; private set; }

    /// <summary>Gets the longest redirect chain (0 to 10).</summary>
    public int RedirectLimit { get; private set; }

    /// <summary>Gets the largest decompressed body in bytes (524288 to 16777216).</summary>
    public int MaxBodyBytes { get; private set; }

    /// <summary>Gets the time an aired item is kept in the item store (7 to 60 days).</summary>
    public TimeSpan JoinWindow { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (configuration[RemovedUrlKey] is not null)
        {
            failures.Add($"{RemovedUrlKey} is present, but it was removed; set {FeedListSettings.Key(0, FeedListSettings.UrlField)} instead.");
        }

        if (configuration[RemovedMaxItemAgeKey] is not null)
        {
            failures.Add($"{RemovedMaxItemAgeKey} is present, but it was removed; set {FeedListSettings.FeedsKey}:<n>:{FeedListSettings.MaxItemAgeField} instead.");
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

        this.RequestTimeout = DirectorSettings.ReadDuration(configuration, RequestTimeoutKey, s_minRequestTimeout, s_maxRequestTimeout, failures) ?? default;
        this.JoinWindow = DirectorSettings.ReadDuration(configuration, JoinWindowKey, s_minJoinWindow, s_maxJoinWindow, failures) ?? default;

        if (TryInt(configuration[RedirectLimitKey], out int redirects) && redirects is >= MinRedirectLimit and <= MaxRedirectLimit)
        {
            this.RedirectLimit = redirects;
        }
        else
        {
            failures.Add($"{RedirectLimitKey} is missing or not a whole number from {MinRedirectLimit} to {MaxRedirectLimit}.");
        }

        if (TryInt(configuration[MaxBodyBytesKey], out int bytes) && bytes is >= MinBodyBytes and <= MaxBodyBytesLimit)
        {
            this.MaxBodyBytes = bytes;
        }
        else
        {
            failures.Add($"{MaxBodyBytesKey} is missing or not a whole number of bytes from {MinBodyBytes} to {MaxBodyBytesLimit}.");
        }

        return failures;
    }

    /// <summary>Parses an absolute <c>https</c> URL.</summary>
    /// <param name="text">The text.</param>
    /// <param name="url">The URL, or null when the text is not one.</param>
    /// <returns>Whether the text is an absolute <c>https</c> URL.</returns>
    internal static bool TryHttps(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps;

    private static bool TryInt(string? text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
