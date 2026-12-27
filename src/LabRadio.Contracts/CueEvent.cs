// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The entry that is on air.</summary>
/// <param name="ProgrammeId">The programme id.</param>
/// <param name="EntryIndex">The index of the entry in the running order.</param>
/// <param name="StartedAt">The time of the as-run <c>started</c> record of the entry.</param>
public sealed record CueEvent(string ProgrammeId, int EntryIndex, DateTimeOffset StartedAt);
