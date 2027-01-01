// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Shared.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the episode archive: its storage limit and the size of the stock. Failures name the key, never the value.</summary>
internal sealed class ArchiveSettings
{
    /// <summary>Configuration key of the storage limit of all episode files in bytes.</summary>
    public const string MaxBytesKey = "LabRadio:Archive:MaxBytes";

    /// <summary>Configuration key of the hours of episodes that have not aired up to which the stock is filled.</summary>
    public const string StockHoursKey = "LabRadio:Archive:StockHours";

    /// <summary>Configuration key of the most downloads a day for the stock.</summary>
    public const string StockDownloadsPerDayKey = "LabRadio:Archive:StockDownloadsPerDay";

    /// <summary>The smallest storage limit as a multiple of the episode size limit: room for one episode beside the download of the next.</summary>
    private const int MinEpisodes = 2;
    private const long MaxBytesLimit = 4398046511104;
    private const int MaxStockHours = 500;
    private const int MaxStockDownloadsPerDay = 60;

    /// <summary>Gets the storage limit of all episode files, part files included, in bytes (twice the episode size limit to 4398046511104).</summary>
    public long MaxBytes { get; private set; }

    /// <summary>Gets the hours of episodes that have not aired up to which the stock is filled (0 to 500; 0 turns the stock off).</summary>
    public int StockHours { get; private set; }

    /// <summary>Gets the most downloads a day for the stock (0 to 60; 0 turns the stock off).</summary>
    public int StockDownloadsPerDay { get; private set; }

    /// <summary>
    /// Reads the settings from configuration and returns the keys that are missing or invalid. The podcast settings report an invalid
    /// episode size limit; the lower bound of the storage limit is then 0.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        _ = SettingParser.TryWholeNumber(configuration[PodcastSettings.MaxEnclosureBytesKey], out int episodeBytes);
        if (long.TryParse(configuration[MaxBytesKey], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes)
            && bytes >= (long)MinEpisodes * episodeBytes
            && bytes <= MaxBytesLimit)
        {
            this.MaxBytes = bytes;
        }
        else
        {
            failures.Add($"{MaxBytesKey} is missing or not a whole number of bytes from {MinEpisodes} times {PodcastSettings.MaxEnclosureBytesKey} to {MaxBytesLimit}.");
        }

        if (SettingParser.TryWholeNumber(configuration[StockHoursKey], out int hours) && hours <= MaxStockHours)
        {
            this.StockHours = hours;
        }
        else
        {
            failures.Add($"{StockHoursKey} is missing or not a whole number from 0 to {MaxStockHours}.");
        }

        if (SettingParser.TryWholeNumber(configuration[StockDownloadsPerDayKey], out int downloads) && downloads <= MaxStockDownloadsPerDay)
        {
            this.StockDownloadsPerDay = downloads;
        }
        else
        {
            failures.Add($"{StockDownloadsPerDayKey} is missing or not a whole number from 0 to {MaxStockDownloadsPerDay}.");
        }

        return failures;
    }
}
