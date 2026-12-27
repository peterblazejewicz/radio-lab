// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.ServiceDefaults;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Playout;

/// <summary>Tests for the pw-play player: the silent lead-in passed per play, the volume and the one play limit.</summary>
[Collection(nameof(EnvironmentSerial))]
public sealed class PwPlayPlayerTests : IDisposable
{
    private const string XdgKey = "XDG_RUNTIME_DIR";
    private const string PipeWireKey = "PIPEWIRE_RUNTIME_DIR";
    private const double IdentSeconds = 2.5;
    private const string Sink = "test.speaker-sink:0";
    private const double FullVolume = 1.0;
    private static readonly TimeSpan s_leadIn = TimeSpan.FromMilliseconds(700);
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
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.Equal(2, runner.Starts.Count);
        Assert.All(runner.Starts, s => Assert.Equal(expectedKeys.Order(), s.Environment.Keys.Order()));
        if (xdg is not null)
        {
            Assert.All(runner.Starts, s => Assert.Equal(xdg, s.Environment[XdgKey]));
        }
    }

    /// <summary>A non-zero lead-in plays the silence of that length first and the entry second, in one call, both on the named sink.</summary>
    [Fact]
    public async Task PlayAsync_NonZeroLeadIn_PlaysSilenceOfThatLengthThenEntryAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);
        string ident = this.Ident();

        // Act
        bool played = await player.PlayAsync(ident, IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.Equal(2, runner.Starts.Count);
        Assert.All(runner.Starts, s => Assert.Equal("pw-play", s.FileName));
        Assert.Equal(44 + (7 * 4800), runner.Starts[0].FileLength);
        Assert.Equal(SinkArguments("1", runner.Starts[0].Arguments[^1]), runner.Starts[0].Arguments);
        Assert.Equal(SinkArguments("1", ident), runner.Starts[1].Arguments);
    }

    /// <summary>A zero lead-in plays the entry only.</summary>
    [Fact]
    public async Task PlayAsync_ZeroLeadIn_PlaysEntryOnlyAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);
        string ident = this.Ident();

        // Act
        bool played = await player.PlayAsync(ident, IdentSeconds, FullVolume, TimeSpan.Zero, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(played);
        Assert.Equal(SinkArguments("1", ident), Assert.Single(runner.Starts).Arguments);
    }

    /// <summary>The volume is passed to <c>pw-play --volume</c> as the linear value, in invariant culture.</summary>
    /// <param name="volume">The linear volume.</param>
    /// <param name="expected">The expected argument text.</param>
    [Theory]
    [InlineData(1.0, "1")]
    [InlineData(0.5, "0.5")]
    [InlineData(0.5011872336272722, "0.5011872336272722")]
    public async Task PlayAsync_Volume_IsPassedAsLinearValueAsync(double volume, string expected)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);

        // Act
        await player.PlayAsync(this.Ident(), IdentSeconds, volume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.All(runner.Starts, s =>
        {
            int index = s.Arguments.ToList().IndexOf("--volume");
            Assert.True(index >= 0);
            Assert.Equal(expected, s.Arguments[index + 1]);
        });
    }

    /// <summary>Both starts name the sink with <c>--target</c> and do not reconnect to another target.</summary>
    [Fact]
    public async Task PlayAsync_BothStarts_TargetSinkAndDoNotReconnectAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);

        // Act
        await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, runner.Starts.Count);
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

    /// <summary>An absent sink makes pw-play exit non-zero (no fallback to another sink): false, and the entry does not start.</summary>
    [Fact]
    public async Task PlayAsync_AbsentSinkExitsNonZero_GivesFalseWithNoSecondStartAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    /// <summary>The lead-in file has the length passed as <c>leadIn</c> and is silent 24 kHz mono 16-bit PCM.</summary>
    /// <param name="leadInMilliseconds">The lead-in length.</param>
    /// <param name="expectedDataBytes">The expected data length: 48 bytes per millisecond.</param>
    [Theory]
    [InlineData(700, 700 * 48)]
    [InlineData(3000, 3000 * 48)]
    [InlineData(250, 250 * 48)]
    public async Task PlayAsync_LeadInFile_HasConfiguredLengthAsync(int leadInMilliseconds, int expectedDataBytes)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);

        // Act
        await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, TimeSpan.FromMilliseconds(leadInMilliseconds), TestContext.Current.CancellationToken);

        // Assert
        byte[] wav = await File.ReadAllBytesAsync(runner.Starts[0].Arguments[^1], TestContext.Current.CancellationToken);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        Assert.Equal(24000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));
        int dataLength = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40));
        Assert.Equal(wav.Length - 44, dataLength);
        Assert.Equal(expectedDataBytes, dataLength);
        Assert.All(wav.Skip(44), b => Assert.Equal(0, b));
    }

    /// <summary>A non-zero exit of the entry gives false.</summary>
    [Fact]
    public async Task PlayAsync_NonZeroExitOfIdent_GivesFalseAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(0);
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Equal(2, runner.Starts.Count);
    }

    /// <summary>A non-zero exit of the lead-in gives false and the entry does not start.</summary>
    [Fact]
    public async Task PlayAsync_NonZeroExitOfLeadIn_GivesFalseAndDoesNotStartIdentAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.ExitWith(1);
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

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
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool played = await player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
    }

    /// <summary>
    /// An entry that does not exit is killed at one limit, <c>leadIn</c> + seconds + the margin, on the injected clock: the lead-in
    /// passed with the call (zero when not due) is counted once and no second margin is added; one tick earlier it still runs.
    /// </summary>
    /// <param name="leadInMilliseconds">The lead-in passed with the call.</param>
    /// <param name="marginSeconds">The play margin.</param>
    /// <param name="limitMilliseconds">The expected limit.</param>
    [Theory]
    [InlineData(700, 1, 700 + 2500 + 1000)]
    [InlineData(700, 30, 700 + 2500 + 30000)]
    [InlineData(0, 5, 2500 + 5000)]
    public async Task PlayAsync_EntryThatDoesNotExit_IsKilledAtLeadInPlusSecondsPlusMarginAsync(int leadInMilliseconds, int marginSeconds, int limitMilliseconds)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        TimeSpan leadIn = TimeSpan.FromMilliseconds(leadInMilliseconds);
        if (leadIn > TimeSpan.Zero)
        {
            runner.ExitWith(0);
        }

        runner.Hang();
        FakeTimeProvider time = new();
        PwPlayPlayer player = this.Create(runner, time, TimeSpan.FromSeconds(marginSeconds));
        TimeSpan limit = TimeSpan.FromMilliseconds(limitMilliseconds);

        // Act
        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, leadIn, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(limit - TimeSpan.FromTicks(1));
        bool killedEarly = runner.Starts[^1].Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromTicks(1));
        bool played = await play.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(killedEarly);
        Assert.True(runner.Starts[^1].Token.IsCancellationRequested);
        Assert.False(played);
    }

    /// <summary>A lead-in that does not exit is killed by the same limit and the entry does not start.</summary>
    [Fact]
    public async Task PlayAsync_LeadInThatDoesNotExit_IsKilledAndIdentDoesNotStartAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.Hang();
        FakeTimeProvider time = new();
        TimeSpan margin = TimeSpan.FromSeconds(2);
        PwPlayPlayer player = this.Create(runner, time, margin);

        // Act
        Task<bool> play = player.PlayAsync(this.Ident(), IdentSeconds, FullVolume, s_leadIn, TestContext.Current.CancellationToken);
        await runner.WaitForHangAsync(TestContext.Current.CancellationToken);
        time.Advance(s_leadIn + TimeSpan.FromSeconds(IdentSeconds) + margin);
        bool played = await play.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(played);
        Assert.Single(runner.Starts);
    }

    /// <summary>A sink-mute call reads the default sink with <c>wpctl inspect</c>, then starts <c>wpctl set-mute</c> on the id that it read with 1 or 0; both get the child environment of <c>pw-play</c>.</summary>
    /// <param name="muted">The value of the call.</param>
    /// <param name="expected">The expected last argument.</param>
    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public async Task SetSinkMuteAsync_EachValue_StartsWpctlOnTheDefaultSinkAsync(bool muted, string expected)
    {
        // Arrange
        Environment.SetEnvironmentVariable(XdgKey, "xdg-placeholder");
        Environment.SetEnvironmentVariable(PipeWireKey, null);
        FakeAudioPlayer runner = new();
        PwPlayPlayer player = this.Create(runner);

        // Act
        bool done = await player.SetSinkMuteAsync(muted, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(done);
        PlayerStart start = Assert.Single(runner.SinkStarts);
        Assert.Equal("wpctl", start.FileName);
        Assert.Equal(["set-mute", "47", expected], start.Arguments);
        PlayerStart inspect = Assert.Single(runner.InspectStarts);
        Assert.Equal("wpctl", inspect.FileName);
        Assert.Equal(["inspect", "@DEFAULT_AUDIO_SINK@"], inspect.Arguments);
        Assert.Equal("xdg-placeholder", Assert.Single(inspect.Environment).Value);
        Assert.Equal([XdgKey], start.Environment.Keys);
        Assert.Equal("xdg-placeholder", start.Environment[XdgKey]);
        Assert.Empty(runner.Starts);
    }

    /// <summary>A sink command that exits non-zero or cannot start fails, and the player writes no log line for it.</summary>
    /// <param name="exitCode">The exit code; -1 for a start failure.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(-1)]
    public async Task SetSinkMuteAsync_CommandFails_ReturnsFalseWithNoLogLineAsync(int exitCode)
    {
        // Arrange
        FakeAudioPlayer runner = new();
        if (exitCode < 0)
        {
            runner.SinkFailToStart();
        }
        else
        {
            runner.SinkExitWith(exitCode);
        }

        using ListLoggerProvider logs = new();
        PwPlayPlayer player = this.Create(runner, logs: logs);

        // Act
        bool done = await player.SetSinkMuteAsync(true, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(done);
        Assert.Single(runner.SinkStarts);
        Assert.Empty(logs.Messages);
    }

    /// <summary>A sink command that does not exit within its timeout is killed there, waited for, and fails with no log line.</summary>
    [Fact]
    public async Task SetSinkMuteAsync_CommandHangs_IsKilledAtTheTimeoutAndFailsAsync()
    {
        // Arrange
        FakeAudioPlayer runner = new();
        runner.SinkHang();
        FakeTimeProvider time = new();
        using ListLoggerProvider logs = new();
        PwPlayPlayer player = this.Create(runner, time, logs: logs);

        // Act
        Task<bool> call = player.SetSinkMuteAsync(false, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runner.SinkStarts.Count == 1);
        time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        bool killedEarly = runner.SinkStarts[0].Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromTicks(1));
        bool done = await call.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(killedEarly);
        Assert.True(runner.SinkStarts[0].Token.IsCancellationRequested);
        Assert.False(done);
        Assert.Empty(logs.Messages);
    }

    /// <summary>The player of an OS without a provider controls no sink: the call starts nothing and succeeds.</summary>
    [Fact]
    public async Task SetSinkMuteAsync_NoAudioPlayer_SucceedsWithNoProcessAsync()
    {
        // Arrange
        using ListLoggerProvider logs = new();
        using LoggerFactory factory = new([logs]);
        NoAudioPlayer player = new(factory.CreateLogger<NoAudioPlayer>());

        // Act
        bool done = await player.SetSinkMuteAsync(true, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(done);
        Assert.Empty(logs.Messages);
    }

    private string Ident()
    {
        string path = Path.Combine(this._dir, "ident.wav");
        File.WriteAllBytes(path, TestClips.Build(1, StoredWav.SampleRate, 100));
        return path;
    }

    private static string[] SinkArguments(string volume, string path) => ["--target", Sink, "-P", "{ node.dont-reconnect = true }", "--volume", volume, path];

    private PwPlayPlayer Create(IProcessRunner runner, TimeProvider? time = null, TimeSpan? margin = null, ListLoggerProvider? logs = null) =>
        new(
            runner,
            this._dir,
            Sink,
            margin ?? TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            time ?? new FakeTimeProvider(),
            logs is null ? NullLogger<PwPlayPlayer>.Instance : new Logger<PwPlayPlayer>(new LoggerFactory([logs])));
}
