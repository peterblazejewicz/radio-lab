// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Shared.Processes;

/// <summary>Tests for the real process runner: exit code, cleared environment, kill on cancel, failed start, bounded standard output.</summary>
public sealed class ProcessRunnerTests
{
    private const int FailureExitCode = 7;
    private const int CallBound = 262144;
    private const int SetExitCode = 3;
    private const int UnsetExitCode = 4;
    private const string ProbeName = "RADIO_LAB_PROBE";
    private const string ProbeValue = "present";
    private const string InheritedName = "PATH";
    private const string MissingProgram = "radio-lab-no-such-program";

    /// <summary>A program that exits with 0 gives 0.</summary>
    [Fact]
    public async Task RunAsync_ProgramExitsZero_ReturnsZeroAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell("exit 0", "exit 0");

        // Act
        int code = await runner.RunAsync(file, arguments, NoEnvironment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(0, code);
    }

    /// <summary>A program that exits with a nonzero code gives that code.</summary>
    [Fact]
    public async Task RunAsync_ProgramExitsNonZero_ReturnsItsExitCodeAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell($"exit {FailureExitCode}", $"exit {FailureExitCode}");

        // Act
        int code = await runner.RunAsync(file, arguments, NoEnvironment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(FailureExitCode, code);
    }

    /// <summary>A variable of the parent process is not inherited by the child.</summary>
    [Fact]
    public async Task RunAsync_ParentVariable_IsNotInheritedAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        Assert.False(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(InheritedName)));
        (string file, string[] arguments) = ProbeShell(InheritedName);

        // Act
        int code = await runner.RunAsync(file, arguments, NoEnvironment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(UnsetExitCode, code);
    }

    /// <summary>A variable in the given environment reaches the child.</summary>
    [Fact]
    public async Task RunAsync_GivenVariable_ReachesChildAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = ProbeShell(ProbeName);
        Dictionary<string, string> environment = new() { [ProbeName] = ProbeValue };

        // Act
        int code = await runner.RunAsync(file, arguments, environment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SetExitCode, code);
    }

    /// <summary>Cancelling the token ends the run of a long-running child with an <see cref="OperationCanceledException"/>.</summary>
    [Fact]
    public async Task RunAsync_Cancelled_ThrowsOperationCanceledExceptionAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = LongRunning();
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<int> run = runner.RunAsync(file, arguments, NoEnvironment, cts.Token);

        // Act
        await cts.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run).ConfigureAwait(true);
    }

    /// <summary>
    /// A cancelled run of a long-running child throws only after the child has exited: the child is gone when the call ends.
    /// The child is found as the one new process of its program name.
    /// </summary>
    [Fact]
    public async Task RunAsync_Cancelled_EndsOnlyAfterTheChildHasExitedAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = LongRunning();
        string name = Path.GetFileNameWithoutExtension(file);
        HashSet<int> before = [.. Process.GetProcessesByName(name).Select(p => p.Id)];
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<int> run = runner.RunAsync(file, arguments, NoEnvironment, cts.Token);
        Process? child = null;
        await Eventually.HoldsAsync(() => (child = Process.GetProcessesByName(name).FirstOrDefault(p => !before.Contains(p.Id))) is not null);
        using Process started = child!;

        // Act
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run).ConfigureAwait(true);

        // Assert
        Assert.True(started.HasExited);
    }

    /// <summary>A program that does not exist makes the start fail with a <see cref="Win32Exception"/>.</summary>
    [Fact]
    public async Task RunAsync_UnknownProgram_ThrowsWin32ExceptionAsync()
    {
        // Arrange
        ProcessRunner runner = new();

        // Act
        Task<int> run = runner.RunAsync(MissingProgram, [], NoEnvironment, TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<Win32Exception>(() => run).ConfigureAwait(true);
    }

    /// <summary>Standard output is returned with its exit code.</summary>
    [Fact]
    public async Task RunForOutputAsync_ShortOutput_ReturnsOutputAndExitCodeAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell($"echo yes& exit {FailureExitCode}", $"echo yes; exit {FailureExitCode}");

        // Act
        (int code, string output) = await runner.RunForOutputAsync(file, arguments, NoEnvironment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(FailureExitCode, code);
        Assert.Equal("yes\n", output);
    }

    /// <summary>Standard output beyond the bound is truncated, and the program still runs to its exit.</summary>
    [Fact]
    public async Task RunForOutputAsync_OutputBeyondBound_IsTruncatedAndProgramRunsToExitAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell(
            $"(for /L %i in (1,1,2000) do @echo 0123456789) & exit {SetExitCode}",
            $"i=0; while [ $i -lt 2000 ]; do echo 0123456789; i=$((i+1)); done; exit {SetExitCode}");

        // Act
        (int code, string output) = await runner.RunForOutputAsync(file, arguments, NoEnvironment, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SetExitCode, code);
        Assert.Equal(4096, output.Length);
        Assert.StartsWith("0123456789\n0123456789\n", output, StringComparison.Ordinal);
    }

    /// <summary>A per-call bound of 262,144 characters keeps that many, reports the truncation, and the program still runs to its exit.</summary>
    [Fact]
    public async Task RunCapturedAsync_OutputBeyondCallBound_KeepsBoundAndReportsTruncationAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        const string Line = "0123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789";
        (string file, string[] arguments) = Shell(
            $"(for /L %i in (1,1,3000) do @echo {Line}) & exit {SetExitCode}",
            $"i=0; while [ $i -lt 3000 ]; do echo {Line}; i=$((i+1)); done; exit {SetExitCode}");

        // Act
        CapturedRun run = await runner.RunCapturedAsync(file, arguments, NoEnvironment, CallBound, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SetExitCode, run.ExitCode);
        Assert.Equal(CallBound, run.Output.Length);
        Assert.True(run.OutputTruncated);
        Assert.StartsWith(Line + "\n" + Line + "\n", run.Output, StringComparison.Ordinal);
    }

    /// <summary>Output within the bound is returned whole and not reported as truncated.</summary>
    [Fact]
    public async Task RunCapturedAsync_OutputWithinBound_IsWholeAndNotTruncatedAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell($"echo yes& exit {FailureExitCode}", $"echo yes; exit {FailureExitCode}");

        // Act
        CapturedRun run = await runner.RunCapturedAsync(file, arguments, NoEnvironment, CallBound, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(FailureExitCode, run.ExitCode);
        Assert.Equal("yes\n", run.Output);
        Assert.False(run.OutputTruncated);
        Assert.Equal(string.Empty, run.StandardError);
    }

    /// <summary>Standard error is captured with its last 4,096 characters kept, and the program still runs to its exit.</summary>
    [Fact]
    public async Task RunCapturedAsync_LongStandardError_KeepsItsLastCharactersAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = Shell(
            $"(for /L %i in (1,1,2000) do @(echo 0123456789)1>&2) & (echo END)1>&2 & exit {SetExitCode}",
            $"i=0; while [ $i -lt 2000 ]; do echo 0123456789 >&2; i=$((i+1)); done; echo END >&2; exit {SetExitCode}");

        // Act
        CapturedRun run = await runner.RunCapturedAsync(file, arguments, NoEnvironment, CallBound, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(SetExitCode, run.ExitCode);
        Assert.Equal(4096, run.StandardError.Length);
        Assert.EndsWith("0123456789\n0123456789\nEND\n", run.StandardError, StringComparison.Ordinal);
        Assert.Equal(string.Empty, run.Output);
    }

    /// <summary>The child environment of a captured run is exactly the given one: a given variable reaches it, a parent variable does not.</summary>
    /// <param name="given">Whether the probe variable is given.</param>
    /// <param name="variable">The variable probed.</param>
    /// <param name="expected">The exit code: set or unset.</param>
    [Theory]
    [InlineData(true, ProbeName, SetExitCode)]
    [InlineData(false, InheritedName, UnsetExitCode)]
    public async Task RunCapturedAsync_Environment_IsExactlyTheGivenOneAsync(bool given, string variable, int expected)
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = ProbeShell(variable);
        Dictionary<string, string> environment = given ? new() { [ProbeName] = ProbeValue } : NoEnvironment;

        // Act
        CapturedRun run = await runner.RunCapturedAsync(file, arguments, environment, CallBound, TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Equal(expected, run.ExitCode);
    }

    private static Dictionary<string, string> NoEnvironment => [];

    /// <summary>The system shell with a script; the full path is needed because the child has no PATH.</summary>
    private static (string File, string[] Arguments) Shell(string windowsScript, string unixScript) =>
        OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", windowsScript])
            : ("/bin/sh", ["-c", unixScript]);

    /// <summary>A shell script that exits with <see cref="SetExitCode"/> when the variable is set, else <see cref="UnsetExitCode"/>.</summary>
    private static (string File, string[] Arguments) ProbeShell(string variable) => Shell(
        $"if defined {variable} (exit {SetExitCode}) else (exit {UnsetExitCode})",
        $"if [ -n \"${{{variable}:-}}\" ]; then exit {SetExitCode}; else exit {UnsetExitCode}; fi");

    /// <summary>A program that runs far longer than the test waits.</summary>
    private static (string File, string[] Arguments) LongRunning() =>
        OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "60", "127.0.0.1"])
            : ("/bin/sleep", ["60"]);
}
