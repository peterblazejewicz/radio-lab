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
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string KestrelEndpointsKey = "Kestrel:Endpoints";
    private const string BindAddressKey = "LabRadio:BindAddress";
    private const string ControlTokenKey = "LabRadio:ControlToken";
    private const string PortKey = "LabRadio:Port";
    private const string StateRootKey = "LabRadio:StateRoot";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required key missing stops start up and is named.</summary>
    [Theory]
    [InlineData(ControlTokenKey)]
    [InlineData(PortKey)]
    [InlineData(StateRootKey)]
    [InlineData(OtlpEndpointKey)]
    [InlineData(OtlpHeadersKey)]
    public async Task Start_RequiredKeyMissing_StopsStartUpAndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values.Remove(key);

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start up and only the key is named.</summary>
    [Theory]
    [InlineData(ControlTokenKey, "short-secret-value")]
    [InlineData(PortKey, "1023")]
    [InlineData(PortKey, "65536")]
    [InlineData(PortKey, "not-a-port-value")]
    [InlineData(BindAddressKey, "192.0.2.10")]
    [InlineData(BindAddressKey, "0.0.0.0")]
    [InlineData(BindAddressKey, "not-an-address-value")]
    [InlineData(StateRootKey, "relative-state-folder-value")]
    [InlineData(OtlpEndpointKey, "ftp://collector.example:4317")]
    [InlineData(OtlpEndpointKey, "not-a-url-value")]
    [InlineData(OtlpHeadersKey, "no-equals-sign-value")]
    [InlineData(OtlpHeadersKey, "other-header=test-key")]
    [InlineData(OtlpHeadersKey, "x-otlp-api-key=")]
    [InlineData(OtlpHeadersKey, "x-otlp-api-key= ,other-header=test-key")]
    public async Task Start_InvalidValue_StopsStartUpAndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[key] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>The API key header may sit among other headers.</summary>
    [Fact]
    public async Task Start_ApiKeyHeaderAmongOtherHeaders_IsAcceptedAsync()
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[OtlpHeadersKey] = "other-header=one, x-otlp-api-key=test-key";
        WebApplication app = Build(values);

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(values[OtlpHeadersKey], app.Services.GetRequiredService<IOptions<HostSettings>>().Value.OtlpHeaders);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A Kestrel endpoint in configuration stops start up and names the section, because it could bind a non-loopback address.</summary>
    [Fact]
    public async Task Start_KestrelEndpointInConfiguration_StopsStartUpAsync()
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[$"{KestrelEndpointsKey}:Lan:Url"] = "http://192.0.2.10:18080";

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(KestrelEndpointsKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>State root that does not exist is refused.</summary>
    [Fact]
    public async Task Start_StateRootDoesNotExist_IsRefusedAsync()
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[StateRootKey] = Path.Combine(this._stateRoot, "missing-folder");

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(StateRootKey, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Port limits are accepted.</summary>
    [Theory]
    [InlineData(1024)]
    [InlineData(65535)]
    public async Task Start_PortLimits_AreAcceptedAsync(int port)
    {
        // Arrange
        WebApplication app = Build(HostTestConfig.Valid(this._stateRoot, port));

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(port, app.Services.GetRequiredService<IOptions<HostSettings>>().Value.Port);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Unset bind address means loopback.</summary>
    [Fact]
    public async Task Start_UnsetBindAddress_MeansLoopbackAsync()
    {
        // Arrange
        WebApplication app = Build(HostTestConfig.Valid(this._stateRoot));

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(IPAddress.Loopback, app.Services.GetRequiredService<IOptions<HostSettings>>().Value.BindAddress);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Loopback bind address is accepted.</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Start_LoopbackBindAddress_IsAcceptedAsync(string address)
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[BindAddressKey] = address;
        WebApplication app = Build(values);

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(IPAddress.Parse(address), app.Services.GetRequiredService<IOptions<HostSettings>>().Value.BindAddress);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Kestrel listens on loopback and the configured port.</summary>
    [Fact]
    public async Task Start_Kestrel_ListensOnLoopbackAndConfiguredPortAsync()
    {
        // Arrange
        int port = FreePort();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(HostTestConfig.Valid(this._stateRoot, port), useTestServer: false);
        builder.AddLabRadioHostSettings();
        using WebApplication app = builder.Build();

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);
        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;

        // Assert
        Assert.Equal([$"http://127.0.0.1:{port}"], addresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A host that reads only the shared settings, as the speech host does, stays on loopback when the director's bind list is
    /// configured: the list is a director setting.
    /// </summary>
    [Fact]
    public async Task Start_DirectorBindListPresent_SharedHostStaysOnLoopbackAsync()
    {
        // Arrange
        int port = FreePort();
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot, port);
        values["LabRadio:Director:BindAddresses:0"] = "192.0.2.10";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddLabRadioHostSettings();
        using WebApplication app = builder.Build();

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);
        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;

        // Assert
        Assert.Equal([$"http://127.0.0.1:{port}"], addresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A duration in one of the documented forms, <c>[d.]hh:mm:ss[.fff]</c>, is read as written.</summary>
    [Theory]
    [InlineData("00:00:05", 0, 0, 0, 5, 0)]
    [InlineData("1.12:00:00", 1, 12, 0, 0, 0)]
    [InlineData("00:00:00.5", 0, 0, 0, 0, 500)]
    [InlineData("1.02:03:04.25", 1, 2, 3, 4, 250)]
    public void TryParseDuration_DocumentedForm_ReadsValue(string text, int days, int hours, int minutes, int seconds, int milliseconds)
    {
        // Arrange & Act
        bool read = HostSettings.TryParseDuration(text, out TimeSpan value);

        // Assert
        Assert.True(read);
        Assert.Equal(new TimeSpan(days, hours, minutes, seconds, milliseconds), value);
    }

    /// <summary>
    /// Any other text is refused: a bare number, which the standard parse reads as days, <c>hh:mm</c>, which it reads as hours and
    /// minutes, a sign, blank text and text that is no duration.
    /// </summary>
    [Theory]
    [InlineData("2")]
    [InlineData("00:05")]
    [InlineData("-00:00:01")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("not-a-duration")]
    public void TryParseDuration_OtherForm_IsRefused(string? text)
    {
        // Arrange & Act
        bool read = HostSettings.TryParseDuration(text, out _);

        // Assert
        Assert.False(read);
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
