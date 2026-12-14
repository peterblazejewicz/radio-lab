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
    private const string Sink = "test.speaker-sink:0";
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
    public async Task PlayAsync_ChildEnvironment_HoldsOnlyRuntimeDirectoryVariablesThatAreSetAsync(string? xdg, string? pipeWire, string[] expectedKeys)
    {
        // Arrange
        Environment.SetEnvironmentVariable(XdgKey, xdg);
        Environment.SetEnvironmentVariable(PipeWireKey, pipeWire);
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.All(runner.Starts, s => Assert.Equal(expectedKeys.Order(), s.Environment.Keys.Order()));
        if (xdg is not null)
        {
            Assert.All(runner.Starts, s => Assert.Equal(xdg, s.Environment[XdgKey]));
        }
    }

    /// <summary>The lead-in plays first and the ident second, both on the named sink.</summary>
    [Fact]
    public async Task PlayAsync_LeadIn_PlaysFirstThenIdentOnNamedSinkAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));
        string ident = this.Ident();

        // Act
        bool played = await player.PlayAsync(ident, IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.Equal(2, runner.Starts.Count);
        Assert.All(runner.Starts, s => Assert.Equal("pw-play", s.FileName));
        Assert.Equal(44 + (2 * 16800), runner.Starts[0].FileLength);
        Assert.Equal(ident, runner.Starts[1].Arguments[^1]);
        Assert.Equal(this.SinkArguments(runner.Starts[0].Arguments[^1]), runner.Starts[0].Arguments);
        Assert.Equal(this.SinkArguments(ident), runner.Starts[1].Arguments);
    }

    /// <summary>Both starts name the sink with <c>--target</c> and do not reconnect to another target.</summary>
    [Fact]
    public async Task PlayAsync_BothStarts_TargetSinkAndDoNotReconnectAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.All(runner.Starts, s =>
        {
            int target = s.Arguments.ToList().IndexOf("--target");
            Assert.True(target >= 0);
            Assert.Equal(Sink, s.Arguments[target + 1]);
            int props = s.Arguments.ToList().IndexOf("-P");
            Assert.True(props >= 0);
            Assert.Equal("{ node.dont-reconnect = true }", s.Arguments[props + 1]);
        });
    }

    /// <summary>An absent sink makes pw-play exit non-zero (no fallback to another sink): false, and the ident does not start.</summary>
    [Fact]
    public async Task PlayAsync_AbsentSinkExitsNonZero_GivesFalseWithNoSecondStartAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    /// <summary>The lead-in file has the configured length and is silent 24 kHz mono 16-bit PCM.</summary>
    [Theory]
    [InlineData(0.7)]
    [InlineData(3.0)]
    [InlineData(0.25)]
    public async Task PlayAsync_LeadInFile_HasConfiguredLengthAsync(double seconds)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(seconds));

        // Act
        await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        byte[] wav = await File.ReadAllBytesAsync(runner.Starts[0].Arguments[^1], TestContext.Current.CancellationToken);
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
    public async Task PlayAsync_LeadInOfZero_PlaysIdentOnlyAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner, TimeSpan.Zero);
        string ident = this.Ident();

        // Act
        bool played = await player.PlayAsync(ident, IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.Equal(this.SinkArguments(ident), Assert.Single(runner.Starts).Arguments);
    }

    /// <summary>A non-zero exit of the ident gives false.</summary>
    [Fact]
    public async Task PlayAsync_NonZeroExitOfIdent_GivesFalseAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Equal(2, runner.Starts.Count);
    }

    /// <summary>A non-zero exit of the lead-in gives false and the ident does not start.</summary>
    [Fact]
    public async Task PlayAsync_NonZeroExitOfLeadIn_GivesFalseAndDoesNotStartIdentAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    /// <summary>A player that cannot start gives false.</summary>
    [Fact]
    public async Task PlayAsync_PlayerThatCannotStart_GivesFalseAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.FailToStart();
        PwPlayPlayer player = this.Create(runner, TimeSpan.FromSeconds(0.7));

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
    }

    /// <summary>
    /// A player that does not exit is killed at lead-in + ident seconds + the configured margin on the injected clock, and
    /// the play gives false (the sink is unavailable); one tick earlier it still runs.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(30.0)]
    public async Task PlayAsync_PlayerThatDoesNotExit_IsKilledAtPlaybackLimitWithConfiguredMarginAsync(double marginSeconds)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.Hang();
        FakeTimeProvider time = new();
        TimeSpan leadIn = TimeSpan.FromSeconds(0.7);
        TimeSpan margin = TimeSpan.FromSeconds(marginSeconds);
        PwPlayPlayer player = this.Create(runner, leadIn, time, margin);
        TimeSpan limit = leadIn + TimeSpan.FromSeconds(IdentSeconds) + margin;

        // Act
        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(limit - TimeSpan.FromTicks(1));
        bool killedEarly = runner.Starts[1].Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromTicks(1));
        bool played = await play.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(killedEarly);
        Assert.True(runner.Starts[1].Token.IsCancellationRequested);
        Assert.False(played);
    }

    /// <summary>A lead-in that does not exit is killed by the same limit and the ident does not start.</summary>
    [Fact]
    public async Task PlayAsync_LeadInThatDoesNotExit_IsKilledAndIdentDoesNotStartAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Hang();
        FakeTimeProvider time = new();
        TimeSpan leadIn = TimeSpan.FromSeconds(0.7);
        TimeSpan margin = TimeSpan.FromSeconds(2);
        PwPlayPlayer player = this.Create(runner, leadIn, time, margin);

        // Act
        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(leadIn + TimeSpan.FromSeconds(IdentSeconds) + margin);
        bool played = await play.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    private string Ident()
    {
        string path = Path.Combine(this._dir, "ident.wav");
        File.WriteAllBytes(path, FakeSpeechServer.BuildWav(100));
        return path;
    }

    private string[] SinkArguments(string path) => ["--target", Sink, "-P", "{ node.dont-reconnect = true }", path];

    private PwPlayPlayer Create(IProcessRunner runner, TimeSpan leadIn, TimeProvider? time = null, TimeSpan? margin = null) =>
        new(runner, this._dir, Sink, leadIn, margin ?? TimeSpan.FromSeconds(5), time ?? TimeProvider.System, NullLogger<PwPlayPlayer>.Instance);
}
