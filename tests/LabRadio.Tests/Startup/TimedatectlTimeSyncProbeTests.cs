// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Startup;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Startup;

/// <summary>Tests for the Linux clock-sync probe through a fake process runner (FR-036; research.md R25).</summary>
public sealed class TimedatectlTimeSyncProbeTests
{
    /// <summary>
    /// The probe runs <c>timedatectl show --property=NTPSynchronized --value</c>; it reads the output only through the
    /// runner's bounded-output method (the fake gives output on no other path).
    /// </summary>
    [Fact]
    public async Task ProbeAsync_Run_UsesTimedatectlPropertyQueryAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Print("yes\n", 0);
        TimedatectlTimeSyncProbe probe = new(runner);

        // Act
        await probe.ProbeAsync(TestContext.Current.CancellationToken);

        // Assert
        PlayerStart start = Assert.Single(runner.Starts);
        Assert.Equal("timedatectl", start.FileName);
        Assert.Equal(["show", "--property=NTPSynchronized", "--value"], start.Arguments);
    }

    /// <summary>Output <c>yes</c> with exit code 0 is synchronised.</summary>
    [Theory]
    [InlineData("yes\n")]
    [InlineData("yes")]
    [InlineData("yes\r\n")]
    public async Task ProbeAsync_OutputYes_IsSynchronisedAsync(string output)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Print(output, 0);
        TimedatectlTimeSyncProbe probe = new(runner);

        // Act
        TimeSyncStatus status = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSyncStatus.Synchronised, status);
    }

    /// <summary>Any other output, or <c>yes</c> with a nonzero exit code, is not synchronised.</summary>
    [Theory]
    [InlineData("no\n", 0)]
    [InlineData("", 0)]
    [InlineData("yes yes\n", 0)]
    [InlineData("Yes\n", 0)]
    [InlineData("yes\n", 1)]
    public async Task ProbeAsync_OtherOutputOrFailedRun_IsUnsynchronisedAsync(string output, int exitCode)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Print(output, exitCode);
        TimedatectlTimeSyncProbe probe = new(runner);

        // Act
        TimeSyncStatus status = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSyncStatus.Unsynchronised, status);
    }

    /// <summary>A program that cannot start is not synchronised; the probe does not throw.</summary>
    [Fact]
    public async Task ProbeAsync_ProgramCannotStart_IsUnsynchronisedAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.FailToStart();
        TimedatectlTimeSyncProbe probe = new(runner);

        // Act
        TimeSyncStatus status = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSyncStatus.Unsynchronised, status);
    }
}
