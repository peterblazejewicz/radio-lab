// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>What the display shows: the reply of the state route, in the JSON form of <see cref="RecordJson.Options"/>.</summary>
/// <param name="Phase">On air when there is a cue, else idle.</param>
/// <param name="Cue">The entry on air; null when idle.</param>
/// <param name="Entry">The content of the cue's entry; null when idle.</param>
/// <param name="NextStartLocal">The planned start of the next block in the time zone of the programme, without an offset; null on air, in a pause and when nothing is planned.</param>
/// <param name="Paused">Whether the broadcast is paused and nothing plays; the reply leaves it out when not.</param>
public sealed record DisplayState(
    DisplayPhase Phase,
    CueEvent? Cue,
    DisplayEntry? Entry,
    DateTime? NextStartLocal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Paused = false)
{
    /// <summary>The state route of the director host.</summary>
    public const string Route = "/control/display";
}

/// <summary>Whether a programme entry is on air. On the wire each is its snake_case name.</summary>
public enum DisplayPhase
{
    /// <summary>There is a cue.</summary>
    OnAir,

    /// <summary>There is no cue.</summary>
    Idle,
}
