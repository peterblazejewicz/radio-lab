// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.Configuration;

namespace LabRadio.ServiceDefaults.Configuration;

/// <summary>The settings all hosts share. Failures name the key, never the value.</summary>
public sealed class HostSettings
{
    /// <summary>Configuration key of the control token.</summary>
    public const string ControlTokenKey = ControlTokenSetting.Key;

    /// <summary>Configuration key of the listen port.</summary>
    public const string PortKey = "LabRadio:Port";

    /// <summary>Configuration key of the optional bind address.</summary>
    public const string BindAddressKey = "LabRadio:BindAddress";

    /// <summary>Configuration key of the base URL in the agent card; only a host that serves a card reads it, in its own settings.</summary>
    public const string PublicBaseUrlKey = "LabRadio:PublicBaseUrl";

    /// <summary>Configuration key of the state root folder.</summary>
    public const string StateRootKey = "LabRadio:StateRoot";

    /// <summary>Configuration key of the OTLP endpoint.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Configuration key of the OTLP headers.</summary>
    public const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";

    /// <summary>Configuration section of Kestrel endpoints, which could bind an address other than the configured one.</summary>
    public const string KestrelEndpointsKey = "Kestrel:Endpoints";

    /// <summary>The header of the OTLP API key, one pair of <see cref="OtlpHeadersKey"/>.</summary>
    public const string OtlpApiKeyHeader = "x-otlp-api-key";

    private const int MinPort = 1024;
    private const int MaxPort = 65535;

    /// <summary>Gets the control token (at least 32 characters; secret).</summary>
    public string ControlToken { get; private set; } = string.Empty;

    /// <summary>Gets the listen port (1024-65535).</summary>
    public int Port { get; private set; }

    /// <summary>Gets the loopback bind address; loopback IPv4 when the key is unset.</summary>
    public IPAddress BindAddress { get; private set; } = IPAddress.Loopback;

    /// <summary>Gets the absolute, existing, writable state root folder.</summary>
    public string StateRoot { get; private set; } = string.Empty;

    /// <summary>Gets the OTLP endpoint (http or https).</summary>
    public Uri? OtlpEndpoint { get; private set; }

    /// <summary>Gets the OTLP headers (<c>name=value</c> pairs with a non-empty <c>x-otlp-api-key</c>; secret).</summary>
    public string OtlpHeaders { get; private set; } = string.Empty;

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration) => this.Populate(configuration, isReadOnly: false);

    /// <summary>
    /// Reads the settings for a program that changes nothing in the state root: the folder must exist, and no file is written to find out
    /// whether it is writable.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    public IReadOnlyList<string> PopulateReadOnly(IConfiguration configuration) => this.Populate(configuration, isReadOnly: true);

    private List<string> Populate(IConfiguration configuration, bool isReadOnly)
    {
        List<string> failures = [];

        this.ControlToken = ControlTokenSetting.Read(configuration, failures) ?? string.Empty;

        this.Port = ReadPort(configuration, PortKey, failures) ?? default;

        this.BindAddress = ReadBindAddress(configuration, failures);

        CheckKestrelEndpoints(configuration, BindAddressKey, PortKey, failures);

        string? stateRoot = configuration[StateRootKey];
        if (isReadOnly ? SettingParser.IsExistingFolder(stateRoot) : SettingParser.IsWritableFolder(stateRoot))
        {
            this.StateRoot = stateRoot;
        }
        else
        {
            failures.Add($"{StateRootKey} is missing or not an existing, writable, absolute folder.");
        }

        (this.OtlpEndpoint, this.OtlpHeaders) = ReadOtlp(configuration, failures);
        return failures;
    }

    /// <summary>Reads the loopback bind address, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The address; loopback IPv4 when the key is unset or not a loopback address.</returns>
    internal static IPAddress ReadBindAddress(IConfiguration configuration, List<string> failures)
    {
        string? bind = configuration[BindAddressKey];
        if (string.IsNullOrWhiteSpace(bind))
        {
            return IPAddress.Loopback;
        }

        if (IPAddress.TryParse(bind, out IPAddress? address) && IPAddress.IsLoopback(address))
        {
            return address;
        }

        failures.Add($"{BindAddressKey} is not a loopback IP address.");
        return IPAddress.Loopback;
    }

    /// <summary>Reads a listen port (1024-65535), or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The port, or null when it is missing or invalid.</returns>
    public static int? ReadPort(IConfiguration configuration, string key, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (SettingParser.TryWholeNumber(configuration[key], out int port) && port is >= MinPort and <= MaxPort)
        {
            return port;
        }

        failures.Add($"{key} is missing or not a port from {MinPort} to {MaxPort}.");
        return null;
    }

    /// <summary>Adds a failure when the configuration sets Kestrel endpoints, which could bind an address other than the configured one.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="addressKey">The key of the address that the host listens on.</param>
    /// <param name="portKey">The key of the port that the host listens on.</param>
    /// <param name="failures">The failure messages.</param>
    public static void CheckKestrelEndpoints(IConfiguration configuration, string addressKey, string portKey, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (configuration.GetSection(KestrelEndpointsKey).GetChildren().Any())
        {
            failures.Add($"{KestrelEndpointsKey} is set; the hosts listen only on {addressKey} and {portKey}.");
        }
    }

    /// <summary>Reads the OTLP endpoint and headers, or adds a failure for each that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The endpoint, null when it is missing or invalid, and the headers, empty when they are.</returns>
    public static (Uri? Endpoint, string Headers) ReadOtlp(IConfiguration configuration, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (!SettingParser.TryHttpOrHttpsUrl(configuration[OtlpEndpointKey], out Uri? endpoint))
        {
            failures.Add($"{OtlpEndpointKey} is missing or not an http or https URL.");
        }

        string? headers = configuration[OtlpHeadersKey];
        if (!string.IsNullOrWhiteSpace(headers) && HasApiKey(headers))
        {
            return (endpoint, headers);
        }

        failures.Add($"{OtlpHeadersKey} is missing or has no non-empty {OtlpApiKeyHeader} header.");
        return (endpoint, string.Empty);
    }

    /// <summary>True when the comma-separated <c>name=value</c> list holds the API key header with a non-empty value.</summary>
    private static bool HasApiKey(string headers) =>
        headers.Split(',').Any(pair =>
            pair.Split('=', 2) is [string name, string value]
            && string.Equals(name.Trim(), OtlpApiKeyHeader, StringComparison.OrdinalIgnoreCase)
            && value.Trim().Length > 0);
}
