// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.AudioOutput.Host;
using LabRadio.Director.Host;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host;

namespace LabRadio.Tests.Startup;

/// <summary>
/// Tests for the end of the built programs when a setting is missing. They run with their real server, which asks for its options before
/// the start-up check; a test server does not.
/// </summary>
public sealed class ProgramStartupTests : IDisposable
{
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-program-startup-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>
    /// A missing setting, one that all hosts share or one of the host itself, ends the program with exit code 78 and one error line that
    /// names the key: no value of a setting and no stack is in the output.
    /// </summary>
    /// <param name="app">A class of the host.</param>
    /// <param name="key">The key removed.</param>
    /// <param name="failure">The failure in the line.</param>
    [Theory]
    [InlineData(typeof(DirectorApp), "LabRadio:Port", "LabRadio:Port is missing or not a port from 1024 to 65535.")]
    [InlineData(typeof(DirectorApp), "LabRadio:Playback:Sink", "LabRadio:Playback:Sink is missing or not a node name (1 to 256 letters, digits, '.', '_', '-' or ':', not starting with '-').")]
    [InlineData(typeof(WriterApp), "LabRadio:Port", "LabRadio:Port is missing or not a port from 1024 to 65535.")]
    [InlineData(typeof(WriterApp), "LabRadio:PublicBaseUrl", "LabRadio:PublicBaseUrl is missing or not an absolute http or https URL without a path, query, fragment or user information.")]
    [InlineData(typeof(AudioOutputApp), "LabRadio:AudioOutput:Port", "LabRadio:AudioOutput:Port is missing or not a port from 1024 to 65535.")]
    public async Task Run_SettingMissing_Exits78WithOneLineThatNamesTheKeyAsync(Type app, string key, string failure)
    {
        // Arrange
        Dictionary<string, string?> values = app == typeof(DirectorApp) ? DirectorTestHost.ValidConfig(this._stateRoot, s_speech)
            : app == typeof(WriterApp) ? WriterTestHost.ValidConfig(this._stateRoot)
            : AudioOutputTestHost.ValidConfig(this._stateRoot);
        Assert.True(values.Remove(key));

        // Act
        CapturedRun run = await HostProgram.RunAsync(app.Assembly, values);

        // Assert
        Assert.Equal(ConfigExitCode, run.ExitCode);
        Assert.Equal($"fail: {app.Namespace}[0]\n      Start-up check failed: {failure}\n", run.Output);
        Assert.Empty(run.StandardError);
    }
}
