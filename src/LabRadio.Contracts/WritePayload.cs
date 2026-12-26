// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The request payload of <c>write</c>.</summary>
/// <param name="Title">The title of the news item; not empty or white space, at most <see cref="MaxTitleLength"/> characters.</param>
/// <param name="AllowRecorded">Whether a recorded reply may answer in place of the model.</param>
public sealed record WritePayload(string Title, bool AllowRecorded)
{
    /// <summary>The longest title in UTF-16 code units.</summary>
    public const int MaxTitleLength = 1000;
}
