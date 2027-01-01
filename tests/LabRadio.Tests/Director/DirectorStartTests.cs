// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Display;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Startup;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Director;

/// <summary>Host-level start tests of the director: its telemetry service name, the order of its hosted services and the clean-up before the first run.</summary>
public sealed class DirectorStartTests : IAsyncLifetime
{
    private const string AudioFolder = "audio";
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
        Directory.CreateDirectory(Path.Combine(stateRoot, AudioFolder));
        string part = Path.Combine(stateRoot, AudioFolder, new string('e', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1], TestContext.Current.CancellationToken);

        // Act
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            DirectorTestHost.ValidConfig(stateRoot, this._server.BaseUrl),
            new FakeAudioPlayer()).ConfigureAwait(true);

        // Assert
        Assert.False(File.Exists(part));
    }

    /// <summary>
    /// The production registration starts the hosted services in this order: the start-up checks, then the clean-up of <c>*.tmp</c> and
    /// <c>*.part</c> files, then every service that writes the state root, so no writer races the clean-up; the layout of the day is last.
    /// </summary>
    [Fact]
    public async Task AddDirector_ProductionRegistration_StartsCleanUpBeforeEveryStateWriterAsync()
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-director-").FullName;
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(DirectorTestHost.ValidConfig(stateRoot, this._server.BaseUrl));
        builder.AddDirector(isLinux: false);
        await using WebApplication app = builder.Build();

        // Act
        Type[] order = [.. app.Services.GetServices<IHostedService>().Select(s => s.GetType()).Where(t => t.Assembly == typeof(DirectorApp).Assembly)];

        // Assert
        Assert.Equal(
            [typeof(StartupChecks), typeof(TempFileCleanup), typeof(FeedSourceService), typeof(PlayoutService), typeof(PairPoolWarmUp), typeof(PreparationRunner), typeof(PreparationScheduler), typeof(StationPhrases), typeof(EpisodeStock), typeof(StateCleanup), typeof(DayLayout)],
            order);
    }
}
