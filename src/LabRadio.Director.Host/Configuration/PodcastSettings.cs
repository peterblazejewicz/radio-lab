// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The enclosure download, fit and episode store settings of the podcast unit. Failures name the key, never the value.</summary>
internal sealed class PodcastSettings
{
    /// <summary>Configuration key of the largest enclosure body in bytes.</summary>
    public const string MaxEnclosureBytesKey = "LabRadio:Podcast:MaxEnclosureBytes";

    /// <summary>Configuration key of the longest redirect chain of an enclosure download.</summary>
    public const string EnclosureRedirectLimitKey = "LabRadio:Podcast:EnclosureRedirectLimit";

    /// <summary>Configuration key of the time the fit check keeps free besides the episode.</summary>
    public const string FitAllowanceKey = "LabRadio:Podcast:FitAllowance";

    /// <summary>Configuration key of the most episode records that the store of a show keeps besides the requested ones.</summary>
    public const string MaxEpisodesPerShowKey = "LabRadio:Podcast:MaxEpisodesPerShow";

    private const int MinEnclosureBytes = 1048576;
    private const int MaxEnclosureBytesLimit = 268435456;
    private const int MinRedirectLimit = 0;
    private const int MaxRedirectLimit = 10;
    private const int MinEpisodesPerShow = 1;
    private const int MaxEpisodesPerShowLimit = 5000;

    private static readonly TimeSpan s_minFitAllowance = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_maxFitAllowance = TimeSpan.FromMinutes(30);

    /// <summary>Gets the largest enclosure body in bytes (1048576 to 268435456).</summary>
    public int MaxEnclosureBytes { get; private set; }

    /// <summary>Gets the longest redirect chain of an enclosure download (0 to 10).</summary>
    public int EnclosureRedirectLimit { get; private set; }

    /// <summary>Gets the time the fit check keeps free besides the episode (30 s to 30 min).</summary>
    public TimeSpan FitAllowance { get; private set; }

    /// <summary>Gets the most episode records that the store of a show keeps besides the requested ones (1 to 5000).</summary>
    public int MaxEpisodesPerShow { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (SettingParser.TryWholeNumber(configuration[MaxEnclosureBytesKey], out int bytes) && bytes is >= MinEnclosureBytes and <= MaxEnclosureBytesLimit)
        {
            this.MaxEnclosureBytes = bytes;
        }
        else
        {
            failures.Add($"{MaxEnclosureBytesKey} is missing or not a whole number of bytes from {MinEnclosureBytes} to {MaxEnclosureBytesLimit}.");
        }

        if (SettingParser.TryWholeNumber(configuration[EnclosureRedirectLimitKey], out int redirects) && redirects is >= MinRedirectLimit and <= MaxRedirectLimit)
        {
            this.EnclosureRedirectLimit = redirects;
        }
        else
        {
            failures.Add($"{EnclosureRedirectLimitKey} is missing or not a whole number from {MinRedirectLimit} to {MaxRedirectLimit}.");
        }

        if (SettingParser.TryWholeNumber(configuration[MaxEpisodesPerShowKey], out int episodes) && episodes is >= MinEpisodesPerShow and <= MaxEpisodesPerShowLimit)
        {
            this.MaxEpisodesPerShow = episodes;
        }
        else
        {
            failures.Add($"{MaxEpisodesPerShowKey} is missing or not a whole number from {MinEpisodesPerShow} to {MaxEpisodesPerShowLimit}.");
        }

        this.FitAllowance = SettingParser.ReadDuration(configuration, FitAllowanceKey, s_minFitAllowance, s_maxFitAllowance, failures) ?? default;
        return failures;
    }
}
