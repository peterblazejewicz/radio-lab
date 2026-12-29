// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Fetch;

/// <summary>The status of a robots.txt read. On the wire each is its snake_case name.</summary>
public enum RobotsStatus
{
    /// <summary>A 2xx answer: its body gives the rules; an empty body restricts nothing.</summary>
    Rules,

    /// <summary>A 4xx answer other than 403, 429 and 451, or a 403 of a host that serves only audio: no rules, everything allowed.</summary>
    Unavailable,

    /// <summary>Any other answer or a failed request: no read; only a last read has this status, never a good read.</summary>
    Unreachable,
}

/// <summary>A robots.txt read of a host: the last read, or the last good read, which is only <see cref="RobotsStatus.Rules"/> or <see cref="RobotsStatus.Unavailable"/>.</summary>
/// <param name="FetchedAt">When it was read.</param>
/// <param name="Status">The read status.</param>
/// <param name="Body">The body when <see cref="RobotsStatus.Rules"/>, empty for an empty body; else null.</param>
public sealed record RobotsCache(DateTimeOffset FetchedAt, RobotsStatus Status, string? Body)
{
    /// <summary>The age at which robots.txt is read again, 24 h (policy value).</summary>
    public static readonly TimeSpan ReadAge = TimeSpan.FromHours(24);

    /// <summary>The rules of this read.</summary>
    /// <returns>The rules of a body, or null for a read that restricts nothing.</returns>
    public RobotsTxt? Rules() => this.Status == RobotsStatus.Rules ? RobotsTxt.Parse(this.Body ?? string.Empty) : null;
}
