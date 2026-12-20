// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Fetch;

/// <summary>The reasons for which a source is stopped: no request to its host, now or after a restart.</summary>
public static class StopReasons
{
    /// <summary>The stop reason of a 403 answer.</summary>
    public const string Http403 = "http_403";

    /// <summary>The stop reason of a 451 answer.</summary>
    public const string Http451 = "http_451";
}
