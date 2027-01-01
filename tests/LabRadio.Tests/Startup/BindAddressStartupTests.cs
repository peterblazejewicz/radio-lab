// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using LabRadio.Director.Host;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace LabRadio.Tests.Startup;

/// <summary>Start-up checks of the director's bind list and of the LAN page token against the control token.</summary>
public sealed class BindAddressStartupTests : IDisposable
{
    private const string FirstBindAddressKey = "LabRadio:Director:BindAddresses:0";
    private const string LanPageTokenKey = "LabRadio:LanPage:Token";
    private const string ControlTokenKey = "LabRadio:ControlToken";
    private const string PortKey = "LabRadio:Port";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-bind-startup-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An unspecified address in the bind list stops start-up with exit 78 and one line that names its key.</summary>
    [Fact]
    public async Task Start_UnspecifiedBindAddress_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[FirstBindAddressKey] = "0.0.0.0";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(FirstBindAddressKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A LAN page token equal to the control token stops start-up with exit 78 and one line that names the LAN page key, not the token.</summary>
    [Fact]
    public async Task Start_LanPageTokenEqualsControlToken_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[LanPageTokenKey] = values[ControlTokenKey];

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(LanPageTokenKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(values[ControlTokenKey]!, line, StringComparison.Ordinal);
    }

    /// <summary>With no bind list the director listens on the loopback address of the shared settings and its port only.</summary>
    [Fact]
    public async Task Start_NoBindList_ListensOnLoopbackOnlyAsync()
    {
        // Arrange
        int port = FreePort();
        Dictionary<string, string?> values = this.Valid();
        values[PortKey] = port.ToString(CultureInfo.InvariantCulture);
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector(isLinux: false);
        builder.Services.AddDirectorTestServices();
        await using WebApplication app = builder.Build();
        app.MapDirector();

        // Act
        await app.StartAsync(TestContext.Current.CancellationToken);
        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;

        // Assert
        Assert.Equal([$"http://127.0.0.1:{port}"], addresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// With a valid list the real server binds loopback and each listed address, all on the configured port; with an invalid entry in the
    /// list the start ends with exit code 78 and nothing is bound, the valid addresses neither.
    /// </summary>
    /// <param name="listed">The listed addresses.</param>
    /// <param name="expectedExitCode">The exit code.</param>
    /// <param name="expected">The endpoints that the server binds.</param>
    [Theory]
    [InlineData(new[] { "192.0.2.10", "2001:db8::10" }, 0, new[] { "127.0.0.1:18080", "192.0.2.10:18080", "[2001:db8::10]:18080" })]
    [InlineData(new[] { "192.0.2.10", "0.0.0.0" }, ConfigExitCode, new string[0])]
    public async Task Start_BindList_ListensOnTheListedAddressesOrOnNothingAsync(string[] listed, int expectedExitCode, string[] expected)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        for (int index = 0; index < listed.Length; index++)
        {
            values[$"LabRadio:Director:BindAddresses:{index}"] = listed[index];
        }

        RecordingListenerFactory listeners = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector(isLinux: false);
        builder.Services.AddDirectorTestServices();
        builder.Services.AddSingleton<IConnectionListenerFactory>(listeners);
        WebApplication app = builder.Build();

        // Act
        int exitCode = await StartupExit.RunAsync(app, () =>
        {
            app.MapDirector();
            app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication);
        });

        // Assert
        Assert.Equal(expectedExitCode, exitCode);
        Assert.Equal(expected, listeners.Bound.Select(endpoint => endpoint.ToString()));
    }

    /// <summary>
    /// A listed address that is valid but not on the machine fails start-up when the server binds it: a socket exception, not exit 78,
    /// so the unit restarts by its policy.
    /// </summary>
    [Fact]
    public async Task Start_ListedAddressNotOnMachine_FailsWhenTheServerBindsAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PortKey] = FreePort().ToString(CultureInfo.InvariantCulture);
        values[FirstBindAddressKey] = "192.0.2.10";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector(isLinux: false);
        builder.Services.AddDirectorTestServices();
        await using WebApplication app = builder.Build();
        app.MapDirector();

        // Act & Assert
        await Assert.ThrowsAnyAsync<SocketException>(() => app.StartAsync(TestContext.Current.CancellationToken));
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
