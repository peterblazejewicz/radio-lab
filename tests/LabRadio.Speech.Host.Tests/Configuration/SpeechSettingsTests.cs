// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Speech.Host.Configuration;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;

namespace LabRadio.Speech.Host.Tests.Configuration;

/// <summary>Tests for the speech host settings.</summary>
public sealed class SpeechSettingsTests : IDisposable
{
    private const string EspeakDataDirKey = "LabRadio:Assets:EspeakDataDir";
    private const string ModelDirKey = "LabRadio:Assets:ModelDir";
    private const string PublicBaseUrlKey = "LabRadio:PublicBaseUrl";
    private const string HardLimitKey = "LabRadio:Synthesis:HardLimit";
    private const string MaxCharactersKey = "LabRadio:Synthesis:MaxCharacters";
    private const string NumThreadsKey = "LabRadio:Synthesis:NumThreads";
    private const string SidKey = "LabRadio:Synthesis:Sid";
    private const string SpeedKey = "LabRadio:Synthesis:Speed";
    private const int ConfigExitCode = 78;
    private readonly string _root = Directory.CreateTempSubdirectory("labradio-speech-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._root, recursive: true);

    /// <summary>A complete, valid set starts and binds every value.</summary>
    [Fact]
    public async Task Start_ValidSettings_StartsAndBindsEveryValueAsync()
    {
        // Arrange
        using WebApplication app = this.Build(this.Valid());

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        SpeechSettings settings = app.Services.GetRequiredService<IOptions<SpeechSettings>>().Value;

        // Assert
        Assert.Equal(new Uri("http://speech.example:8080"), settings.PublicBaseUrl);
        Assert.Equal(Path.Combine(this._root, "model"), settings.ModelDir);
        Assert.Equal(Path.Combine(this._root, "espeak-ng-data"), settings.EspeakDataDir);
        Assert.Equal(10, settings.Sid);
        Assert.Equal(1.25, settings.Speed);
        Assert.Equal(4, settings.NumThreads);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.HardLimit);
        Assert.Equal(600, settings.MaxCharacters);
        await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    /// <summary>Each required key missing stops start-up and is named.</summary>
    [Theory]
    [InlineData(PublicBaseUrlKey)]
    [InlineData(ModelDirKey)]
    [InlineData(EspeakDataDirKey)]
    [InlineData(SidKey)]
    [InlineData(SpeedKey)]
    [InlineData(NumThreadsKey)]
    [InlineData(HardLimitKey)]
    [InlineData(MaxCharactersKey)]
    public async Task Start_RequiredKeyMissing_StopsStartUpAndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid or out-of-range value stops start-up; only the key is named.</summary>
    [Theory]
    [InlineData(PublicBaseUrlKey, "not-a-url-value")]
    [InlineData(PublicBaseUrlKey, "ftp://speech.example:8080")]
    [InlineData(PublicBaseUrlKey, "http://speech.example:8080/radio")]
    [InlineData(PublicBaseUrlKey, "http://speech.example:8080/?q=1")]
    [InlineData(PublicBaseUrlKey, "http://speech.example:8080/#f")]
    [InlineData(PublicBaseUrlKey, "http://user:placeholder@speech:8080/")]
    [InlineData(PublicBaseUrlKey, "http://speech.example:8080/?")]
    [InlineData(PublicBaseUrlKey, "http://speech.example:8080/#")]
    [InlineData(ModelDirKey, "relative-model-folder")]
    [InlineData(EspeakDataDirKey, "relative-data-folder")]
    [InlineData(SidKey, "-1")]
    [InlineData(SidKey, "-0")]
    [InlineData(SidKey, "11")]
    [InlineData(SpeedKey, "0.49")]
    [InlineData(SpeedKey, "2.01")]
    [InlineData(SpeedKey, "fast-value")]
    [InlineData(NumThreadsKey, "0")]
    [InlineData(NumThreadsKey, "17")]
    [InlineData(HardLimitKey, "00:00:04")]
    [InlineData(HardLimitKey, "00:05:01")]
    [InlineData(HardLimitKey, "long-value")]
    [InlineData(HardLimitKey, "00:05")]
    [InlineData(HardLimitKey, "120")]
    [InlineData(MaxCharactersKey, "49")]
    [InlineData(MaxCharactersKey, "2001")]
    public async Task Start_InvalidValue_StopsStartUpAndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A public base URL with a path, a query, a fragment (also an empty one) or user information ends the start-up run with exit code 78.</summary>
    /// <param name="value">The refused base URL.</param>
    [Theory]
    [InlineData("http://speech.example:8080/radio")]
    [InlineData("http://speech.example:8080/?q=1")]
    [InlineData("http://speech.example:8080/#f")]
    [InlineData("http://user:placeholder@speech:8080/")]
    [InlineData("http://speech.example:8080/?")]
    [InlineData("http://speech.example:8080/#")]
    public async Task Start_PublicBaseUrlWithMoreThanAnOrigin_Exits78Async(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PublicBaseUrlKey] = value;
        WebApplication app = this.Build(values);

        // Act
        int exitCode = await StartupExit.RunAsync(app, () => app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication)).ConfigureAwait(true);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
    }

    /// <summary>An asset folder that does not exist stops start-up.</summary>
    [Theory]
    [InlineData(ModelDirKey)]
    [InlineData(EspeakDataDirKey)]
    public async Task Start_AssetFolderDoesNotExist_StopsStartUpAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = Path.Combine(this._root, "missing-folder");

        // Act
        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>The range limits are accepted.</summary>
    [Theory]
    [InlineData(SidKey, "0")]
    [InlineData(SpeedKey, "0.5")]
    [InlineData(SpeedKey, "2.0")]
    [InlineData(NumThreadsKey, "1")]
    [InlineData(NumThreadsKey, "16")]
    [InlineData(HardLimitKey, "00:00:05")]
    [InlineData(HardLimitKey, "00:05:00")]
    [InlineData(MaxCharactersKey, "50")]
    [InlineData(MaxCharactersKey, "2000")]
    public async Task Start_RangeLimits_AreAcceptedAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;
        using WebApplication app = this.Build(values);

        // Act & Assert
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private Dictionary<string, string?> Valid() => new()
    {
        [PublicBaseUrlKey] = "http://speech.example:8080",
        [ModelDirKey] = Directory.CreateDirectory(Path.Combine(this._root, "model")).FullName,
        [EspeakDataDirKey] = Directory.CreateDirectory(Path.Combine(this._root, "espeak-ng-data")).FullName,
        [SidKey] = "10",
        [SpeedKey] = "1.25",
        [NumThreadsKey] = "4",
        [HardLimitKey] = "00:01:00",
        [MaxCharactersKey] = "600",
    };

    private WebApplication Build(IDictionary<string, string?> values)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        builder.AddSpeechSettings();
        return builder.Build();
    }

    private async Task<OptionsValidationException> StartExpectingFailureAsync(IDictionary<string, string?> values)
    {
        using WebApplication app = this.Build(values);
        return await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
    }
}
