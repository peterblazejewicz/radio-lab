// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace LabRadio.Director.Host.LanPage;

/// <summary>
/// Counts the failed sign-in attempts per remote address in a fixed window that starts at the address's first failed attempt, on
/// the monotonic clock. A correct attempt does not count and leaves the window as it is; past the limit of failed attempts every
/// attempt is refused until the window ends, a correct one too. An IPv4-mapped address counts as its IPv4 form, and an IPv6 address
/// by its /64 prefix, so a client that changes its address inside one /64 network shares one window. Each attempt drops the windows
/// that have ended, so only the addresses of one window are kept.
/// </summary>
/// <param name="attempts">The failed attempts allowed per window.</param>
/// <param name="window">The window.</param>
/// <param name="time">The clock.</param>
internal sealed class SignInLimiter(int attempts, TimeSpan window, TimeProvider time)
{
    /// <summary>The bytes of a /64 prefix.</summary>
    private const int Prefix64Bytes = 8;

    private readonly Dictionary<IPAddress, (long Start, int Count)> _windows = [];
    private readonly Lock _lock = new();

    /// <summary>Gets the number of remote addresses with an open window; it exists for the test that ended windows are dropped.</summary>
    public int TrackedAddresses
    {
        get
        {
            lock (this._lock)
            {
                return this._windows.Count;
            }
        }
    }

    /// <summary>Checks one attempt of a remote address against the limit and counts it if it failed, in one step.</summary>
    /// <param name="address">The remote address.</param>
    /// <param name="correct">Whether the attempt carried the correct credential.</param>
    /// <returns>Whether the attempt is within the limit.</returns>
    public bool TryAttempt(IPAddress address, bool correct)
    {
        IPAddress key = Key(address);
        lock (this._lock)
        {
            foreach (IPAddress ended in this._windows.Where(w => time.GetElapsedTime(w.Value.Start) >= window).Select(w => w.Key).ToList())
            {
                this._windows.Remove(ended);
            }

            (long start, int count) = this._windows.GetValueOrDefault(key, (time.GetTimestamp(), 0));
            if (count >= attempts)
            {
                return false;
            }

            if (!correct)
            {
                this._windows[key] = (start, count + 1);
            }

            return true;
        }
    }

    /// <summary>The window key: the IPv4 form of an IPv4 or IPv4-mapped address, else the /64 prefix of an IPv6 address.</summary>
    private static IPAddress Key(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address;
        }

        byte[] bytes = address.GetAddressBytes();
        Array.Clear(bytes, Prefix64Bytes, bytes.Length - Prefix64Bytes);
        return new IPAddress(bytes);
    }
}
