// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Hosting;

/// <summary>The process exit codes that the programs of this repository share.</summary>
public static class ExitCodes
{
    /// <summary>A missing or invalid setting, or another failed start-up check (sysexits <c>EX_CONFIG</c>).</summary>
    public const int ConfigurationError = 78;

    /// <summary>A device that the program needs is absent, at the start or later (sysexits <c>EX_UNAVAILABLE</c>).</summary>
    public const int DeviceUnavailable = 69;
}
