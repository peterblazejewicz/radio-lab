// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Fetch;

/// <summary>What kind of failure ended a fetch exchange.</summary>
public enum FetchFailureKind
{
    /// <summary>A rule refused the request or its answer; the failure is its code.</summary>
    Rule,

    /// <summary>The request was cancelled by no token of the caller, for example at its time limit.</summary>
    Timeout,

    /// <summary>The request or its body ended in an HTTP or I/O error.</summary>
    Transport,
}
