// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Configuration;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Tests.Support;

/// <summary>Builds hosts whose configuration holds only what the test gives (no environment, no files).</summary>
internal static class HostTestConfig
{
    public const string ControlToken = "unit-test-control-token-0123456789-abcdef";
    public const string OtlpHeaders = HostSettings.OtlpApiKeyHeader + "=test-key";

    /// <summary>A complete, valid set of the shared settings; the state root is an existing temporary folder.</summary>
    public static Dictionary<string, string?> Valid(string stateRoot, int port = 18080) => new()
    {
        [HostSettings.ControlTokenKey] = ControlToken,
        [HostSettings.PortKey] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        [HostSettings.StateRootKey] = stateRoot,
        [HostSettings.OtlpEndpointKey] = "http://127.0.0.1:4317",
        [HostSettings.OtlpHeadersKey] = OtlpHeaders,
    };

    public static WebApplicationBuilder CreateBuilder(IDictionary<string, string?> values, bool useTestServer = true)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        if (useTestServer)
        {
            builder.WebHost.UseTestServer();
        }

        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }
}
