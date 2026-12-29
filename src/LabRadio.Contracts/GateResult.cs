// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The verdict of the content gate on one brief.</summary>
/// <param name="ItemId">The item id.</param>
/// <param name="Verdict">Pass or drop.</param>
/// <param name="Rule">The failing rule; null on pass.</param>
/// <param name="Token">The failing span, name part or shared run; null on pass.</param>
/// <param name="OverlapScore">The longest shared run in words; 0 when not computed.</param>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="FeedId">The feed id.</param>
/// <param name="At">When the verdict was given.</param>
public sealed record GateResult(
    string ItemId,
    GateVerdict Verdict,
    GateRule? Rule,
    string? Token,
    int OverlapScore,
    string ProgrammeId,
    string FeedId,
    DateTimeOffset At);

/// <summary>The gate verdict. On the wire each is its snake_case name.</summary>
public enum GateVerdict
{
    /// <summary>The brief goes on.</summary>
    Pass,

    /// <summary>The brief is dropped.</summary>
    Drop,
}

/// <summary>The gate rule that dropped a brief. On the wire each is its snake_case name.</summary>
public enum GateRule
{
    /// <summary>A number in the brief is not in the source.</summary>
    Number,

    /// <summary>A name in the brief is not in the source.</summary>
    Name,

    /// <summary>The brief copies too long a run of the source.</summary>
    Overlap,

    /// <summary>The brief is empty.</summary>
    Empty,

    /// <summary>A translation has a Japanese character.</summary>
    JapaneseText,

    /// <summary>One of two translations names a kind of institution that the other does not.</summary>
    Institution,
}
