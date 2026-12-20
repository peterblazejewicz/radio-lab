// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the feed settings.</summary>
public sealed class FeedSettingsTests : IDisposable
{
    private const string UrlKey = "LabRadio:Feed:Url";
    private const string InfoUrlKey = "LabRadio:Feed:InfoUrl";
    private const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";
    private const string RedirectLimitKey = "LabRadio:Feed:RedirectLimit";
    private const string MaxBodyBytesKey = "LabRadio:Feed:MaxBodyBytes";
    private const string MaxItemAgeKey = "LabRadio:Feed:MaxItemAge";
    private const string JoinWindowKey = "LabRadio:Feed:JoinWindow";
    private const string PodcastBudgetKey = "LabRadio:Programme:PodcastBudget";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-feed-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required key missing stops start-up with exit 78 and one line that names it.</summary>
    [Theory]
    [InlineData(RequestTimeoutKey)]
    [InlineData(RedirectLimitKey)]
    [InlineData(MaxBodyBytesKey)]
    public async Task Start_EachRequiredKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>Each invalid or out-of-range value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Theory]
    [InlineData(InfoUrlKey, "http://info.example/radio")]
    [InlineData(InfoUrlKey, "not-a-url-value")]
    [InlineData(RequestTimeoutKey, "00:00:00.5")]
    [InlineData(RequestTimeoutKey, "00:02:00.001")]
    [InlineData(RedirectLimitKey, "-1")]
    [InlineData(RedirectLimitKey, "11")]
    [InlineData(RedirectLimitKey, "five")]
    [InlineData(MaxBodyBytesKey, "524287")]
    [InlineData(MaxBodyBytesKey, "16777217")]
    [InlineData(MaxBodyBytesKey, "1MiB")]
    public async Task Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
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

    /// <summary>A removed M1 key that is set stops start-up with exit 78 and one line that names its feed list key, never the value.</summary>
    [Theory]
    [InlineData(UrlKey, "https://feed.example/rss", "LabRadio:Feeds:0:Url")]
    [InlineData(MaxItemAgeKey, "1.12:00:00", "LabRadio:Feeds:<n>:MaxItemAge")]
    public async Task Start_RemovedKeySet_Exits78AndNamesTheNewKeyAsync(string key, string value, string newKey)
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
        Assert.Contains(newKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>A removed M1 key that is present with an empty value also stops start-up and names its feed list key.</summary>
    [Theory]
    [InlineData(UrlKey, "LabRadio:Feeds:0:Url")]
    [InlineData(MaxItemAgeKey, "LabRadio:Feeds:<n>:MaxItemAge")]
    public async Task Start_RemovedKeyEmpty_Exits78AndNamesTheNewKeyAsync(string key, string newKey)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = string.Empty;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.Contains(newKey, line, StringComparison.Ordinal);
    }

    /// <summary>An unset info URL is valid: the one optional key.</summary>
    [Fact]
    public async Task Start_InfoUrlUnset_IsAcceptedAsNullAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer(), adjust: v => v.Remove(InfoUrlKey)).ConfigureAwait(true);

        // Act
        FeedSettings settings = host.Services.GetRequiredService<IOptions<FeedSettings>>().Value;

        // Assert
        Assert.Null(settings.InfoUrl);
    }

    /// <summary>The limits of every range are accepted and read.</summary>
    [Fact]
    public async Task Start_LimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[InfoUrlKey] = "https://info.example/radio";
                v[RequestTimeoutKey] = "00:02:00";
                v[PodcastBudgetKey] = "00:02:01";
                v[PreparationLeadKey] = "00:20:00";
                v[RedirectLimitKey] = "0";
                v[MaxBodyBytesKey] = "16777216";
            }).ConfigureAwait(true);

        // Act
        FeedSettings settings = host.Services.GetRequiredService<IOptions<FeedSettings>>().Value;

        // Assert
        Assert.Equal(new Uri("https://info.example/radio"), settings.InfoUrl);
        Assert.Equal(TimeSpan.FromSeconds(120), settings.RequestTimeout);
        Assert.Equal(0, settings.RedirectLimit);
        Assert.Equal(16777216, settings.MaxBodyBytes);
    }

    /// <summary>The lower limits of the ranges are accepted and read.</summary>
    [Fact]
    public async Task Start_LowerLimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[RequestTimeoutKey] = "00:00:01";
                v[RedirectLimitKey] = "10";
                v[MaxBodyBytesKey] = "524288";
            }).ConfigureAwait(true);

        // Act
        FeedSettings settings = host.Services.GetRequiredService<IOptions<FeedSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), settings.RequestTimeout);
        Assert.Equal(10, settings.RedirectLimit);
        Assert.Equal(524288, settings.MaxBodyBytes);
    }

    /// <summary>A join window out of its range stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="value">The invalid join window.</param>
    [Theory]
    [InlineData("6.23:59:59")]
    [InlineData("60.00:00:01")]
    public async Task Start_JoinWindowOutOfRange_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[JoinWindowKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(JoinWindowKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The join window limits of 7 and 60 days are accepted and read.</summary>
    /// <param name="value">The join window.</param>
    /// <param name="expectedDays">The expected join window in days.</param>
    [Theory]
    [InlineData("7.00:00:00", 7)]
    [InlineData("60.00:00:00", 60)]
    public async Task Start_JoinWindowLimits_AreAcceptedAndReadAsync(string value, int expectedDays)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => v[JoinWindowKey] = value).ConfigureAwait(true);

        // Act
        FeedSettings settings = host.Services.GetRequiredService<IOptions<FeedSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromDays(expectedDays), settings.JoinWindow);
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
