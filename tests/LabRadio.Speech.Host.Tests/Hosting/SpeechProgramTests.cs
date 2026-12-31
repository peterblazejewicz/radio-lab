// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Shared.Processes;
using LabRadio.Speech.Host.Agent;
using LabRadio.Speech.Host.Tests.Support;
using LabRadio.Tests.Support;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>
/// Tests for the end of the built speech program when a setting is missing or invalid. It runs with its real server, which asks for its
/// options before the start-up check; a test server does not.
/// </summary>
public sealed class SpeechProgramTests
{
    private const int ConfigExitCode = 78;

    /// <summary>
    /// A missing port or a bind address that is not loopback ends the program with exit code 78 and one error line that names the key: no
    /// value of a setting and no stack is in the output.
    /// </summary>
    /// <param name="key">The key changed.</param>
    /// <param name="value">Its value; null removes it.</param>
    /// <param name="failure">The failure in the line.</param>
    [Theory]
    [InlineData("LabRadio:Port", null, "LabRadio:Port is missing or not a port from 1024 to 65535.")]
    [InlineData("LabRadio:BindAddress", "192.0.2.10", "LabRadio:BindAddress is not a loopback IP address.")]
    public async Task Run_MissingOrInvalidSetting_Exits78WithOneLineThatNamesTheKeyAsync(string key, string? value, string failure)
    {
        // Arrange
        using SpeechHostFactory factory = new(settings =>
        {
            settings.Remove(key);
            if (value is not null)
            {
                settings[key] = value;
            }
        });

        // Act
        CapturedRun run = await HostProgram.RunAsync(typeof(SpeechAgent).Assembly, factory.Settings);

        // Assert
        Assert.Equal(ConfigExitCode, run.ExitCode);
        Assert.Equal($"fail: LabRadio.Speech.Host[0]\n      Start-up check failed: {failure}\n", run.Output);
        Assert.Empty(run.StandardError);
    }
}
