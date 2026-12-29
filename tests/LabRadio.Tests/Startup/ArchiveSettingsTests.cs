// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Startup;

/// <summary>Tests for the archive settings: the storage limit of the episode files, and the hours and the downloads a day of the stock.</summary>
public sealed class ArchiveSettingsTests : IDisposable
{
    private const string MaxBytesKey = "LabRadio:Archive:MaxBytes";
    private const string StockHoursKey = "LabRadio:Archive:StockHours";
    private const string StockDownloadsPerDayKey = "LabRadio:Archive:StockDownloadsPerDay";
    private const string MaxEnclosureBytesKey = "LabRadio:Podcast:MaxEnclosureBytes";
    private const string EpisodeLimit = "134217728";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-archive-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// Each value out of its range stops start-up with exit 78 and one line that names the key, never the value. The smallest storage limit
    /// is twice the episode size limit of 134217728 bytes.
    /// </summary>
    /// <param name="key">The changed key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(MaxBytesKey, "268435455")]
    [InlineData(MaxBytesKey, "4398046511105")]
    [InlineData(MaxBytesKey, "10 GiB")]
    [InlineData(StockHoursKey, "501")]
    [InlineData(StockHoursKey, "-1")]
    [InlineData(StockDownloadsPerDayKey, "11")]
    [InlineData(StockDownloadsPerDayKey, "-1")]
    public async Task Start_EachValueOutOfRange_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values[MaxEnclosureBytesKey] = EpisodeLimit;
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The bounds of every range are accepted and read.</summary>
    /// <param name="maxBytes">The storage limit.</param>
    /// <param name="stockHours">The hours of the stock.</param>
    /// <param name="stockDownloads">The downloads a day of the stock.</param>
    [Theory]
    [InlineData(268435456, 0, 0)]
    [InlineData(4398046511104, 500, 10)]
    public async Task Start_BoundValues_AreAcceptedAndReadAsync(long maxBytes, int stockHours, int stockDownloads)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[MaxEnclosureBytesKey] = EpisodeLimit;
                v[MaxBytesKey] = maxBytes.ToString(CultureInfo.InvariantCulture);
                v[StockHoursKey] = stockHours.ToString(CultureInfo.InvariantCulture);
                v[StockDownloadsPerDayKey] = stockDownloads.ToString(CultureInfo.InvariantCulture);
            }).ConfigureAwait(true);

        // Act
        ArchiveSettings settings = host.Services.GetRequiredService<IOptions<ArchiveSettings>>().Value;

        // Assert
        Assert.Equal((maxBytes, stockHours, stockDownloads), (settings.MaxBytes, settings.StockHours, settings.StockDownloadsPerDay));
    }
}
