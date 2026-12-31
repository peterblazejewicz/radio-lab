// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.AudioOutput.Host;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.ServiceDefaults;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.AudioOutput;

/// <summary>Tests for the environment of the sink commands, without which they do not find the sound system.</summary>
[Collection(nameof(EnvironmentSerial))]
public sealed class SinkEnvironmentTests : IDisposable
{
    private const string RuntimeDirKey = "XDG_RUNTIME_DIR";
    private const string PipeWireKey = "PIPEWIRE_RUNTIME_DIR";

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-env-").FullName;
    private readonly string? _runtimeDirBefore = Environment.GetEnvironmentVariable(RuntimeDirKey);
    private readonly string? _pipeWireBefore = Environment.GetEnvironmentVariable(PipeWireKey);

    /// <inheritdoc/>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(RuntimeDirKey, this._runtimeDirBefore);
        Environment.SetEnvironmentVariable(PipeWireKey, this._pipeWireBefore);
        Directory.Delete(this._folder, recursive: true);
    }

    /// <summary>A command gets the two variables that name the sound system of the session and nothing else.</summary>
    [Fact]
    public async Task Look_Command_GetsOnlyTheRuntimeDirectoriesAsync()
    {
        // Arrange
        Environment.SetEnvironmentVariable(RuntimeDirKey, "xdg-placeholder");
        Environment.SetEnvironmentVariable(PipeWireKey, "pipewire-placeholder");
        ScriptedSink sink = new();
        using Speaker speaker = AudioOutputTestHost.CreateSpeaker(AudioOutputTestHost.ValidConfig(this._folder), sink, new FakeTimeProvider(), new ListLoggerProvider());

        // Act
        await speaker.LookAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new Dictionary<string, string> { [RuntimeDirKey] = "xdg-placeholder", [PipeWireKey] = "pipewire-placeholder" },
            sink.Environment!.ToDictionary());
    }
}
