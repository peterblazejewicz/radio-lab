// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;

namespace LabRadio.Shared.Processes;

/// <summary>The <see cref="Process"/>-based runner.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    /// <summary>The most characters of standard output that <see cref="RunForOutputAsync"/> keeps.</summary>
    internal const int OutputLimit = 4096;

    /// <summary>The most characters of standard error that <see cref="RunCapturedAsync"/> keeps: the last ones.</summary>
    internal const int StandardErrorLimit = 4096;

    /// <inheritdoc/>
    public Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken) =>
        RunCoreAsync(fileName, arguments, environment, output: null, error: null, cancellationToken);

    /// <inheritdoc/>
    public async Task<(int ExitCode, string Output)> RunForOutputAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        Capture output = new(OutputLimit);
        int exitCode = await RunCoreAsync(fileName, arguments, environment, output, error: null, cancellationToken).ConfigureAwait(false);
        return (exitCode, output.Text.ToString());
    }

    /// <inheritdoc/>
    public async Task<CapturedRun> RunCapturedAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int outputLimit, CancellationToken cancellationToken)
    {
        Capture output = new(outputLimit);
        StringBuilder error = new();
        int exitCode = await RunCoreAsync(fileName, arguments, environment, output, error, cancellationToken).ConfigureAwait(false);
        return new CapturedRun(exitCode, output.Text.ToString(), output.Truncated, error.ToString());
    }

    private static async Task<int> RunCoreAsync(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, Capture? output, StringBuilder? error, CancellationToken cancellationToken)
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
                if (e.Data is not null)
                {
                    output.Add(e.Data);
                }
            };
        }

        if (error is not null)
        {
            // The first characters are dropped so that the last ones, where a program states why it failed, are kept.
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    error.Append(e.Data).Append('\n');
                    error.Remove(0, Math.Max(0, error.Length - StandardErrorLimit));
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

            // The kill only starts the end of the process: the caller learns of the cancellation once the child has exited, so a
            // stop that waits for this call leaves no player running. The wait has no time bound: the kill ends the process.
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return process.ExitCode;
    }

    /// <summary>Standard output up to a bound; lines beyond it are read and dropped.</summary>
    private sealed class Capture(int limit)
    {
        public StringBuilder Text { get; } = new();

        public bool Truncated { get; private set; }

        public void Add(string line)
        {
            if (this.Text.Length + line.Length + 1 > limit)
            {
                this.Truncated = true;
            }

            if (this.Text.Length < limit)
            {
                this.Text.Append(line).Append('\n');
                this.Text.Length = Math.Min(this.Text.Length, limit);
            }
        }
    }
}
