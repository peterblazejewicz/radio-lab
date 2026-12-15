// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;

namespace LabRadio.Director.Host.Playout;

/// <summary>Runs an external program to completion; the seam between the player and the operating system.</summary>
internal interface IProcessRunner
{
    /// <summary>Starts a program with exactly the given environment and waits for it to exit.</summary>
    /// <param name="fileName">The program name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="environment">The complete child environment; nothing is inherited.</param>
    /// <param name="cancellationToken">A token; cancelling it kills the child.</param>
    /// <returns>The exit code.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The program cannot start.</exception>
    Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a program like <see cref="RunAsync"/> and also returns its standard output, bounded by the runner: lines end
    /// with <c>\n</c>, and output beyond the bound is read and dropped, so the program still runs to its exit.
    /// </summary>
    /// <param name="fileName">The program name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="environment">The complete child environment; nothing is inherited.</param>
    /// <param name="cancellationToken">A token; cancelling it kills the child.</param>
    /// <returns>The exit code and the bounded standard output.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The program cannot start.</exception>
    Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken);
}

/// <summary>The <see cref="Process"/>-based runner.</summary>
internal sealed class ProcessRunner : IProcessRunner
{
    /// <summary>The most characters of standard output that <see cref="RunForOutputAsync"/> keeps.</summary>
    internal const int OutputLimit = 4096;

    /// <inheritdoc/>
    public Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken) =>
        RunCoreAsync(fileName, arguments, environment, output: null, cancellationToken);

    /// <inheritdoc/>
    public async Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        StringBuilder output = new();
        int exitCode = await RunCoreAsync(fileName, arguments, environment, output, cancellationToken).ConfigureAwait(false);
        return (exitCode, output.ToString());
    }

    private static async Task<int> RunCoreAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, StringBuilder? output, CancellationToken cancellationToken)
    {
        ProcessStartInfo info = new(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.Environment.Clear();
        foreach ((string name, string value) in environment)
        {
            info.Environment[name] = value;
        }

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = new() { StartInfo = info };
        if (output is not null)
        {
            // Lines arrive on one thread at a time; the builder is read only after the exit wait, which also waits for the end of output.
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null && output.Length < OutputLimit)
                {
                    output.Append(e.Data).Append('\n');
                    output.Length = Math.Min(output.Length, OutputLimit);
                }
            };
        }

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process exited between the cancellation and the kill.
            }

            throw;
        }

        return process.ExitCode;
    }
}
