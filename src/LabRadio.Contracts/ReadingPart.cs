// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>One part of a Japanese sentence that is split for its readings.</summary>
/// <param name="Text">The text of the part; not empty.</param>
/// <param name="Reading">The reading of the text in hiragana; null and absent on the wire when the part has none.</param>
public sealed record ReadingPart(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reading = null)
{
    /// <summary>Gets the sentence that parts stand for: their texts put together in order.</summary>
    /// <param name="parts">The parts.</param>
    /// <returns>The text.</returns>
    public static string TextOf(IEnumerable<ReadingPart> parts) => string.Concat(parts.Select(part => part.Text));
}
