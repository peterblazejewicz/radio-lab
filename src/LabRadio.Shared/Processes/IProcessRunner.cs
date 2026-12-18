// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Processes;

/// <summary>Runs an external program to completion; the seam between the player and the operating system.</summary>
public interface IProcessRunner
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

    /// <summary>
    /// Starts a program like <see cref="RunAsync"/> and returns its standard output up to the given bound, whether output was
    /// dropped beyond it, and the last characters of its standard error, bounded by the runner. Lines end with <c>\n</c>; the
    /// program still runs to its exit.
    /// </summary>
    /// <param name="fileName">The program name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="environment">The complete child environment; nothing is inherited.</param>
    /// <param name="outputLimit">The most characters of standard output kept.</param>
    /// <param name="cancellationToken">A token; cancelling it kills the child.</param>
    /// <returns>The run.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The program cannot start.</exception>
    Task<CapturedRun> RunCapturedAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int outputLimit, CancellationToken cancellationToken);
}

/// <summary>A finished run with its captured output.</summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">The standard output up to the bound of the call.</param>
/// <param name="OutputTruncated">True when standard output went beyond the bound.</param>
/// <param name="StandardError">The last characters of standard error.</param>
public sealed record CapturedRun(int ExitCode, string Output, bool OutputTruncated, string StandardError);
