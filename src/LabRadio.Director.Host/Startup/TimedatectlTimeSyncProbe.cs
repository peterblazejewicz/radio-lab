// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using LabRadio.Director.Host.Playout;

namespace LabRadio.Director.Host.Startup;

/// <summary>The Linux probe: <c>timedatectl show --property=NTPSynchronized --value</c> prints <c>yes</c> when the kernel clock is synchronised.</summary>
/// <param name="runner">The process runner; its output method bounds standard output.</param>
internal sealed class TimedatectlTimeSyncProbe(IProcessRunner runner) : ITimeSyncProbe
{
    private const string Program = "timedatectl";
    private const string Synchronised = "yes";
    private static readonly string[] s_arguments = ["show", "--property=NTPSynchronized", "--value"];

    /// <inheritdoc/>
    public async Task<TimeSyncStatus> ProbeAsync(CancellationToken cancellationToken)
    {
        try
        {
            (int exitCode, string output) = await runner.RunForOutputAsync(Program, s_arguments, new Dictionary<string, string>(), cancellationToken).ConfigureAwait(false);
            return exitCode == 0 && output.TrimEnd('\r', '\n') == Synchronised ? TimeSyncStatus.Synchronised : TimeSyncStatus.Unsynchronised;
        }
        catch (Win32Exception)
        {
            return TimeSyncStatus.Unsynchronised;
        }
    }
}
