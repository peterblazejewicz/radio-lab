// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the director settings (FR-018, FR-020, contracts/configuration.md "Director host").</summary>
public sealed class DirectorSettingsTests : IDisposable
{
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-director-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required director key missing stops start up and is named.</summary>
    [Theory]
    [InlineData("LabRadio:Speech:BaseUrl")]
    [InlineData("LabRadio:Speech:CallTimeout")]
    [InlineData("LabRadio:Speech:CallBudget")]
    [InlineData("LabRadio:Speech:DownloadTimeout")]
    [InlineData("LabRadio:Playback:LeadIn")]
    [InlineData("LabRadio:Playback:Margin")]
    [InlineData("LabRadio:Playback:Sink")]
    public async Task Start_EachRequiredKeyMissing_StopsStartUpAndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start up and only the key is named.</summary>
    [Theory]
    [InlineData("LabRadio:Speech:BaseUrl", "ftp://speech-host.example:1234/")]
    [InlineData("LabRadio:Speech:BaseUrl", "not-a-url-value")]
    [InlineData("LabRadio:Speech:CallTimeout", "00:00:00")]
    [InlineData("LabRadio:Speech:CallTimeout", "not-a-duration")]
    [InlineData("LabRadio:Speech:CallTimeout", "00:00:30")]
    [InlineData("LabRadio:Speech:CallBudget", "00:00:00")]
    [InlineData("LabRadio:Speech:CallBudget", "00:05:01")]
    [InlineData("LabRadio:Speech:CallBudget", "00:00:05")]
    [InlineData("LabRadio:Speech:DownloadTimeout", "00:00:00")]
    [InlineData("LabRadio:Speech:DownloadTimeout", "00:01:01")]
    [InlineData("LabRadio:Speech:DownloadTimeout", "00:00:30")]
    [InlineData("LabRadio:Playback:LeadIn", "00:00:03.1")]
    [InlineData("LabRadio:Playback:LeadIn", "-00:00:01")]
    [InlineData("LabRadio:Playback:LeadIn", "not-a-duration")]
    [InlineData("LabRadio:Playback:Margin", "00:00:00.999")]
    [InlineData("LabRadio:Playback:Margin", "00:00:30.001")]
    [InlineData("LabRadio:Playback:Margin", "-00:00:05")]
    [InlineData("LabRadio:Playback:Margin", "not-a-duration")]
    [InlineData("LabRadio:Playback:Sink", "")]
    [InlineData("LabRadio:Playback:Sink", "   ")]
    [InlineData("LabRadio:Playback:Sink", "speaker sink name")]
    [InlineData("LabRadio:Playback:Sink", "sink;touch-x")]
    [InlineData("LabRadio:Playback:Sink", "--target-sink")]
    public async Task Start_EachInvalidValue_StopsStartUpAndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        if (value.Length > 8)
        {
            Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Each invalid duration names the expected format, as the speech host settings do.</summary>
    [Theory]
    [InlineData("LabRadio:Speech:CallTimeout")]
    [InlineData("LabRadio:Speech:CallBudget")]
    [InlineData("LabRadio:Speech:DownloadTimeout")]
    [InlineData("LabRadio:Playback:LeadIn")]
    [InlineData("LabRadio:Playback:Margin")]
    public async Task Start_EachInvalidDuration_NamesFormatAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = "not-a-duration";

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key + " is missing or not a duration (hh:mm:ss)", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Settings that were not read from configuration hold no endpoint (no literal default, AGENTS.md 9.1).</summary>
    [Fact]
    public void SpeechBaseUrl_UnreadSettings_HoldsNoEndpoint()
    {
        // Arrange & Act
        DirectorSettings settings = new();

        // Assert
        Assert.Null(settings.SpeechBaseUrl);
    }

    /// <summary>The limits themselves are accepted and read.</summary>
    [Fact]
    public async Task Start_LimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Speech:CallTimeout"] = "00:04:59";
        values["LabRadio:Speech:CallBudget"] = "00:05:00";
        values["LabRadio:Speech:DownloadTimeout"] = "00:01:00";
        values["LabRadio:Playback:LeadIn"] = "00:00:03";
        values["LabRadio:Playback:Margin"] = "00:00:30";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(299), settings.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(300), settings.CallBudget);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.DownloadTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.LeadIn);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.Margin);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A sink name longer than 256 characters is invalid and only the key is named.</summary>
    [Fact]
    public async Task Start_SinkNameLongerThanLimit_StopsStartUpAndNamesOnlyKeyAsync()
    {
        // Arrange
        string value = new('a', 257);
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:Sink"] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains("LabRadio:Playback:Sink", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A sink name of exactly 256 characters is accepted and read.</summary>
    [Fact]
    public async Task Start_SinkNameAtLimit_IsAcceptedAndReadAsync()
    {
        // Arrange
        string value = new('a', 256);
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:Sink"] = value;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(value, settings.Sink);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A node name of letters, digits and the allowed punctuation is accepted and read.</summary>
    [Theory]
    [InlineData("a")]
    [InlineData("speaker.sink_0-main:analog")]
    public async Task Start_ValidSinkName_IsAcceptedAndReadAsync(string name)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:Sink"] = name;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(name, settings.Sink);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A lead-in of zero is accepted.</summary>
    [Fact]
    public async Task Start_LeadInOfZero_IsAcceptedAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:LeadIn"] = "00:00:00";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.Zero, settings.LeadIn);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>The lower limit of the playback margin, 1 s, is accepted and read.</summary>
    [Fact]
    public async Task Start_MarginOfOneSecond_IsAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:Margin"] = "00:00:01";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), settings.Margin);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A non-loopback bind address stops the real host builder before it serves.</summary>
    [Fact]
    public async Task Start_NonLoopbackBindAddress_StopsRealHostBuilderBeforeItServesAsync()
    {
        // Arrange
        int port = FreePort();
        Dictionary<string, string?> values = this.Valid(port);
        values["LabRadio:BindAddress"] = "192.0.2.10";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector();

        // Act
        OptionsValidationException ex = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            using WebApplication app = builder.Build();
            app.MapDirector();
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(true);

        // Assert
        Assert.Contains("LabRadio:BindAddress", ex.Message, StringComparison.Ordinal);
        using TcpClient probe = new();
        await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken).AsTask());
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static WebApplication Build(IDictionary<string, string?> values)
    {
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.AddDirector();
        WebApplication app = builder.Build();
        app.MapDirector();
        return app;
    }

    private static async Task<OptionsValidationException> StartExpectingFailureAsync(IDictionary<string, string?> values) =>
        await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            using WebApplication app = Build(values);
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

    private Dictionary<string, string?> Valid(int port = 18080)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values["LabRadio:Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }
}
