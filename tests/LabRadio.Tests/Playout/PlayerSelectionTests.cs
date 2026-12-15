// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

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

    /// <summary>The <c>leadIn</c> argument of a play sets the length of the silence; the configured lead-in and margin do not.</summary>
    [Fact]
    public async Task PlayAsync_LeadInArgument_SetsLeadInSilenceLengthAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, runner, isLinux: true).ConfigureAwait(true);
        IAudioPlayer player = host.Services.GetRequiredService<IAudioPlayer>();
        const int WavHeaderBytes = 44;
        const int BytesPerSecond = 24000 * 2;
        const int LeadInTenthsOfSecond = 12;
        const int BytesPerTenthOfSecond = BytesPerSecond / 10;

        // Act
        await player.PlayAsync("unused.wav", 1.0, 1.0, TimeSpan.FromMilliseconds(1200), TestContext.Current.CancellationToken);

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
        bool played = await player.PlayAsync("unused.wav", 1.0, 1.0, TimeSpan.Zero, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Empty(runner.Starts);
        string line = Assert.Single(host.Logs.Messages, m => m.Contains("No audio player for this OS", StringComparison.Ordinal));
        Assert.Contains("(" + os + ")", line, StringComparison.Ordinal);
    }
}
