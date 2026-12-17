// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>A <see cref="Random"/> whose <see cref="NextDouble"/> always gives one value, so a jitter factor is exact.</summary>
/// <param name="value">The value of every <see cref="NextDouble"/> call, in [0, 1).</param>
internal sealed class FixedRandom(double value) : Random
{
    /// <inheritdoc/>
    public override double NextDouble() => value;

    /// <inheritdoc/>
    protected override double Sample() => value;
}
