// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using LabRadio.Director.Host.Playback;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the real process runner: exit code, cleared environment, kill on cancel, failed start (FR-016).</summary>
public sealed class ProcessRunnerTests
{
    private const int FailureExitCode = 7;
    private const int SetExitCode = 3;
    private const int UnsetExitCode = 4;
    private const string ProbeName = "RADIO_LAB_PROBE";
    private const string ProbeValue = "present";
    private const string InheritedName = "PATH";
    private const string MissingProgram = "radio-lab-no-such-program";
    private static readonly TimeSpan s_cancelAfter = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan s_promptly = TimeSpan.FromSeconds(20);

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

    /// <summary>Cancelling the token ends a long-running child promptly with an <see cref="OperationCanceledException"/>.</summary>
    [Fact]
    public async Task RunAsync_Cancelled_ThrowsPromptlyAsync()
    {
        // Arrange
        ProcessRunner runner = new();
        (string file, string[] arguments) = LongRunning();
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(s_cancelAfter);
        Stopwatch watch = Stopwatch.StartNew();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(file, arguments, NoEnvironment, cts.Token)).ConfigureAwait(true);

        // Assert
        Assert.True(watch.Elapsed < s_promptly, $"The run ended after {watch.Elapsed}.");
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
