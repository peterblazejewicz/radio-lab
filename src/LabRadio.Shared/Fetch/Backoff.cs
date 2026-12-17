// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Fetch;

/// <summary>The backoff after a failed request: the wait doubles, up to a cap.</summary>
public static class Backoff
{
    /// <summary>The cap of the doubled wait, 24 h (policy value).</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromHours(24);

    /// <summary>Doubles a wait, capped at <see cref="Cap"/>.</summary>
    /// <param name="wait">The current wait.</param>
    /// <returns>The doubled wait, at most <see cref="Cap"/>.</returns>
    public static TimeSpan Doubled(TimeSpan wait) => wait * 2 < Cap ? wait * 2 : Cap;
}
