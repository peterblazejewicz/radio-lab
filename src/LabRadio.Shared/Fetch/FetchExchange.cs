// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace LabRadio.Shared.Fetch;

/// <summary>The answer to one GET after its redirects, or the failure that ended it.</summary>
/// <param name="Status">The status of the last answer; the default when the exchange was refused or failed, except a refusal by the header check.</param>
/// <param name="Body">The body of a 2xx answer, empty when it has none; else null, also when the body went to a sink.</param>
/// <param name="ETag">The <c>ETag</c> of the answer, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c> of the answer, or null.</param>
/// <param name="RetryAfter">The <c>Retry-After</c> wait before any cap, or null.</param>
/// <param name="Failure">Why the exchange failed: a redirect over the limit, a refused redirect, headers refused by the header check, a body over the cap, or the type name of a transport error or timeout; null when an answer arrived and its body, if any, was read.</param>
/// <param name="Refused">True when the before-request hook refused a request.</param>
/// <param name="ContentType">The media type of the answer, or null.</param>
public sealed record FetchExchange(HttpStatusCode Status, byte[]? Body, string? ETag, string? LastModified, TimeSpan? RetryAfter, string? Failure = null, bool Refused = false, string? ContentType = null)
{
    /// <summary>Gets the kind of <see cref="Failure"/>, or null when there is none.</summary>
    public FetchFailureKind? FailureKind { get; init; }

    /// <summary>Gets the exchange of a request that the hook refused.</summary>
    public static FetchExchange Refusal { get; } = new(default, null, null, null, null, Refused: true);

    /// <summary>Creates a failed exchange.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="kind">The kind of the failure; by default a rule refused.</param>
    /// <returns>The exchange.</returns>
    public static FetchExchange Fail(string failure, FetchFailureKind kind = FetchFailureKind.Rule) => new(default, null, null, null, null, failure) { FailureKind = kind };
}
