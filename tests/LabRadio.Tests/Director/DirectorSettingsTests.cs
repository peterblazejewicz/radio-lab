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
    public async Task Each_required_key_missing_stops_start_up_and_is_namedAsync(string key)
    {
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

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
    public async Task Each_invalid_value_stops_start_up_and_only_the_key_is_namedAsync(string key, string value)
    {
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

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
    public async Task Each_invalid_duration_names_the_formatAsync(string key)
    {
        Dictionary<string, string?> values = this.Valid();
        values[key] = "not-a-duration";

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        Assert.Contains(key + " is missing or not a duration (hh:mm:ss)", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Settings that were not read from configuration hold no endpoint (no literal default, AGENTS.md 9.1).</summary>
    [Fact]
    public void Unread_settings_hold_no_endpoint()
    {
        Assert.Null(new DirectorSettings().SpeechBaseUrl);
    }

    /// <summary>The limits themselves are accepted and read.</summary>
    [Fact]
    public async Task Limits_are_accepted_and_readAsync()
    {
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Speech:CallTimeout"] = "00:04:59";
        values["LabRadio:Speech:CallBudget"] = "00:05:00";
        values["LabRadio:Speech:DownloadTimeout"] = "00:01:00";
        values["LabRadio:Playback:LeadIn"] = "00:00:03";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        Assert.Equal(TimeSpan.FromSeconds(299), settings.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(300), settings.CallBudget);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.DownloadTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.LeadIn);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A lead-in of zero is accepted.</summary>
    [Fact]
    public async Task Lead_in_of_zero_is_acceptedAsync()
    {
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Playback:LeadIn"] = "00:00:00";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.Zero, app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value.LeadIn);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A non-loopback bind address stops the real host builder before it serves.</summary>
    [Fact]
    public async Task Non_loopback_bind_address_stops_the_real_host_builder_before_it_servesAsync()
    {
        int port = FreePort();
        Dictionary<string, string?> values = this.Valid(port);
        values["LabRadio:BindAddress"] = "192.0.2.10";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector();

        OptionsValidationException ex = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            using WebApplication app = builder.Build();
            app.MapDirector();
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(true);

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
