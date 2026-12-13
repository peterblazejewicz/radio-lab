// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The closed list of error codes of the <c>speak</c> operation. On the wire each is its snake_case name.</summary>
public enum SpeechErrorCode
{
    /// <summary>Not JSON, a missing or mistyped field, a bad idempotency key, or metadata that disagrees with the envelope.</summary>
    InvalidEnvelope,

    /// <summary>The envelope operation is not <c>speak</c>.</summary>
    UnsupportedOp,

    /// <summary>The envelope version is not 1.</summary>
    UnsupportedVersion,

    /// <summary>The text is empty after trimming or over the configured cap.</summary>
    InvalidText,

    /// <summary>A word has no phonemes.</summary>
    NoPhonemes,

    /// <summary>The synthesised output is silent or its duration is out of range.</summary>
    VerifyFailed,

    /// <summary>The engine returned no samples.</summary>
    SynthesisFailed,
}
