// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The content of the entry on air, as the display shows it.</summary>
/// <param name="Kind">The entry kind of the running order.</param>
/// <param name="Text">The text of the running order; null on the entries of a pair.</param>
/// <param name="Japanese">The Japanese sentence of a pair in parts; else null.</param>
/// <param name="English">The English sentence of a pair when it is shown; else null.</param>
/// <param name="Credit">The credit line, or null.</param>
public sealed record DisplayEntry(
    EntryKind Kind,
    string? Text,
    IReadOnlyList<ReadingPart>? Japanese,
    string? English,
    string? Credit);
