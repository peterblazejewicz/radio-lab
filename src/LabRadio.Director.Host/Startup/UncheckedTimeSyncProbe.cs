// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Startup;

/// <summary>The probe of every OS but Linux: it logs "not checked" with the OS name and lets start-up go on (plan.md Complexity Tracking).</summary>
/// <param name="logger">The logger.</param>
internal sealed class UncheckedTimeSyncProbe(ILogger<UncheckedTimeSyncProbe> logger) : ITimeSyncProbe
{
    /// <inheritdoc/>
    public Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken)
    {
        logger.LogWarning("Clock sync not checked on this OS ({Os}).", OsNames.Current());
        return Task.FromResult(TimeSyncStatus.NotChecked);
    }
}
