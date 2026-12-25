// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the writer settings.</summary>
public sealed class WriterSettingsTests : IDisposable
{
    private const string ModeKey = "LabRadio:Writer:Mode";
    private const string BaseUrlKey = "LabRadio:Writer:BaseUrl";
    private const string ApiKeyKey = "LabRadio:Writer:ApiKey";
    private const string ModelFileKey = "LabRadio:Writer:ModelFile";
    private const string ItemBudgetKey = "LabRadio:Writer:ItemBudget";
    private const string CallTimeoutKey = "LabRadio:Writer:CallTimeout";
    private const string RetryDelayKey = "LabRadio:Writer:RetryDelay";
    private const string MaxOutputTokensKey = "LabRadio:Writer:MaxOutputTokens";
    private const string HealthWaitKey = "LabRadio:Writer:HealthWait";
    private const string HealthPollIntervalKey = "LabRadio:Writer:HealthPollInterval";
    private const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";
    private const string ReplayMode = "replay";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each key missing stops start-up with exit 78 and one line that names it.</summary>
    [Theory]
    [InlineData(ModeKey)]
    [InlineData(BaseUrlKey)]
    [InlineData(ApiKeyKey)]
    [InlineData(ModelFileKey)]
    [InlineData(ItemBudgetKey)]
    [InlineData(CallTimeoutKey)]
    [InlineData(RetryDelayKey)]
    [InlineData(MaxOutputTokensKey)]
    [InlineData(HealthWaitKey)]
    [InlineData(HealthPollIntervalKey)]
    public async Task Start_EachKeyMissing_Exits78AndNamesKeyAsync(string key)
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

    /// <summary>Each invalid value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Theory]
    [InlineData(ModeKey, "record")]
    [InlineData(ModeKey, "Live")]
    [InlineData(BaseUrlKey, "ftp://model-server.example/")]
    [InlineData(BaseUrlKey, "not-a-url-value")]
    [InlineData(BaseUrlKey, "/relative/root")]
    [InlineData(BaseUrlKey, "http://model-server.example/root?q=1")]
    [InlineData(BaseUrlKey, "http://model-server.example/root#f")]
    [InlineData(BaseUrlKey, "http://user:placeholder@model-server/root")]
    [InlineData(BaseUrlKey, "http://model-server.example/root?")]
    [InlineData(BaseUrlKey, "http://model-server.example/root#")]
    [InlineData(ApiKeyKey, "fifteen-chars-x")]
    [InlineData(ApiKeyKey, "writer key with white space")]
    [InlineData(ModelFileKey, "test-model.bin")]
    [InlineData(ModelFileKey, "models/test-model.gguf")]
    [InlineData(ModelFileKey, "models\\test-model.gguf")]
    [InlineData(ItemBudgetKey, "00:00:00.5")]
    [InlineData(ItemBudgetKey, "00:00:20.001")]
    [InlineData(CallTimeoutKey, "00:00:00.5")]
    [InlineData(CallTimeoutKey, "00:00:20.001")]
    [InlineData(RetryDelayKey, "-00:00:01")]
    [InlineData(RetryDelayKey, "00:00:05.001")]
    [InlineData(MaxOutputTokensKey, "15")]
    [InlineData(MaxOutputTokensKey, "513")]
    [InlineData(MaxOutputTokensKey, "12.5")]
    [InlineData(HealthWaitKey, "-00:00:01")]
    [InlineData(HealthWaitKey, "00:10:00.001")]
    [InlineData(HealthPollIntervalKey, "00:00:00.499")]
    [InlineData(HealthPollIntervalKey, "00:00:30.001")]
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

    /// <summary>An API key longer than 512 characters is refused, and the line does not hold it.</summary>
    [Fact]
    public async Task Start_ApiKeyOverLimit_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        string apiKey = new('k', 513);
        Dictionary<string, string?> values = this.Valid();
        values[ApiKeyKey] = apiKey;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(ApiKeyKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(apiKey, line, StringComparison.Ordinal);
    }

    /// <summary>The API key is reported as missing or present only.</summary>
    /// <param name="value">The API key; null removes it.</param>
    /// <param name="word">The word the line must hold.</param>
    [Theory]
    [InlineData(null, "missing")]
    [InlineData("short-api-key", "present")]
    public async Task Start_InvalidApiKey_ReportsMissingOrPresentOnlyAsync(string? value, string word)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[ApiKeyKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains($"{ApiKeyKey} is {word}", line, StringComparison.Ordinal);
    }

    /// <summary>Each broken cross-check stops start-up and names the key.</summary>
    /// <param name="namedKey">The key the line must name.</param>
    /// <param name="changes">The changed values, <c>key=value</c> pairs separated by <c>;</c>.</param>
    [Theory]
    [InlineData(CallTimeoutKey, CallTimeoutKey + "=00:00:10;" + ItemBudgetKey + "=00:00:10")]
    [InlineData(HealthPollIntervalKey, HealthWaitKey + "=00:00:01;" + HealthPollIntervalKey + "=00:00:01.5")]
    public async Task Start_BrokenCrossCheck_Exits78AndNamesKeyAsync(string namedKey, string changes)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        foreach (string pair in changes.Split(';'))
        {
            string[] parts = pair.Split('=', 2);
            values[parts[0]] = parts[1];
        }

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(namedKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>In replay mode the base URL and the API key are still required (one validator for both modes).</summary>
    [Theory]
    [InlineData(BaseUrlKey)]
    [InlineData(ApiKeyKey)]
    public async Task Start_ReplayModeWithKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[ModeKey] = ReplayMode;
        values.Remove(key);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The limits of every range are accepted and read; a health wait of 0 allows any poll interval.</summary>
    [Fact]
    public async Task Start_LimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        string apiKey = new('k', 512);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[ModeKey] = ReplayMode;
                v[BaseUrlKey] = "https://model-server.example:8443/root";
                v[ApiKeyKey] = apiKey;
                v[ModelFileKey] = "test-model.gguf";
                v[ItemBudgetKey] = "00:00:20";
                v[CallTimeoutKey] = "00:00:19.999";
                v[RetryDelayKey] = "00:00:05";
                v[MaxOutputTokensKey] = "512";
                v[HealthWaitKey] = "00:00:00";
                v[HealthPollIntervalKey] = "00:00:30";
            }).ConfigureAwait(true);

        // Act
        WriterSettings settings = host.Services.GetRequiredService<IOptions<WriterSettings>>().Value;

        // Assert
        Assert.Equal(ReplayMode, settings.Mode);
        Assert.Equal(new Uri("https://model-server.example:8443/root/"), settings.BaseUrl);
        Assert.Equal(apiKey, settings.ApiKey);
        Assert.Equal("test-model.gguf", settings.ModelFile);
        Assert.Equal(TimeSpan.FromSeconds(20), settings.ItemBudget);
        Assert.Equal(TimeSpan.FromMilliseconds(19999), settings.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.RetryDelay);
        Assert.Equal(512, settings.MaxOutputTokens);
        Assert.Equal(TimeSpan.Zero, settings.HealthWait);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.HealthPollInterval);
    }

    /// <summary>The lower limits of the ranges are accepted and read.</summary>
    [Fact]
    public async Task Start_LowerLimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        string apiKey = new('k', 16);
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[ModeKey] = "live";
                v[ApiKeyKey] = apiKey;
                v[ItemBudgetKey] = "00:00:01.001";
                v[CallTimeoutKey] = "00:00:01";
                v[RetryDelayKey] = "00:00:00";
                v[MaxOutputTokensKey] = "16";
                v[HealthWaitKey] = "00:10:00";
                v[NewsBudgetKey] = "00:10:00.001";
                v[HealthPollIntervalKey] = "00:00:00.5";
            }).ConfigureAwait(true);

        // Act
        WriterSettings settings = host.Services.GetRequiredService<IOptions<WriterSettings>>().Value;

        // Assert
        Assert.Equal("live", settings.Mode);
        Assert.Equal(apiKey, settings.ApiKey);
        Assert.Equal(TimeSpan.FromSeconds(1), settings.CallTimeout);
        Assert.Equal(TimeSpan.Zero, settings.RetryDelay);
        Assert.Equal(16, settings.MaxOutputTokens);
        Assert.Equal(TimeSpan.FromMinutes(10), settings.HealthWait);
        Assert.Equal(TimeSpan.FromMilliseconds(500), settings.HealthPollInterval);
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
