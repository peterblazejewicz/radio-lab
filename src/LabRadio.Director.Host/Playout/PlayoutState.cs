// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Playout;

/// <summary>What playout does with the sink. On the wire each is its snake_case name.</summary>
internal enum PlayoutActivity
{
    /// <summary>No player call runs.</summary>
    Idle,

    /// <summary>The readiness probe plays silence on the sink.</summary>
    Probing,

    /// <summary>An entry of the running order is on air.</summary>
    Airing,
}

/// <summary>The playout state: one immutable value, replaced at each change. Mute does not change it.</summary>
/// <param name="State">What playout does.</param>
/// <param name="EntryIndex">The index of the entry on air; null unless airing.</param>
/// <param name="Kind">The kind of the entry on air; null unless airing.</param>
/// <param name="Unit">The unit of the entry on air; null unless airing.</param>
internal sealed record PlayoutState(PlayoutActivity State, int? EntryIndex, EntryKind? Kind, int? Unit)
{
    /// <summary>Gets the state with no player call.</summary>
    public static PlayoutState Idle { get; } = new(PlayoutActivity.Idle, null, null, null);

    /// <summary>Gets the state of the readiness probe.</summary>
    public static PlayoutState Probing { get; } = new(PlayoutActivity.Probing, null, null, null);

    /// <summary>The state of one entry on air.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The state.</returns>
    public static PlayoutState Airing(RunningOrderEntry entry) => new(PlayoutActivity.Airing, entry.Index, entry.Kind, entry.Unit);
}
