// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The closed list of error codes of the <c>write</c> operation. On the wire each is its snake_case name.</summary>
public enum WriteErrorCode
{
    /// <summary>Not JSON, a missing or mistyped field, a bad idempotency key, or metadata that disagrees with the envelope.</summary>
    InvalidEnvelope,

    /// <summary>The envelope operation is not <c>write</c>.</summary>
    UnsupportedOp,

    /// <summary>The envelope version is not 1.</summary>
    UnsupportedVersion,

    /// <summary>The title is empty, only white space or over the limit.</summary>
    InvalidTitle,

    /// <summary>The model server gave no answer.</summary>
    ModelUnreachable,

    /// <summary>The model server did not answer within the limit of the call.</summary>
    ModelTimeout,

    /// <summary>The model server gave an HTTP error status or a reply that does not parse.</summary>
    ModelError,

    /// <summary>The reply of the model held reasoning.</summary>
    Reasoning,

    /// <summary>Only recorded replies may answer, and the corpus has none for the request.</summary>
    ReplayMiss,
}
