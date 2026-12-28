// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the podcast settings: the enclosure size cap, the enclosure redirect limit, the fit allowance and the episode records of a show.</summary>
public sealed class PodcastSettingsTests : IDisposable
{
    private const string MaxEnclosureBytesKey = "LabRadio:Podcast:MaxEnclosureBytes";
    private const string EnclosureRedirectLimitKey = "LabRadio:Podcast:EnclosureRedirectLimit";
    private const string FitAllowanceKey = "LabRadio:Podcast:FitAllowance";
    private const string MaxEpisodesPerShowKey = "LabRadio:Podcast:MaxEpisodesPerShow";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-podcast-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each value out of its range stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="key">The changed key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(MaxEnclosureBytesKey, "1048575")]
    [InlineData(MaxEnclosureBytesKey, "268435457")]
    [InlineData(EnclosureRedirectLimitKey, "-1")]
    [InlineData(EnclosureRedirectLimitKey, "11")]
    [InlineData(FitAllowanceKey, "00:00:29")]
    [InlineData(FitAllowanceKey, "00:30:01")]
    [InlineData(MaxEpisodesPerShowKey, "5001")]
    public async Task Start_EachValueOutOfRange_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>A show with no episode record stops start-up and names the key.</summary>
    [Fact]
    public async Task Start_ZeroEpisodesPerShow_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[MaxEpisodesPerShowKey] = "0";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(MaxEpisodesPerShowKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The bounds of every range are accepted and read.</summary>
    /// <param name="maxBytes">The enclosure size cap.</param>
    /// <param name="redirects">The enclosure redirect limit.</param>
    /// <param name="maxEpisodes">The episode records of a show.</param>
    /// <param name="allowance">The fit allowance.</param>
    /// <param name="allowanceSeconds">The expected fit allowance in seconds.</param>
    [Theory]
    [InlineData(1048576, 0, 1, "00:00:30", 30)]
    [InlineData(268435456, 10, 5000, "00:30:00", 30 * 60)]
    public async Task Start_BoundValues_AreAcceptedAndReadAsync(int maxBytes, int redirects, int maxEpisodes, string allowance, int allowanceSeconds)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[MaxEnclosureBytesKey] = maxBytes.ToString(CultureInfo.InvariantCulture);
                v[EnclosureRedirectLimitKey] = redirects.ToString(CultureInfo.InvariantCulture);
                v[MaxEpisodesPerShowKey] = maxEpisodes.ToString(CultureInfo.InvariantCulture);
                v[FitAllowanceKey] = allowance;
            }).ConfigureAwait(true);

        // Act
        PodcastSettings settings = host.Services.GetRequiredService<IOptions<PodcastSettings>>().Value;

        // Assert
        Assert.Equal(maxBytes, settings.MaxEnclosureBytes);
        Assert.Equal(redirects, settings.EnclosureRedirectLimit);
        Assert.Equal(maxEpisodes, settings.MaxEpisodesPerShow);
        Assert.Equal(TimeSpan.FromSeconds(allowanceSeconds), settings.FitAllowance);
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
