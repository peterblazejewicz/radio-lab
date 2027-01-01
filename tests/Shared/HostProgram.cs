// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Reflection;
using LabRadio.Shared.Processes;

namespace LabRadio.Tests.Support;

/// <summary>Runs the built program of a host in a process of its own, so that a test sees its exit code and its output.</summary>
internal static class HostProgram
{
    private const int OutputLimit = 10000;

    /// <summary>Runs the program with the environment of this process, but with none of the radio's settings other than the given ones.</summary>
    /// <param name="host">The assembly of the host.</param>
    /// <param name="values">The configuration values.</param>
    /// <param name="arguments">The arguments of the program.</param>
    /// <returns>The exit code and the output.</returns>
    public static Task<CapturedRun> RunAsync(Assembly host, IReadOnlyDictionary<string, string?> values, params string[] arguments)
    {
        Dictionary<string, string> environment = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Where(e => !((string)e.Key).StartsWith("LabRadio", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        foreach ((string key, string? value) in values)
        {
            environment[key.Replace(":", "__", StringComparison.Ordinal)] = value!;
        }

        return new ProcessRunner().RunCapturedAsync("dotnet", [host.Location, .. arguments], environment, OutputLimit, TestContext.Current.CancellationToken);
    }
}
