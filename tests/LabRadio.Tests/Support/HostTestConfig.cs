// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using LabRadio.ServiceDefaults.Configuration;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Tests.Support;

/// <summary>Builds hosts whose configuration holds only what the test gives (no environment, no files).</summary>
internal static class HostTestConfig
{
    public const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    public const string OtlpHeaders = HostSettings.OtlpApiKeyHeader + "=test-key";

    /// <summary>The telemetry collector of every test host. It ends each connection at once; Windows takes 2 s to refuse one to a closed port.</summary>
    private static readonly string s_collector = StartCollector();

    /// <summary>A complete, valid set of the shared settings; the state root is an existing temporary folder.</summary>
    public static Dictionary<string, string?> Valid(string stateRoot, int port = 18080) => new()
    {
        [HostSettings.ControlTokenKey] = ControlToken,
        [HostSettings.PortKey] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        [HostSettings.StateRootKey] = stateRoot,
        [HostSettings.OtlpEndpointKey] = s_collector,
        [HostSettings.OtlpHeadersKey] = OtlpHeaders,
    };

    public static WebApplicationBuilder CreateBuilder(IDictionary<string, string?> values, bool useTestServer = true, string? environment = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        if (useTestServer)
        {
            builder.WebHost.UseTestServer();
        }

        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }

    private static string StartCollector()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using TcpClient connection = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (SocketException)
                {
                    // One connection failed; the next one must still be taken.
                }
            }
        });
        return $"http://{listener.LocalEndpoint}";
    }
}
