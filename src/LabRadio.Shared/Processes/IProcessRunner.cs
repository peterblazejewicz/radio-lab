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
}
