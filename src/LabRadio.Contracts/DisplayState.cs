// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>What the display shows: the reply of the state route, in the JSON form of <see cref="RecordJson.Options"/>.</summary>
/// <param name="Phase">On air when there is a cue, else idle.</param>
/// <param name="Cue">The entry on air; null when idle.</param>
/// <param name="Entry">The content of the cue's entry; null when idle.</param>
/// <param name="Muted">Whether mute is on.</param>
/// <param name="CanMute">Whether a programme is in preparation or on air, so that a mute takes effect.</param>
/// <param name="NextStartLocal">The date and time of the next scheduled start in the time zone of the programme, without an offset; null on air.</param>
public sealed record DisplayState(
    DisplayPhase Phase,
    CueEvent? Cue,
    DisplayEntry? Entry,
    bool Muted,
    bool CanMute,
    DateTime? NextStartLocal)
{
    /// <summary>The state route of the director host.</summary>
    public const string Route = "/control/display";

    /// <summary>The route that mutes the room speaker.</summary>
    public const string MuteRoute = Route + "/mute";

    /// <summary>The route that unmutes the room speaker.</summary>
    public const string UnmuteRoute = Route + "/unmute";
}

/// <summary>Whether a programme entry is on air. On the wire each is its snake_case name.</summary>
public enum DisplayPhase
{
    /// <summary>There is a cue.</summary>
    OnAir,

    /// <summary>There is no cue.</summary>
    Idle,
}
