// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using LabRadio.Director.Host.Playback;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.ServiceDefaults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the pw-play player and the silent lead-in (FR-016, research.md R7).</summary>
[Collection(nameof(EnvironmentSerial))]
public sealed class PwPlayPlayerTests : IDisposable
{
    private const string XdgKey = "XDG_RUNTIME_DIR";
    private const string PipeWireKey = "PIPEWIRE_RUNTIME_DIR";
    private const double IdentSeconds = 2.5;
    private readonly string _dir = Directory.CreateTempSubdirectory("labradio-player-").FullName;
    private readonly string? _xdgBefore = Environment.GetEnvironmentVariable(XdgKey);
    private readonly string? _pipeWireBefore = Environment.GetEnvironmentVariable(PipeWireKey);

    /// <inheritdoc/>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(XdgKey, this._xdgBefore);
        Environment.SetEnvironmentVariable(PipeWireKey, this._pipeWireBefore);
        Directory.Delete(this._dir, recursive: true);
    }

    /// <summary>The child environment holds only the runtime directory variable that is set.</summary>
    [Theory]
    [InlineData("xdg-placeholder", null, new[] { XdgKey })]
    [InlineData("xdg-placeholder", "pipewire-placeholder", new[] { XdgKey, PipeWireKey })]
    [InlineData(null, null, new string[0])]
    public async Task Child_environment_holds_only_the_runtime_directory_variables_that_are_setAsync(string? xdg, string? pipeWire, string[] expectedKeys)
    {
        Environment.SetEnvironmentVariable(XdgKey, xdg);
        Environment.SetEnvironmentVariable(PipeWireKey, pipeWire);
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        Assert.True(played);
        Assert.All(runner.Starts, s => Assert.Equal(expectedKeys.Order(), s.Environment.Keys.Order()));
        if (xdg is not null)
        {
            Assert.All(runner.Starts, s => Assert.Equal(xdg, s.Environment[XdgKey]));
        }
    }

    /// <summary>The lead-in plays first and the ident second, both on the default sink.</summary>
    [Fact]
    public async Task Lead_in_plays_first_then_the_ident_on_the_default_sinkAsync()
    {
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));
        string ident = this.Ident();

        bool played = await player.PlayAsync(ident, IdentSeconds, TestContext.Current.CancellationToken);

        Assert.True(played);
        Assert.Equal(2, runner.Starts.Count);
        Assert.All(runner.Starts, s => Assert.Equal("pw-play", s.FileName));
        Assert.Equal(44 + (2 * 16800), runner.Starts[0].FileLength);
        Assert.Equal([ident], runner.Starts[1].Arguments);
        Assert.Single(runner.Starts[0].Arguments);
    }

    /// <summary>The lead-in file has the configured length and is silent 24 kHz mono 16-bit PCM.</summary>
    [Theory]
    [InlineData(0.7)]
    [InlineData(3.0)]
    [InlineData(0.25)]
    public async Task Lead_in_file_has_the_configured_lengthAsync(double seconds)
    {
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(seconds));

        await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        byte[] wav = await File.ReadAllBytesAsync(runner.Starts[0].Arguments[0], TestContext.Current.CancellationToken);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        Assert.Equal(24000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));
        int dataLength = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40));
        Assert.Equal(wav.Length - 44, dataLength);
        Assert.Equal(seconds, dataLength / 48000.0, precision: 3);
        Assert.All(wav.Skip(44), b => Assert.Equal(0, b));
    }

    /// <summary>A lead-in of zero plays the ident only.</summary>
    [Fact]
    public async Task Lead_in_of_zero_plays_the_ident_onlyAsync()
    {
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.Zero);
        string ident = this.Ident();

        bool played = await player.PlayAsync(ident, IdentSeconds, TestContext.Current.CancellationToken);

        Assert.True(played);
        Assert.Equal([ident], Assert.Single(runner.Starts).Arguments);
    }

    /// <summary>A non-zero exit of the ident gives false.</summary>
    [Fact]
    public async Task Non_zero_exit_of_the_ident_gives_falseAsync()
    {
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        Assert.False(played);
        Assert.Equal(2, runner.Starts.Count);
    }

    /// <summary>A non-zero exit of the lead-in gives false and the ident does not start.</summary>
    [Fact]
    public async Task Non_zero_exit_of_the_lead_in_gives_false_and_the_ident_does_not_startAsync()
    {
        FakeAudioPlayer runner = new();
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    /// <summary>A player that cannot start gives false.</summary>
    [Fact]
    public async Task Player_that_cannot_start_gives_falseAsync()
    {
        FakeAudioPlayer runner = new();
        runner.FailToStart();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        Assert.False(played);
    }

    /// <summary>
    /// A player that does not exit is killed at lead-in + ident seconds + the fixed margin on the injected clock, and the
    /// play gives false (the sink is unavailable); one tick earlier it still runs.
    /// </summary>
    [Fact]
    public async Task Player_that_does_not_exit_is_killed_at_the_playback_limitAsync()
    {
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.Hang();
        FakeTimeProvider time = new();
        TimeSpan leadIn = TimeSpan.FromSeconds(0.7);
        PwPlayPlayer player = this.Create(runner, leadIn, time);
        TimeSpan limit = leadIn + TimeSpan.FromSeconds(IdentSeconds) + PwPlayPlayer.PlaybackMargin;

        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(limit - TimeSpan.FromTicks(1));
        bool killedEarly = runner.Starts[1].Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromTicks(1));
        bool played = await play.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(killedEarly);
        Assert.True(runner.Starts[1].Token.IsCancellationRequested);
        Assert.False(played);
    }

    /// <summary>A lead-in that does not exit is killed by the same limit and the ident does not start.</summary>
    [Fact]
    public async Task Lead_in_that_does_not_exit_is_killed_and_the_ident_does_not_startAsync()
    {
        FakeAudioPlayer runner = new();
        runner.Hang();
        FakeTimeProvider time = new();
        TimeSpan leadIn = TimeSpan.FromSeconds(0.7);
        PwPlayPlayer player = this.Create(runner, leadIn, time);

        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(leadIn + TimeSpan.FromSeconds(IdentSeconds) + PwPlayPlayer.PlaybackMargin);
        bool played = await play.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    private string Ident()
    {
        string path = Path.Combine(this._dir, "ident.wav");
        File.WriteAllBytes(path, FakeSpeechServer.BuildWav(100));
        return path;
    }

    private PwPlayPlayer Create(IProcessRunner runner, TimeSpan leadIn, TimeProvider? time = null) =>
        new(runner, this._dir, leadIn, time ?? TimeProvider.System, NullLogger<PwPlayPlayer>.Instance);
}
