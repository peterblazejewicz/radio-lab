// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the settings of the director's calls to the writer host.</summary>
public sealed class WriterClientSettingsTests : IDisposable
{
    private const string BaseUrlKey = "LabRadio:Writer:BaseUrl";
    private const string ItemBudgetKey = "LabRadio:Writer:ItemBudget";
    private const string CallTimeoutKey = "LabRadio:Writer:CallTimeout";
    private const string RetryDelayKey = "LabRadio:Writer:RetryDelay";
    private const string HealthWaitKey = "LabRadio:Writer:HealthWait";
    private const string HealthPollIntervalKey = "LabRadio:Writer:HealthPollInterval";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-client-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each key missing gives one failure that names it.</summary>
    [Theory]
    [InlineData(BaseUrlKey)]
    [InlineData(ItemBudgetKey)]
    [InlineData(CallTimeoutKey)]
    [InlineData(RetryDelayKey)]
    [InlineData(HealthWaitKey)]
    [InlineData(HealthPollIntervalKey)]
    public void Populate_KeyMissing_NamesKey(string key)
    {
        // Arrange
        Dictionary<string, string?> values = Valid();
        values.Remove(key);

        // Act
        List<string> failures = Populate(values, out _);

        // Assert
        Assert.StartsWith(key + " ", Assert.Single(failures), StringComparison.Ordinal);
    }

    /// <summary>Each invalid value gives one failure that names the key and never the value.</summary>
    [Theory]
    [InlineData(BaseUrlKey, "ftp://writer.example/")]
    [InlineData(BaseUrlKey, "not-a-url-value")]
    [InlineData(BaseUrlKey, "/relative/root")]
    [InlineData(BaseUrlKey, "http://writer.example/path")]
    [InlineData(BaseUrlKey, "http://writer.example/?q=1")]
    [InlineData(BaseUrlKey, "http://writer.example/#f")]
    [InlineData(BaseUrlKey, "http://user:placeholder@writer/")]
    [InlineData(BaseUrlKey, "http://writer.example/?")]
    [InlineData(BaseUrlKey, "http://writer.example/#")]
    [InlineData(ItemBudgetKey, "00:00:00.999")]
    [InlineData(ItemBudgetKey, "00:00:20.001")]
    [InlineData(CallTimeoutKey, "00:00:00.999")]
    [InlineData(CallTimeoutKey, "00:00:20.001")]
    [InlineData(RetryDelayKey, "-00:00:01")]
    [InlineData(RetryDelayKey, "00:00:05.001")]
    [InlineData(HealthWaitKey, "-00:00:01")]
    [InlineData(HealthWaitKey, "00:10:00.001")]
    [InlineData(HealthPollIntervalKey, "00:00:00.499")]
    [InlineData(HealthPollIntervalKey, "00:00:30.001")]
    public void Populate_InvalidValue_NamesOnlyKey(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = Valid();
        values[key] = value;

        // Act
        List<string> failures = Populate(values, out _);

        // Assert
        string failure = Assert.Single(failures);
        Assert.StartsWith(key + " ", failure, StringComparison.Ordinal);
        Assert.DoesNotContain(value, failure, StringComparison.Ordinal);
    }

    /// <summary>A setting of the writer host that is still set here gives one failure that names the key and the writer host, never the value.</summary>
    [Theory]
    [InlineData("LabRadio:Writer:Mode", "live")]
    [InlineData("LabRadio:Writer:ApiKey", "unit-test-writer-api-key-0123456789")]
    [InlineData("LabRadio:Writer:ModelFile", "test-model.gguf")]
    [InlineData("LabRadio:Writer:MaxOutputTokens", "128")]
    public void Populate_MovedKeySet_NamesKeyAndWriterHost(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = Valid();
        values[key] = value;

        // Act
        List<string> failures = Populate(values, out _);

        // Assert
        string failure = Assert.Single(failures);
        Assert.StartsWith(key + " ", failure, StringComparison.Ordinal);
        Assert.Contains("writer host", failure, StringComparison.Ordinal);
        Assert.DoesNotContain(value, failure, StringComparison.Ordinal);
    }

    /// <summary>A moved key that is set to an empty value is refused too.</summary>
    [Fact]
    public void Populate_MovedKeyEmpty_IsRefused()
    {
        // Arrange
        Dictionary<string, string?> values = Valid();
        values["LabRadio:Writer:ApiKey"] = string.Empty;

        // Act
        List<string> failures = Populate(values, out _);

        // Assert
        Assert.StartsWith("LabRadio:Writer:ApiKey ", Assert.Single(failures), StringComparison.Ordinal);
    }

    /// <summary>
    /// A setting of the writer host that is still set on the director, and a base URL with a query, a fragment or user information, stop
    /// start-up with exit 78 and one line that names the key, never the value.
    /// </summary>
    [Theory]
    [InlineData("LabRadio:Writer:Mode", "live")]
    [InlineData("LabRadio:Writer:ApiKey", "unit-test-writer-api-key-0123456789")]
    [InlineData("LabRadio:Writer:ModelFile", "test-model.gguf")]
    [InlineData("LabRadio:Writer:MaxOutputTokens", "128")]
    [InlineData(BaseUrlKey, "http://writer.example/?q=1")]
    [InlineData(BaseUrlKey, "http://writer.example/#f")]
    [InlineData(BaseUrlKey, "http://user:placeholder@writer/")]
    public async Task RunStartup_MovedKeyOrRefusedUrl_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, new Uri("http://speech.example/"));
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(78, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>A call timeout that is not below the item budget, and a poll interval above a health wait that is not 0, are refused.</summary>
    /// <param name="namedKey">The key at the start of the failure.</param>
    /// <param name="firstKey">The first changed key.</param>
    /// <param name="firstValue">Its value.</param>
    /// <param name="secondKey">The second changed key.</param>
    /// <param name="secondValue">Its value.</param>
    [Theory]
    [InlineData(CallTimeoutKey, CallTimeoutKey, "00:00:10", ItemBudgetKey, "00:00:10")]
    [InlineData(HealthPollIntervalKey, HealthWaitKey, "00:00:01", HealthPollIntervalKey, "00:00:01.001")]
    public void Populate_BrokenCrossCheck_NamesKey(string namedKey, string firstKey, string firstValue, string secondKey, string secondValue)
    {
        // Arrange
        Dictionary<string, string?> values = Valid();
        values[firstKey] = firstValue;
        values[secondKey] = secondValue;

        // Act
        List<string> failures = Populate(values, out _);

        // Assert
        Assert.StartsWith(namedKey + " ", Assert.Single(failures), StringComparison.Ordinal);
    }

    /// <summary>The upper limits of the ranges are accepted and read; a health wait of 0 allows any poll interval.</summary>
    [Fact]
    public void Populate_UpperLimitValues_AreRead()
    {
        // Arrange
        Dictionary<string, string?> values = new()
        {
            [BaseUrlKey] = "https://writer.example:8443",
            [ItemBudgetKey] = "00:00:20",
            [CallTimeoutKey] = "00:00:19.999",
            [RetryDelayKey] = "00:00:05",
            [HealthWaitKey] = "00:00:00",
            [HealthPollIntervalKey] = "00:00:30",
        };

        // Act
        List<string> failures = Populate(values, out WriterClientSettings settings);

        // Assert
        Assert.Empty(failures);
        Assert.Equal(new Uri("https://writer.example:8443/"), settings.BaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(20), settings.ItemBudget);
        Assert.Equal(TimeSpan.FromMilliseconds(19999), settings.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.RetryDelay);
        Assert.Equal(TimeSpan.Zero, settings.HealthWait);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.HealthPollInterval);
    }

    /// <summary>The lower limits of the ranges are accepted and read, and a poll interval equal to the health wait.</summary>
    [Theory]
    [InlineData("00:10:00", 600)]
    [InlineData("00:00:00.5", 0.5)]
    public void Populate_LowerLimitValues_AreRead(string healthWait, double healthWaitSeconds)
    {
        // Arrange
        Dictionary<string, string?> values = new()
        {
            [BaseUrlKey] = "http://writer.example/",
            [ItemBudgetKey] = "00:00:01.001",
            [CallTimeoutKey] = "00:00:01",
            [RetryDelayKey] = "00:00:00",
            [HealthWaitKey] = healthWait,
            [HealthPollIntervalKey] = "00:00:00.5",
        };

        // Act
        List<string> failures = Populate(values, out WriterClientSettings settings);

        // Assert
        Assert.Empty(failures);
        Assert.Equal(TimeSpan.FromMilliseconds(1001), settings.ItemBudget);
        Assert.Equal(TimeSpan.FromSeconds(1), settings.CallTimeout);
        Assert.Equal(TimeSpan.Zero, settings.RetryDelay);
        Assert.Equal(TimeSpan.FromSeconds(healthWaitSeconds), settings.HealthWait);
        Assert.Equal(TimeSpan.FromMilliseconds(500), settings.HealthPollInterval);
    }

    private static Dictionary<string, string?> Valid() => new()
    {
        [BaseUrlKey] = "http://writer.example:18082/",
        [ItemBudgetKey] = "00:00:20",
        [CallTimeoutKey] = "00:00:08",
        [RetryDelayKey] = "00:00:01",
        [HealthWaitKey] = "00:01:00",
        [HealthPollIntervalKey] = "00:00:02",
    };

    private static List<string> Populate(Dictionary<string, string?> values, out WriterClientSettings settings)
    {
        settings = new WriterClientSettings();
        return settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }
}
