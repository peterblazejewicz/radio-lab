// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Playout;

/// <summary>The entry that playout started last: one immutable value, replaced at each change.</summary>
/// <param name="Order">The running order on air.</param>
/// <param name="Entry">The entry.</param>
/// <param name="StartedAt">The time in the <c>started</c> record of the entry.</param>
/// <param name="Ended">Whether the entry has its <c>ended</c> record; the cue then stays until the next entry starts.</param>
internal sealed record PlayoutCue(RunningOrder Order, RunningOrderEntry Entry, DateTimeOffset StartedAt, bool Ended);
