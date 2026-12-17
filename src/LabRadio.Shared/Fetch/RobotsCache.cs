// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Fetch;

/// <summary>The status of a robots.txt read. On the wire each is its snake_case name.</summary>
public enum RobotsStatus
{
    /// <summary>The body was read: its rules apply.</summary>
    Rules,

    /// <summary>A 4xx answer: no rules, everything allowed.</summary>
    Unavailable,

    /// <summary>A 5xx answer, a transport error, a timeout or a refused body: everything disallowed until the next read.</summary>
    Unreachable,
}

/// <summary>The robots.txt cache of a host.</summary>
/// <param name="FetchedAt">When it was read.</param>
/// <param name="Status">The read status.</param>
/// <param name="Body">The body when <see cref="RobotsStatus.Rules"/>, else null.</param>
public sealed record RobotsCache(DateTimeOffset FetchedAt, RobotsStatus Status, string? Body)
{
    /// <summary>The age at which robots.txt is read again, 24 h (policy value).</summary>
    public static readonly TimeSpan ReadAge = TimeSpan.FromHours(24);
}
