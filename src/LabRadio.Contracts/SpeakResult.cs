// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The success result of <c>speak</c>.</summary>
/// <param name="Id">The audio key: 64 lower-case hexadecimal characters.</param>
/// <param name="Seconds">The audio duration in seconds, greater than 0, rounded to three decimals.</param>
public sealed record SpeakResult(string Id, double Seconds);
