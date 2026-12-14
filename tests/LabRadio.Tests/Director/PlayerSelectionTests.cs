// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Ident;
using LabRadio.Director.Host.Playback;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the choice of the audio player by OS (FR-016, research.md R7).</summary>
public sealed class PlayerSelectionTests : IAsyncLifetime
{
    private FakeSpeechServer _server = null!;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._server.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>On Linux the registered player is the PipeWire player.</summary>
    [Fact]
    public async Task Player_OnLinux_IsPipeWirePlayerAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer(), isLinux: true).ConfigureAwait(true);

        // Act
        IAudioPlayer player = host.Services.GetRequiredService<IAudioPlayer>();

        // Assert
        Assert.IsType<PwPlayPlayer>(player);
    }

    /// <summary>On every other OS the registered player is the no-player provider.</summary>
    [Fact]
    public async Task Player_OnOtherOs_IsNoAudioPlayerAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer(), isLinux: false).ConfigureAwait(true);

        // Act
        IAudioPlayer player = host.Services.GetRequiredService<IAudioPlayer>();

        // Assert
        Assert.IsType<NoAudioPlayer>(player);
    }

    /// <summary>The configured lead-in sets the length of the silence and the configured margin does not.</summary>
    [Fact]
    public async Task PlayAsync_ConfiguredLeadIn_SetsLeadInSilenceLengthAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, runner, isLinux: true).ConfigureAwait(true);
        IAudioPlayer player = host.Services.GetRequiredService<IAudioPlayer>();
        const int WavHeaderBytes = 44;
        const int BytesPerSecond = 24000 * 2;
        const int LeadInTenthsOfSecond = 7;
        const int BytesPerTenthOfSecond = BytesPerSecond / 10;

        // Act
        await player.PlayAsync("unused.wav", 1.0, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WavHeaderBytes + (LeadInTenthsOfSecond * BytesPerTenthOfSecond), runner.Starts[0].FileLength);
    }

    /// <summary>Without the OS seam the player follows the running OS: the PipeWire player on Linux, the no-player provider elsewhere.</summary>
    [Fact]
    public async Task Player_NoOsSeam_FollowsRunningOsAsync()
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-director-").FullName;
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(DirectorTestHost.ValidConfig(stateRoot, this._server.BaseUrl));
        builder.AddDirector();
        await using WebApplication app = builder.Build();

        // Act
        IAudioPlayer player = app.Services.GetRequiredService<IAudioPlayer>();

        // Assert
        Assert.IsType(OperatingSystem.IsLinux() ? typeof(PwPlayPlayer) : typeof(NoAudioPlayer), player);
        Directory.Delete(stateRoot, recursive: true);
    }

    /// <summary>The no-player provider returns false at once, starts no process and logs one line naming the OS.</summary>
    [Fact]
    public async Task PlayAsync_NoAudioPlayer_GivesFalseStartsNoProcessAndLogsOneLineAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, runner, isLinux: false).ConfigureAwait(true);
        IAudioPlayer player = host.Services.GetRequiredService<IAudioPlayer>();
        string os = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other";

        // Act
        bool played = await player.PlayAsync("unused.wav", 1.0, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Empty(runner.Starts);
        string line = Assert.Single(host.Logs.Messages, m => m.Contains("No audio player for this OS", StringComparison.Ordinal));
        Assert.Contains("(" + os + ")", line, StringComparison.Ordinal);
    }

    /// <summary>Through the ident route the no-player provider gives failed, sink_unavailable and starts no process.</summary>
    [Fact]
    public async Task Ident_OnOtherOs_ReportsSinkUnavailableAndStartsNoProcessAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, runner, isLinux: false).ConfigureAwait(true);

        // Act
        using HttpResponseMessage response = await host.PostIdentAsync();
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("failed", body.RootElement.GetProperty("outcome").GetString());
        Assert.Equal("sink_unavailable", body.RootElement.GetProperty("reason").GetString());
        Assert.Empty(runner.Starts);
    }

    /// <summary>The ident service depends on the player interface, not on a player class.</summary>
    [Fact]
    public void IdentService_Constructor_TakesAudioPlayerInterface()
    {
        // Arrange
        Type[] parameters = [.. typeof(IdentService).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)];

        // Act
        bool takesInterface = parameters.Contains(typeof(IAudioPlayer));

        // Assert
        Assert.True(takesInterface);
        Assert.DoesNotContain(typeof(PwPlayPlayer), parameters);
    }
}
