// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;

namespace LabRadio.ServiceDefaults.Configuration;

/// <summary>The settings both hosts share. Failures name the key, never the value.</summary>
public sealed class HostSettings
{
    /// <summary>Configuration key of the control token.</summary>
    public const string ControlTokenKey = "LabRadio:ControlToken";

    /// <summary>Configuration key of the listen port.</summary>
    public const string PortKey = "LabRadio:Port";

    /// <summary>Configuration key of the optional bind address.</summary>
    public const string BindAddressKey = "LabRadio:BindAddress";

    /// <summary>Configuration key of the state root folder.</summary>
    public const string StateRootKey = "LabRadio:StateRoot";

    /// <summary>Configuration key of the OTLP endpoint.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Configuration key of the OTLP headers.</summary>
    public const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";

    /// <summary>Configuration section of Kestrel endpoints, which could bind an address other than the configured one.</summary>
    public const string KestrelEndpointsKey = "Kestrel:Endpoints";

    /// <summary>The written form of a duration setting, as failure messages name it.</summary>
    public const string DurationForm = "[d.]hh:mm:ss[.fff]";

    private const string OtlpApiKeyHeader = "x-otlp-api-key";

    private const int MinTokenLength = 32;
    private const int MinPort = 1024;
    private const int MaxPort = 65535;

    /// <summary>The accepted forms of a duration. The standard format <c>c</c> would also read a bare number as days and <c>hh:mm</c> as hours and minutes.</summary>
    private static readonly string[] s_durationForms = [@"hh\:mm\:ss", @"d\.hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF", @"d\.hh\:mm\:ss\.FFFFFFF"];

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
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        string? token = configuration[ControlTokenKey];
        if (token is { Length: >= MinTokenLength })
        {
            this.ControlToken = token;
        }
        else
        {
            failures.Add($"{ControlTokenKey} is missing or shorter than {MinTokenLength} characters.");
        }

        if (int.TryParse(configuration[PortKey], NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= MinPort and <= MaxPort)
        {
            this.Port = port;
        }
        else
        {
            failures.Add($"{PortKey} is missing or not a port from {MinPort} to {MaxPort}.");
        }

        string? bind = configuration[BindAddressKey];
        if (string.IsNullOrWhiteSpace(bind))
        {
            this.BindAddress = IPAddress.Loopback;
        }
        else if (IPAddress.TryParse(bind, out IPAddress? address) && IPAddress.IsLoopback(address))
        {
            this.BindAddress = address;
        }
        else
        {
            failures.Add($"{BindAddressKey} is not a loopback IP address (only loopback is allowed in M0).");
        }

        if (configuration.GetSection(KestrelEndpointsKey).GetChildren().Any())
        {
            failures.Add($"{KestrelEndpointsKey} is set; the hosts listen only on {BindAddressKey} and {PortKey}.");
        }

        string? stateRoot = configuration[StateRootKey];
        if (!string.IsNullOrWhiteSpace(stateRoot) && Path.IsPathFullyQualified(stateRoot) && IsWritableFolder(stateRoot))
        {
            this.StateRoot = stateRoot;
        }
        else
        {
            failures.Add($"{StateRootKey} is missing or not an existing, writable, absolute folder.");
        }

        if (Uri.TryCreate(configuration[OtlpEndpointKey], UriKind.Absolute, out Uri? endpoint)
            && (endpoint.Scheme == Uri.UriSchemeHttp || endpoint.Scheme == Uri.UriSchemeHttps))
        {
            this.OtlpEndpoint = endpoint;
        }
        else
        {
            failures.Add($"{OtlpEndpointKey} is missing or not an http or https URL.");
        }

        string? headers = configuration[OtlpHeadersKey];
        if (!string.IsNullOrWhiteSpace(headers) && HasApiKey(headers))
        {
            this.OtlpHeaders = headers;
        }
        else
        {
            failures.Add($"{OtlpHeadersKey} is missing or has no non-empty {OtlpApiKeyHeader} header.");
        }

        return failures;
    }

    /// <summary>
    /// Reads a duration setting of either host in the form <c>[d.]hh:mm:ss[.fff]</c> (invariant culture). A bare number, <c>hh:mm</c>,
    /// a sign or blank text is refused.
    /// </summary>
    /// <param name="text">The configured text.</param>
    /// <param name="value">The duration; zero when the text is refused.</param>
    /// <returns>True when the text is a duration in the accepted form.</returns>
    public static bool TryParseDuration(string? text, out TimeSpan value)
    {
        value = default;
        return !string.IsNullOrWhiteSpace(text) && TimeSpan.TryParseExact(text, s_durationForms, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>True when the comma-separated <c>name=value</c> list holds the API key header with a non-empty value.</summary>
    private static bool HasApiKey(string headers) =>
        headers.Split(',').Any(pair =>
            pair.Split('=', 2) is [string name, string value]
            && string.Equals(name.Trim(), OtlpApiKeyHeader, StringComparison.OrdinalIgnoreCase)
            && value.Trim().Length > 0);

    private static bool IsWritableFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return false;
        }

        try
        {
            string probe = Path.Combine(path, $".write-check-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
