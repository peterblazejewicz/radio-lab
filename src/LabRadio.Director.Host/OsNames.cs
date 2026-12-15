// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host;

/// <summary>The name of the running OS, for log lines.</summary>
internal static class OsNames
{
    /// <summary>Gets the name of the running OS.</summary>
    /// <returns>Windows, macOS, Linux or other.</returns>
    internal static string Current() =>
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other";
}
