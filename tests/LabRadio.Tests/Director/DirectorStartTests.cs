// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Director;

/// <summary>Host-level start tests of the director: its telemetry service name and the clean-up before the first run.</summary>
public sealed class DirectorStartTests : IAsyncLifetime
{
    private const string ServiceName = "labradio.director";
    private FakeSpeechServer _server = null!;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._server.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>The director exports its telemetry under the service name <c>labradio.director</c>.</summary>
    [Fact]
    public async Task Start_Telemetry_ServiceNameIsLabRadioDirectorAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);

        // Act
        OpenTelemetry.Resources.Resource resource = host.Services.GetRequiredService<TracerProvider>().GetResource();

        // Assert
        Assert.Equal(ServiceName, resource.Attributes.Single(a => a.Key == "service.name").Value);
    }

    /// <summary>Part files left by a crash are deleted when the host starts.</summary>
    [Fact]
    public async Task Start_PartFiles_AreDeletedWhenHostStartsAsync()
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-director-").FullName;
        Directory.CreateDirectory(Path.Combine(stateRoot, "audio"));
        string part = Path.Combine(stateRoot, "audio", new string('e', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1], TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            DirectorTestHost.ValidConfig(stateRoot, this._server.BaseUrl),
            new FakeAudioPlayer()).ConfigureAwait(true);

        // Assert
        Assert.False(File.Exists(part));
    }
}
