// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>A typed error of <c>write</c>. It never holds a secret, a host name, a path or model text.</summary>
/// <param name="Code">The error code.</param>
/// <param name="Message">A fixed message for the code.</param>
/// <param name="Detail">The field name, or the operation or version that is not supported, if any.</param>
public sealed record WriteError(
    [property: JsonRequired] WriteErrorCode Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null);
