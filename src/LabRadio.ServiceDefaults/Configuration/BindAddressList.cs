// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using LabRadio.Shared.Configuration;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LabRadio.ServiceDefaults.Configuration;

/// <summary>The list of further addresses that a host listens on, besides loopback. Each host has its own key for it.</summary>
public static class BindAddressList
{
    /// <summary>The first octet of the IPv4 multicast range 224.0.0.0/4.</summary>
    private const byte FirstMulticastOctet = 224;

    /// <summary>The first octet of the last /8 of the IPv4 multicast range.</summary>
    private const byte LastMulticastOctet = 239;

    /// <summary>
    /// Makes the server listen on addresses of the configuration. The address and the port are read here without their check: the server
    /// asks for its options when the host is built, before the start-up check can end the program with its exit code. Nothing is bound
    /// before that check, which every host makes of the same keys.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="portKey">The configuration key of the port.</param>
    /// <param name="readAddresses">Reads the addresses, without those that are not valid.</param>
    public static void AddListenAddresses(this IServiceCollection services, string portKey, Func<IConfiguration, IEnumerable<IPAddress>> readAddresses)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(readAddresses);

        services.AddOptions<KestrelServerOptions>().Configure<IConfiguration>((kestrel, configuration) =>
        {
            int port = HostSettings.ReadPort(configuration, portKey, []) ?? default;
            foreach (IPAddress address in readAddresses(configuration))
            {
                kestrel.Listen(address, port);
            }
        });
    }

    /// <summary>The IPv4 form of an IPv4 address mapped to IPv6; any other address unchanged.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The address to compare and check.</returns>
    public static IPAddress Unmapped(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    /// <summary>
    /// Reads the bind list: entries 0, 1, … with no gap, each an IP literal that is not loopback (always bound), not unspecified
    /// (every interface), not multicast and not repeated; an IPv4 address mapped to IPv6 is checked as IPv4. A failure names the
    /// entry's key, never its value.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="listKey">The configuration key of the list.</param>
    /// <param name="failures">The failure messages.</param>
    /// <returns>The valid addresses in the order of their indices; empty when the list is unset.</returns>
    public static IReadOnlyList<IPAddress> Read(IConfiguration configuration, string listKey, List<string> failures)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(failures);

        if (configuration[listKey] is not null)
        {
            failures.Add($"{listKey} must be a list of entries {listKey}:0, :1, …, not one value.");
        }

        Dictionary<int, string?> entries = [];
        foreach (IConfigurationSection entry in configuration.GetSection(listKey).GetChildren())
        {
            if (SettingParser.TryListIndex(entry.Key, out int index))
            {
                entries[index] = entry.Value;
            }
            else
            {
                failures.Add($"{entry.Path} is not an index of {listKey}.");
            }
        }

        List<IPAddress> addresses = [];

        // An IPv4 address and the same address mapped to IPv6 name one interface.
        HashSet<IPAddress> seen = [];

        // With every index from 0 to the count less one present, no other index can be: the indices have no gap.
        for (int index = 0; index < entries.Count; index++)
        {
            string key = listKey + ConfigurationPath.KeyDelimiter + index.ToString(CultureInfo.InvariantCulture);
            if (!entries.TryGetValue(index, out string? text))
            {
                failures.Add($"{key} is missing: the indices of {listKey} have a gap.");
            }
            else if (!IsBindable(text, out IPAddress? address))
            {
                failures.Add($"{key} is not an IP address that is not loopback, unspecified or multicast.");
            }
            else if (!seen.Add(Unmapped(address)))
            {
                failures.Add($"{key} repeats an earlier entry of {listKey}.");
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

        IPAddress checkedAs = Unmapped(address);
        return !IPAddress.IsLoopback(checkedAs)
            && !checkedAs.Equals(IPAddress.Any)
            && !checkedAs.Equals(IPAddress.IPv6Any)
            && !(checkedAs.AddressFamily == AddressFamily.InterNetwork
                ? checkedAs.GetAddressBytes()[0] is >= FirstMulticastOctet and <= LastMulticastOctet
                : checkedAs.IsIPv6Multicast);
    }
}
