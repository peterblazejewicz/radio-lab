// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The request payload of <c>speak</c>.</summary>
/// <param name="Text">The text to read aloud.</param>
public sealed record SpeakPayload(string Text);
