// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Startup;

/// <summary>Reports whether the system clock is synchronised (FR-036; research.md R25).</summary>
internal interface ITimeSyncProbe
{
    /// <summary>Probes the clock once.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The clock state.</returns>
    Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken);
}

/// <summary>The clock state reported by a probe.</summary>
internal enum TimeSyncStatus
{
    /// <summary>The clock is synchronised.</summary>
    Synchronised,

    /// <summary>The clock is not synchronised, or the probe failed.</summary>
    Unsynchronised,

    /// <summary>This OS is not checked; start-up goes on.</summary>
    NotChecked,
}
