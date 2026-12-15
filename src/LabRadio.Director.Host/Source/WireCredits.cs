// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Source;

/// <summary>The wire-service credits of <c>Source/Data/wire-credits.txt</c> (FR-005, research.md R11), loaded by <c>GateData.LoadWireCredits</c>.</summary>
/// <param name="Credits">The credits in file order; an empty list stops start-up.</param>
internal sealed record WireCredits(IReadOnlyList<string> Credits);
