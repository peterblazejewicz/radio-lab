// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Configuration;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;

namespace LabRadio.Speech.Host.Tests.Configuration;

/// <summary>Tests for the speech host settings (contracts/configuration.md "Speech host", SC-010).</summary>
public sealed class SpeechSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("labradio-speech-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._root, recursive: true);

    /// <summary>A complete, valid set starts and binds every value.</summary>
    [Fact]
    public async Task Valid_settings_start_and_bindAsync()
    {
        using WebApplication app = this.Build(this.Valid());
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        SpeechSettings settings = app.Services.GetRequiredService<IOptions<SpeechSettings>>().Value;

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
    [InlineData("LabRadio:PublicBaseUrl")]
    [InlineData("LabRadio:Assets:ModelDir")]
    [InlineData("LabRadio:Assets:EspeakDataDir")]
    [InlineData("LabRadio:Synthesis:Sid")]
    [InlineData("LabRadio:Synthesis:Speed")]
    [InlineData("LabRadio:Synthesis:NumThreads")]
    [InlineData("LabRadio:Synthesis:HardLimit")]
    [InlineData("LabRadio:Synthesis:MaxCharacters")]
    public async Task Each_required_key_missing_stops_start_up_and_is_namedAsync(string key)
    {
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid or out-of-range value stops start-up; only the key is named.</summary>
    [Theory]
    [InlineData("LabRadio:PublicBaseUrl", "not-a-url-value")]
    [InlineData("LabRadio:PublicBaseUrl", "ftp://speech.example:8080")]
    [InlineData("LabRadio:Assets:ModelDir", "relative-model-folder")]
    [InlineData("LabRadio:Assets:EspeakDataDir", "relative-data-folder")]
    [InlineData("LabRadio:Synthesis:Sid", "-1")]
    [InlineData("LabRadio:Synthesis:Sid", "11")]
    [InlineData("LabRadio:Synthesis:Speed", "0.49")]
    [InlineData("LabRadio:Synthesis:Speed", "2.01")]
    [InlineData("LabRadio:Synthesis:Speed", "fast-value")]
    [InlineData("LabRadio:Synthesis:NumThreads", "0")]
    [InlineData("LabRadio:Synthesis:NumThreads", "17")]
    [InlineData("LabRadio:Synthesis:HardLimit", "00:00:04")]
    [InlineData("LabRadio:Synthesis:HardLimit", "00:05:01")]
    [InlineData("LabRadio:Synthesis:HardLimit", "long-value")]
    [InlineData("LabRadio:Synthesis:MaxCharacters", "49")]
    [InlineData("LabRadio:Synthesis:MaxCharacters", "2001")]
    public async Task Each_invalid_value_stops_start_up_and_only_the_key_is_namedAsync(string key, string value)
    {
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>An asset folder that does not exist stops start-up.</summary>
    [Theory]
    [InlineData("LabRadio:Assets:ModelDir")]
    [InlineData("LabRadio:Assets:EspeakDataDir")]
    public async Task Asset_folder_that_does_not_exist_stops_start_upAsync(string key)
    {
        Dictionary<string, string?> values = this.Valid();
        values[key] = Path.Combine(this._root, "missing-folder");

        OptionsValidationException ex = await this.StartExpectingFailureAsync(values).ConfigureAwait(true);

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>The range limits are accepted.</summary>
    [Theory]
    [InlineData("LabRadio:Synthesis:Sid", "0")]
    [InlineData("LabRadio:Synthesis:Speed", "0.5")]
    [InlineData("LabRadio:Synthesis:Speed", "2.0")]
    [InlineData("LabRadio:Synthesis:NumThreads", "1")]
    [InlineData("LabRadio:Synthesis:NumThreads", "16")]
    [InlineData("LabRadio:Synthesis:HardLimit", "00:00:05")]
    [InlineData("LabRadio:Synthesis:HardLimit", "00:05:00")]
    [InlineData("LabRadio:Synthesis:MaxCharacters", "50")]
    [InlineData("LabRadio:Synthesis:MaxCharacters", "2000")]
    public async Task Range_limits_are_acceptedAsync(string key, string value)
    {
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;
        using WebApplication app = this.Build(values);

        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private Dictionary<string, string?> Valid() => new()
    {
        ["LabRadio:PublicBaseUrl"] = "http://speech.example:8080",
        ["LabRadio:Assets:ModelDir"] = Directory.CreateDirectory(Path.Combine(this._root, "model")).FullName,
        ["LabRadio:Assets:EspeakDataDir"] = Directory.CreateDirectory(Path.Combine(this._root, "espeak-ng-data")).FullName,
        ["LabRadio:Synthesis:Sid"] = "10",
        ["LabRadio:Synthesis:Speed"] = "1.25",
        ["LabRadio:Synthesis:NumThreads"] = "4",
        ["LabRadio:Synthesis:HardLimit"] = "00:01:00",
        ["LabRadio:Synthesis:MaxCharacters"] = "600",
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
