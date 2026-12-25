// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace LabRadio.Shared.Fetch;

/// <summary>The reasons for which a source is stopped: no request to its host, now or after a restart.</summary>
public static class StopReasons
{
    /// <summary>The stop reason of a 403 answer.</summary>
    public const string Http403 = "http_403";

    /// <summary>The stop reason of a 451 answer.</summary>
    public const string Http451 = "http_451";

    /// <summary>The reason for which a status stops a source.</summary>
    /// <param name="status">The status of an answer.</param>
    /// <returns>The stop reason of a 403 or a 451, or null for any other status.</returns>
    public static string? Of(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Forbidden => Http403,
        HttpStatusCode.UnavailableForLegalReasons => Http451,
        _ => null,
    };
}
