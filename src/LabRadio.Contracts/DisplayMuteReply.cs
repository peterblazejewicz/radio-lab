// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The reply of the mute and unmute routes of the display.</summary>
/// <param name="Outcome">The outcome of the mute or unmute call.</param>
/// <param name="Muted">The mute state after the call.</param>
public sealed record DisplayMuteReply(string Outcome, bool Muted);
