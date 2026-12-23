// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using LabRadio.ServiceDefaults.Configuration;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the director host. Failures name the key, never the value.</summary>
internal sealed class DirectorSettings
{
    /// <summary>Configuration key of the speech host base URL.</summary>
    public const string SpeechBaseUrlKey = "LabRadio:Speech:BaseUrl";

    /// <summary>Configuration key of the transport timeout of one speech call.</summary>
    public const string CallTimeoutKey = "LabRadio:Speech:CallTimeout";

    /// <summary>Configuration key of the budget of a whole speech call, retry included.</summary>
    public const string CallBudgetKey = "LabRadio:Speech:CallBudget";

    /// <summary>Configuration key of the timeout of one audio download.</summary>
    public const string DownloadTimeoutKey = "LabRadio:Speech:DownloadTimeout";

    /// <summary>Configuration key of the longest audio a <c>speak</c> reply may report.</summary>
    public const string SegmentLimitKey = "LabRadio:Speech:SegmentLimit";

    /// <summary>Configuration key of the silent lead-in before the ident.</summary>
    public const string LeadInKey = "LabRadio:Playback:LeadIn";

    /// <summary>Configuration key of the time a play may take beyond the lead-in and the audio.</summary>
    public const string MarginKey = "LabRadio:Playback:Margin";

    /// <summary>Configuration key of the output device name of the configured player (for the PipeWire player, the sink <c>node.name</c>).</summary>
    public const string SinkKey = "LabRadio:Playback:Sink";

    /// <summary>Configuration key of the time one sink-mute command of the default audio sink may take.</summary>
    public const string SinkControlTimeoutKey = "LabRadio:Playback:SinkControlTimeout";

    /// <summary>Configuration key of the optional list of further addresses the director listens on, besides loopback.</summary>
    public const string BindAddressesKey = "LabRadio:Director:BindAddresses";

    private const int MaxSinkLength = 256;

    /// <summary>The first octet of the IPv4 multicast range 224.0.0.0/4.</summary>
    private const byte FirstMulticastOctet = 224;

    /// <summary>The first octet of the last /8 of the IPv4 multicast range.</summary>
    private const byte LastMulticastOctet = 239;

    private static readonly TimeSpan s_maxBudget = TimeSpan.FromSeconds(300);
    private static readonly TimeSpan s_maxDownloadTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_minSegmentLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSegmentLimit = TimeSpan.FromSeconds(600);
    private static readonly TimeSpan s_minLeadIn = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan s_maxLeadIn = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_minMargin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxMargin = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_minSinkControlTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_maxSinkControlTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Gets the speech host base URL, with a trailing slash; set only from configuration.</summary>
    public Uri SpeechBaseUrl { get; private set; } = null!;

    /// <summary>Gets the transport timeout of one speech call; less than <see cref="CallBudget"/>.</summary>
    public TimeSpan CallTimeout { get; private set; }

    /// <summary>Gets the budget of a whole speech call, retry included (at most 300 s).</summary>
    public TimeSpan CallBudget { get; private set; }

    /// <summary>Gets the timeout of one audio download (at most 60 s; less than <see cref="CallBudget"/>).</summary>
    public TimeSpan DownloadTimeout { get; private set; }

    /// <summary>Gets the longest audio a <c>speak</c> reply may report (1 to 600 s); a longer reply is a failed <c>speak</c>.</summary>
    public TimeSpan SegmentLimit { get; private set; }

    /// <summary>Whether audio of this length may be a segment: more than 0 s and at most <see cref="SegmentLimit"/>.</summary>
    /// <param name="seconds">The audio length.</param>
    /// <returns>True when the length is in range.</returns>
    public bool AllowsSegment(double seconds) => seconds > 0 && seconds <= this.SegmentLimit.TotalSeconds;

    /// <summary>Gets the silent lead-in (0.1 to 3 s; the readiness probe plays it alone, so it is never empty).</summary>
    public TimeSpan LeadIn { get; private set; }

    /// <summary>Gets the time a play may take beyond the lead-in and the audio (1 to 30 s): player start-up and sink latency.</summary>
    public TimeSpan Margin { get; private set; }

    /// <summary>Gets the output device name of the configured player; for the PipeWire player, the sink node name.</summary>
    public string Sink { get; private set; } = null!;

    /// <summary>Gets the time one sink-mute command may take (1 to 30 s); a command still running then is killed and fails.</summary>
    public TimeSpan SinkControlTimeout { get; private set; }

    /// <summary>Gets the further addresses the director listens on, besides loopback; empty when the list is unset.</summary>
    public IReadOnlyList<IPAddress> BindAddresses { get; private set; } = [];

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];

        if (Uri.TryCreate(configuration[SpeechBaseUrlKey], UriKind.Absolute, out Uri? baseUrl) && baseUrl.Scheme == Uri.UriSchemeHttp)
        {
            this.SpeechBaseUrl = new Uri(baseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        }
        else
        {
            failures.Add($"{SpeechBaseUrlKey} is missing or not an http URL.");
        }

        bool callTimeoutValid = HostSettings.TryParseDuration(configuration[CallTimeoutKey], out TimeSpan callTimeout) && callTimeout > TimeSpan.Zero;
        bool budgetValid = HostSettings.TryParseDuration(configuration[CallBudgetKey], out TimeSpan budget) && budget > TimeSpan.Zero && budget <= s_maxBudget;
        bool downloadValid = HostSettings.TryParseDuration(configuration[DownloadTimeoutKey], out TimeSpan download) && download > TimeSpan.Zero && download <= s_maxDownloadTimeout;

        if (!callTimeoutValid)
        {
            failures.Add($"{CallTimeoutKey} is missing or not a duration ({HostSettings.DurationForm}) above 0.");
        }

        if (!budgetValid)
        {
            failures.Add($"{CallBudgetKey} is missing or not a duration ({HostSettings.DurationForm}) above 0 and at most {s_maxBudget.TotalSeconds:0} s.");
        }

        if (!downloadValid)
        {
            failures.Add($"{DownloadTimeoutKey} is missing or not a duration ({HostSettings.DurationForm}) above 0 and at most {s_maxDownloadTimeout.TotalSeconds:0} s.");
        }

        if (callTimeoutValid && budgetValid && callTimeout >= budget)
        {
            failures.Add($"{CallTimeoutKey} must be less than {CallBudgetKey}.");
        }

        if (downloadValid && budgetValid && download >= budget)
        {
            failures.Add($"{DownloadTimeoutKey} must be less than {CallBudgetKey}.");
        }

        this.LeadIn = ReadDuration(configuration, LeadInKey, s_minLeadIn, s_maxLeadIn, failures) ?? default;
        this.Margin = ReadDuration(configuration, MarginKey, s_minMargin, s_maxMargin, failures) ?? default;
        this.SinkControlTimeout = ReadDuration(configuration, SinkControlTimeoutKey, s_minSinkControlTimeout, s_maxSinkControlTimeout, failures) ?? default;

        if (IsNodeName(configuration[SinkKey]))
        {
            this.Sink = configuration[SinkKey]!;
        }
        else
        {
            failures.Add($"{SinkKey} is missing or not a node name (1 to {MaxSinkLength} letters, digits, '.', '_', '-' or ':', not starting with '-').");
        }

        this.SegmentLimit = ReadDuration(configuration, SegmentLimitKey, s_minSegmentLimit, s_maxSegmentLimit, failures) ?? default;
        this.CallTimeout = callTimeout;
        this.CallBudget = budget;
        this.DownloadTimeout = download;
        this.BindAddresses = ReadBindAddresses(configuration, failures);
        return failures;
    }

    /// <summary>
    /// Reads the bind list: entries 0, 1, … with no gap, each an IP literal that is not loopback (always bound), not unspecified
    /// (every interface), not multicast and not repeated; an IPv4 address mapped to IPv6 is checked as IPv4. A failure names the
    /// entry's key, never its value.
    /// </summary>
    private static List<IPAddress> ReadBindAddresses(IConfiguration configuration, List<string> failures)
    {
        if (configuration[BindAddressesKey] is not null)
        {
            failures.Add($"{BindAddressesKey} must be a list of entries {BindAddressesKey}:0, :1, …, not one value.");
        }

        Dictionary<int, string?> entries = [];
        foreach (IConfigurationSection entry in configuration.GetSection(BindAddressesKey).GetChildren())
        {
            if (int.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                entries[index] = entry.Value;
            }
            else
            {
                failures.Add($"{entry.Path} is not an index of {BindAddressesKey}.");
            }
        }

        List<IPAddress> addresses = [];

        // An IPv4 address and the same address mapped to IPv6 name one interface.
        HashSet<IPAddress> seen = [];

        // With every index from 0 to the count less one present, no other index can be: the indices have no gap.
        for (int index = 0; index < entries.Count; index++)
        {
            string key = BindAddressesKey + ConfigurationPath.KeyDelimiter + index.ToString(CultureInfo.InvariantCulture);
            if (!entries.TryGetValue(index, out string? text))
            {
                failures.Add($"{key} is missing: the indices of {BindAddressesKey} have a gap.");
            }
            else if (!IsBindable(text, out IPAddress? address))
            {
                failures.Add($"{key} is not an IP address that is not loopback, unspecified or multicast.");
            }
            else if (!seen.Add(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address))
            {
                failures.Add($"{key} repeats an earlier entry of {BindAddressesKey}.");
            }
            else
            {
                addresses.Add(address);
            }
        }

        return addresses;
    }

    /// <summary>An IPv4 literal in its dotted form, or an IPv6 literal, that names one interface other than loopback.</summary>
    private static bool IsBindable(string? text, [NotNullWhen(true)] out IPAddress? address)
    {
        if (!IPAddress.TryParse(text, out address)
            || (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != text))
        {
            return false;
        }

        IPAddress checkedAs = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return !IPAddress.IsLoopback(checkedAs)
            && !checkedAs.Equals(IPAddress.Any)
            && !checkedAs.Equals(IPAddress.IPv6Any)
            && !(checkedAs.AddressFamily == AddressFamily.InterNetwork
                ? checkedAs.GetAddressBytes()[0] is >= FirstMulticastOctet and <= LastMulticastOctet
                : checkedAs.IsIPv6Multicast);
    }

    private static bool IsNodeName(string? text) =>
        text is { Length: > 0 and <= MaxSinkLength }
        && text[0] != '-'
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');

    /// <summary>Reads a duration (<c>[d.]hh:mm:ss[.fff]</c>, invariant culture) within an inclusive range, or adds a failure that names the key.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key.</param>
    /// <param name="min">The smallest valid value.</param>
    /// <param name="max">The largest valid value.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The value, or null when it is missing or invalid.</returns>
    internal static TimeSpan? ReadDuration(IConfiguration configuration, string key, TimeSpan min, TimeSpan max, List<string> failures)
    {
        if (HostSettings.TryParseDuration(configuration[key], out TimeSpan value) && value >= min && value <= max)
        {
            return value;
        }

        failures.Add($"{key} is missing or not a duration ({HostSettings.DurationForm}) from {min.TotalSeconds:0.###} to {max.TotalSeconds:0.###} s.");
        return null;
    }
}
