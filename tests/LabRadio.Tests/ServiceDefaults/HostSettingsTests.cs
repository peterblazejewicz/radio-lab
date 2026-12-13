// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for host settings.</summary>
public sealed class HostSettingsTests : IDisposable
{
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required key missing stops start up and is named.</summary>
    [Theory]
    [InlineData("LabRadio:ControlToken")]
    [InlineData("LabRadio:Port")]
    [InlineData("LabRadio:StateRoot")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS")]
    public async Task Each_required_key_missing_stops_start_up_and_is_namedAsync(string key)
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values.Remove(key);

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start up and only the key is named.</summary>
    [Theory]
    [InlineData("LabRadio:ControlToken", "short-secret-value")]
    [InlineData("LabRadio:Port", "1023")]
    [InlineData("LabRadio:Port", "65536")]
    [InlineData("LabRadio:Port", "not-a-port-value")]
    [InlineData("LabRadio:BindAddress", "192.0.2.10")]
    [InlineData("LabRadio:BindAddress", "0.0.0.0")]
    [InlineData("LabRadio:BindAddress", "not-an-address-value")]
    [InlineData("LabRadio:StateRoot", "relative-state-folder-value")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "ftp://collector.example:4317")]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "not-a-url-value")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "no-equals-sign-value")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "other-header=test-key")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "x-otlp-api-key=")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "x-otlp-api-key= ,other-header=test-key")]
    public async Task Each_invalid_value_stops_start_up_and_only_the_key_is_namedAsync(string key, string value)
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[key] = value;

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>The API key header may sit among other headers.</summary>
    [Fact]
    public async Task Api_key_header_among_other_headers_is_acceptedAsync()
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values["OTEL_EXPORTER_OTLP_HEADERS"] = "other-header=one, x-otlp-api-key=test-key";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(values["OTEL_EXPORTER_OTLP_HEADERS"], app.Services.GetRequiredService<IOptions<HostSettings>>().Value.OtlpHeaders);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A Kestrel endpoint in configuration stops start up and names the section, because it could bind a non-loopback address.</summary>
    [Fact]
    public async Task Kestrel_endpoint_in_configuration_stops_start_upAsync()
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values["Kestrel:Endpoints:Lan:Url"] = "http://192.0.2.10:18080";

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        Assert.Contains("Kestrel:Endpoints", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>State root that does not exist is refused.</summary>
    [Fact]
    public async Task State_root_that_does_not_exist_is_refusedAsync()
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values["LabRadio:StateRoot"] = Path.Combine(this._stateRoot, "missing-folder");

        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        Assert.Contains("LabRadio:StateRoot", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Port limits are accepted.</summary>
    [Theory]
    [InlineData(1024)]
    [InlineData(65535)]
    public async Task Port_limits_are_acceptedAsync(int port)
    {
        WebApplication app = Build(HostTestConfig.Valid(this._stateRoot, port));
        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(port, app.Services.GetRequiredService<IOptions<HostSettings>>().Value.Port);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Unset bind address means loopback.</summary>
    [Fact]
    public async Task Unset_bind_address_means_loopbackAsync()
    {
        WebApplication app = Build(HostTestConfig.Valid(this._stateRoot));
        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(IPAddress.Loopback, app.Services.GetRequiredService<IOptions<HostSettings>>().Value.BindAddress);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Loopback bind address is accepted.</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Loopback_bind_address_is_acceptedAsync(string address)
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values["LabRadio:BindAddress"] = address;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(IPAddress.Parse(address), app.Services.GetRequiredService<IOptions<HostSettings>>().Value.BindAddress);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Kestrel listens on loopback and the configured port.</summary>
    [Fact]
    public async Task Kestrel_listens_on_loopback_and_the_configured_portAsync()
    {
        int port = FreePort();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(HostTestConfig.Valid(this._stateRoot, port), useTestServer: false);
        builder.AddLabRadioHostSettings();
        using WebApplication app = builder.Build();
        await app.StartAsync(TestContext.Current.CancellationToken);

        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;

        Assert.Equal([$"http://127.0.0.1:{port}"], addresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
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
        builder.AddLabRadioHostSettings();
        return builder.Build();
    }

    private static async Task<OptionsValidationException> StartExpectingFailureAsync(IDictionary<string, string?> values)
    {
        using WebApplication app = Build(values);
        return await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
    }
}
