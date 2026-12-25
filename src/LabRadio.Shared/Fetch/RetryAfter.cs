// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;

namespace LabRadio.Shared.Fetch;

/// <summary>Reads a <c>Retry-After</c> header, as a delta in seconds or as an HTTP date.</summary>
public static class RetryAfter
{
    /// <summary>The cap of a <c>Retry-After</c> wait, 24 h (policy value).</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromHours(24);

    /// <summary>Caps a wait at <see cref="Cap"/>.</summary>
    /// <param name="wait">The wait of a header.</param>
    /// <returns>The wait, at most <see cref="Cap"/>.</returns>
    public static TimeSpan Capped(TimeSpan wait) => wait < Cap ? wait : Cap;

    /// <summary>Reads the wait of a <c>Retry-After</c> header; a date in the past gives 0.</summary>
    /// <param name="header">The header, or null.</param>
    /// <param name="now">The current time, for a date value.</param>
    /// <returns>The wait before the cap, or null when the header is absent.</returns>
    public static TimeSpan? Read(RetryConditionHeaderValue? header, DateTimeOffset now)
    {
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        if (header?.Date is { } date)
        {
            TimeSpan wait = date - now;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }
}
