// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace LabRadio.Tests.Support;

/// <summary>
/// Runs one explicit test of this test program in a process of its own, for a value of the environment that a library reads once per
/// process.
/// </summary>
internal static class ChildTestProcess
{
    /// <summary>Starts this test program again with one environment variable set and the explicit test only, and waits for its end.</summary>
    /// <param name="testClass">The class of the explicit test.</param>
    /// <param name="testMethod">The name of the explicit test.</param>
    /// <param name="variable">The name of the environment variable.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The exit code and the output, whose last lines hold the totals.</returns>
    public static async Task<(int ExitCode, string Output)> RunAsync(Type testClass, string testMethod, string variable, string value)
    {
        string program = Environment.ProcessPath!;
        ProcessStartInfo start = new(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(testClass.Assembly.Location);
        }

        foreach (string argument in new[] { "-explicit", "only", "-method", testClass.FullName + "." + testMethod })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment[variable] = value;

        using Process process = Process.Start(start)!;
        try
        {
            string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            return (process.ExitCode, output);
        }
        finally
        {
            // Does nothing when the process has ended; a cancelled test must not leave it running.
            process.Kill(entireProcessTree: true);
        }
    }
}
