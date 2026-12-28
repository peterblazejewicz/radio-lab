// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// A configured enclosure host: the exact name of one host, or <c>*.</c> and a domain for the family of every host below that domain,
/// without the domain itself. Each host of a family is a host of its own for the fetch etiquette.
/// </summary>
internal static class EnclosureHostRule
{
    /// <summary>The start of a family.</summary>
    private const string FamilyPrefix = "*.";

    /// <summary>
    /// The longest name of a host of a family. A DNS name has at most 253 characters, but a file name at most 255, and the temporary
    /// file of the fetch state adds 9 to the host.
    /// </summary>
    private const int MaxHostLength = 246;

    /// <summary>
    /// Checks a configured text: a bare lower-case host name, or <c>*.</c> and a bare lower-case domain with at least two labels; in ASCII
    /// and with no final dot.
    /// </summary>
    /// <param name="text">The configured text.</param>
    /// <returns>True when it is an enclosure host.</returns>
    public static bool IsValid([NotNullWhen(true)] string? text) =>
        text?.StartsWith(FamilyPrefix, StringComparison.Ordinal) == true
            ? text[FamilyPrefix.Length..] is var domain && IsBareHost(domain) && domain.Contains('.')
            : IsBareHost(text);

    /// <summary>
    /// Checks whether a configured enclosure host covers the host of a URL. A host in another spelling than its one name is not covered.
    /// </summary>
    /// <param name="rule">The configured enclosure host.</param>
    /// <param name="url">The absolute URL.</param>
    /// <returns>True when it covers the host.</returns>
    public static bool Matches(string rule, Uri url) =>
        rule.StartsWith(FamilyPrefix, StringComparison.Ordinal)
            ? url.HostNameType == UriHostNameType.Dns
                && url.Host.Length <= MaxHostLength
                && IsOneName(url.Host)
                && url.Host.EndsWith(rule[(FamilyPrefix.Length - 1)..], StringComparison.Ordinal)
            : string.Equals(url.Host, rule, StringComparison.Ordinal);

    /// <summary>
    /// Checks that a host is written as its one name, in ASCII and with no final dot. The name of a host is that of its fetch state: in
    /// another spelling it would have a second state, which a stop, a hold and the count of the first do not reach.
    /// </summary>
    /// <param name="host">The host of a URL, lower case.</param>
    /// <returns>True for the one name.</returns>
    public static bool IsOneName(string host) => Ascii.IsValid(host) && !host.EndsWith('.');

    private static bool IsBareHost([NotNullWhen(true)] string? text) =>
        !string.IsNullOrEmpty(text)
        && Uri.CheckHostName(text) is UriHostNameType.Dns
        && IsOneName(text)
        && string.Equals(text, text.ToLowerInvariant(), StringComparison.Ordinal);
}
