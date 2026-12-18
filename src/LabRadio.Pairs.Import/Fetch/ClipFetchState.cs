// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Pairs.Import.Fetch;

/// <summary>The fetch state of the clip host, kept across runs.</summary>
/// <param name="Host">The host, lower case.</param>
/// <param name="StopReason">The stop reason; set, no request is sent, now or after a restart.</param>
/// <param name="NextRequestAt">The earliest start of the next request: the crawl-delay spacing.</param>
/// <param name="BackoffUntil">The end of a <c>Retry-After</c> or backoff wait, or null.</param>
/// <param name="Backoff">The current doubled backoff in seconds; 0 after a success.</param>
internal sealed record ClipFetchState(string Host, string? StopReason, DateTimeOffset NextRequestAt, DateTimeOffset? BackoffUntil, double Backoff);
