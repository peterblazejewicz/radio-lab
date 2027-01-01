// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Fetch;

namespace LabRadio.Pairs.Import.Fetch;

/// <summary>The fetch state of one audio host, kept across runs.</summary>
/// <param name="Host">The host, lower case.</param>
/// <param name="StopReason">The stop reason; set, no request is sent, now or after a restart.</param>
/// <param name="NextRequestAt">The earliest start of the next request: the crawl-delay spacing.</param>
/// <param name="BackoffUntil">The end of a <c>Retry-After</c> or backoff wait, or null.</param>
/// <param name="Backoff">The current doubled backoff in seconds; 0 after a success.</param>
/// <param name="RobotsGoodRead">The last good robots.txt read, or null before the first; absent in a file written before it was kept.</param>
/// <param name="RobotsFailedAt">The time of the first robots.txt server error since that read, or null; absent in such a file.</param>
internal sealed record ClipFetchState(
    string Host,
    string? StopReason,
    DateTimeOffset NextRequestAt,
    DateTimeOffset? BackoffUntil,
    double Backoff,
    RobotsCache? RobotsGoodRead = null,
    DateTimeOffset? RobotsFailedAt = null);
