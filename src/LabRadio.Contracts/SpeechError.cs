// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>A typed error of <c>speak</c>. It never holds a secret, a host name or a path.</summary>
/// <param name="Code">The error code.</param>
/// <param name="Message">A fixed message for the code.</param>
/// <param name="Detail">The field name, word or value that caused the error, if any.</param>
public sealed record SpeechError(
    [property: JsonRequired] SpeechErrorCode Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null);
