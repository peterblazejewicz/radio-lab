// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.AudioOutput.Host;
using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.AudioOutput;

/// <summary>
/// Tests for the mute and the level of the speaker over a scripted sink: what a call changes, what lasts over a restart and a return of the
/// device, and the time of day that ends a mute. A new speaker over the same folder is an agent that was restarted.
/// </summary>
public sealed class SpeakerStateTests : IDisposable
{
    private const string UnmuteTimeKey = "LabRadio:AudioOutput:UnmuteTime";
    private const string TimeZoneKey = "LabRadio:AudioOutput:TimeZone";
    private const string NewYork = "America/New_York";
    private const string OtherSink = "test.other-sink:0";
    private const string NotConnected = "device_not_connected";
    private const string CommandFailed = "command_failed";
    private static readonly DateTimeOffset s_noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_unmuteTime = new(2026, 12, 31, 7, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-").FullName;
    private readonly Dictionary<string, string?> _values;
    private readonly FakeTimeProvider _time = new(s_noon);
    private readonly ScriptedSink _sink = new();
    private readonly ListLoggerProvider _logs = new();

    /// <summary>Initializes a new instance of the <see cref="SpeakerStateTests"/> class.</summary>
    public SpeakerStateTests() => this._values = AudioOutputTestHost.ValidConfig(this._folder);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string StateFile => Path.Combine(this._folder, "audio-output.json");

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>Before the first look there is no level and no device; after it the state is that of the sink, and nothing has changed it.</summary>
    [Fact]
    public async Task Look_FirstStart_GivesTheStateOfTheSinkAsync()
    {
        // Arrange
        using Speaker speaker = this.Start();
        SpeakerState before = speaker.State;

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: null, Muted: false, Connected: false), before);
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
        Assert.Equal(["inspect @DEFAULT_AUDIO_SINK@", "get-volume 47"], this._sink.Commands);
    }

    /// <summary>A level of the sink is read in per cent, with its mute; one over 100 shows as 100.</summary>
    /// <param name="text">What the sink-control program prints.</param>
    /// <param name="level">The level.</param>
    /// <param name="muted">Whether the sink is muted.</param>
    [Theory]
    [InlineData("Volume: 0.00\n", 0, false)]
    [InlineData("Volume: 0.07 [MUTED]\n", 7, true)]
    [InlineData("Volume: 0.29\n", 29, false)]
    [InlineData("Volume: 1.00\n", 100, false)]
    [InlineData("Volume: 1.50 [MUTED]\n", 100, true)]
    public async Task Look_PrintedVolume_GivesLevelAndMuteAsync(string text, int level, bool muted)
    {
        // Arrange
        this._sink.VolumeText = text;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(level, muted, Connected: true), speaker.State);
        Assert.Empty(this._sink.Changes);
    }

    /// <summary>A sink that is there but whose volume cannot be read is not connected; the program ends with 0 in that case too.</summary>
    /// <param name="text">What the sink-control program prints.</param>
    [Theory]
    [InlineData("")]
    [InlineData("Node '47' not found\n")]
    [InlineData("Volume: loud\n")]
    [InlineData("Volume: 0.40 [OTHER]\n")]
    public async Task Look_UnreadableVolume_IsNotConnectedAsync(string text)
    {
        // Arrange
        this._sink.VolumeText = text;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: null, Muted: false, Connected: false), speaker.State);
    }

    /// <summary>The node name of the sink is read with the mark of a printed property before it and without one.</summary>
    /// <param name="isMarked">Whether the line of the name has the mark.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Look_NodeNameWithOrWithoutItsMark_IsConnectedAsync(bool isMarked)
    {
        // Arrange
        this._sink.IsNameMarked = isMarked;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
    }

    /// <summary>A look at the default sink that fails is no reading, also when the program has printed properties.</summary>
    [Fact]
    public async Task Look_ProgramFails_IsNotConnectedAsync()
    {
        // Arrange
        this._sink.LookExitCode = 1;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: null, Muted: false, Connected: false), speaker.State);
    }

    /// <summary>A mute changes the sink and then the file, which holds its time; the level stays.</summary>
    [Fact]
    public async Task Mute_DeviceThere_MutesTheSinkAndSavesTheTimeAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();

        // Act
        (SpeakerState? state, string? error) = await speaker.MuteAsync(Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 40, Muted: true, Connected: true), null), (state, error));
        Assert.Equal(state, speaker.State);
        Assert.Equal(["set-mute 47 1"], this._sink.Changes);
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>An unmute changes the sink and takes the time of the mute out of the file.</summary>
    [Fact]
    public async Task Unmute_Muted_UnmutesTheSinkAndClearsTheTimeAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);

        // Act
        (SpeakerState? state, string? error) = await speaker.UnmuteAsync(Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 40, Muted: false, Connected: true), null), (state, error));
        Assert.Equal(["set-mute 47 1", "set-mute 47 0"], this._sink.Changes);
        Assert.Equal("""{"muted_at":null,"level":null}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>A new level changes the sink and the file; the mute and its time stay.</summary>
    [Fact]
    public async Task SetLevel_Muted_ChangesOnlyTheLevelAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);

        // Act
        (SpeakerState? state, string? error) = await speaker.SetLevelAsync(65, Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 65, Muted: true, Connected: true), null), (state, error));
        Assert.Equal(["set-mute 47 1", "set-volume 47 65%"], this._sink.Changes);
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":65}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>The level that the sink has already needs no command; from then on the file holds it, so it lasts.</summary>
    [Fact]
    public async Task SetLevel_LevelOfTheSink_IsSavedWithoutACommandAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();

        // Act
        (SpeakerState? state, _) = await speaker.SetLevelAsync(40, Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), state);
        Assert.Empty(this._sink.Changes);
        Assert.Equal("""{"muted_at":null,"level":40}""", File.ReadAllText(this.StateFile));
        Assert.Single(this._logs.Messages, m => m == "Speaker change set_level: done.");
    }

    /// <summary>The full level brings down a sink that another program has set higher.</summary>
    [Fact]
    public async Task SetLevel_SinkOverTheFullLevel_SetsTheFullLevelAsync()
    {
        // Arrange
        this._sink.Level = 150;
        using Speaker speaker = await this.StartWithDeviceAsync();

        // Act
        (SpeakerState? state, _) = await speaker.SetLevelAsync(100, Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 100, Muted: false, Connected: true), state);
        Assert.Equal(["set-volume 47 100%"], this._sink.Changes);
    }

    /// <summary>A repeated mute, unmute or level gives the same reply, changes neither the sink nor the file, and writes no log line.</summary>
    /// <param name="call">The call.</param>
    [Theory]
    [InlineData("mute")]
    [InlineData("unmute")]
    [InlineData("set_level")]
    public async Task Change_Repeated_GivesTheSameReplyAndWritesNothingAsync(string call)
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        (SpeakerState? first, _) = await CallAsync(speaker, call);
        int changes = this._sink.Changes.Count;
        int lines = this._logs.Messages.Count;
        File.Delete(this.StateFile);
        this._time.Advance(TimeSpan.FromMinutes(5));

        // Act
        (SpeakerState? second, string? error) = await CallAsync(speaker, call);

        // Assert
        Assert.Equal((first, null), (second, error));
        Assert.Equal(changes, this._sink.Changes.Count);
        Assert.Equal(lines, this._logs.Messages.Count);
        Assert.False(File.Exists(this.StateFile));
    }

    /// <summary>Each call without a usable device gives its error and changes neither a sink nor the file; the last known values stay.</summary>
    /// <param name="call">The call.</param>
    /// <param name="defaultSink">The node name of the default sink; null for none.</param>
    [Theory]
    [InlineData("mute", null)]
    [InlineData("unmute", null)]
    [InlineData("set_level", null)]
    [InlineData("mute", OtherSink)]
    [InlineData("unmute", OtherSink)]
    [InlineData("set_level", OtherSink)]
    [InlineData("mute", "test.speaker-sink:0.monitor")]
    [InlineData("mute", "test.speaker-sink")]
    [InlineData("mute", "Test.speaker-sink:0")]
    public async Task Change_SinkAbsentOrNotTheDefault_ChangesNothingAsync(string call, string? defaultSink)
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        string file = File.ReadAllText(this.StateFile);
        this._sink.DefaultName = defaultSink;

        // Act
        (SpeakerState? state, string? error) = await CallAsync(speaker, call);

        // Assert
        Assert.Equal((null, NotConnected), (state, error));
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: false), speaker.State);
        Assert.Empty(this._sink.Changes);
        Assert.Equal(file, File.ReadAllText(this.StateFile));
    }

    /// <summary>A sink-control program that cannot start is a device that is not connected.</summary>
    [Fact]
    public async Task Change_ProgramCannotStart_ChangesNothingAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        this._sink.CannotStart = true;

        // Act
        (SpeakerState? state, string? error) = await speaker.MuteAsync(Token);

        // Assert
        Assert.Equal((null, NotConnected), (state, error));
        Assert.False(speaker.State.Connected);
    }

    /// <summary>A command that the sound system refuses gives its error, and the file stays.</summary>
    /// <param name="call">The call.</param>
    [Theory]
    [InlineData("mute")]
    [InlineData("set_level")]
    public async Task Change_CommandRefused_FailsAndSavesNothingAsync(string call)
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        string file = File.ReadAllText(this.StateFile);
        this._sink.ChangeExitCode = 3;

        // Act
        (SpeakerState? state, string? error) = await CallAsync(speaker, call);

        // Assert
        Assert.Equal((null, CommandFailed), (state, error));
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
        Assert.Equal(file, File.ReadAllText(this.StateFile));
    }

    /// <summary>A restart changes neither mute nor level: a sink that has lost both gets them again, and the mute keeps its time.</summary>
    [Fact]
    public async Task Look_RestartWhileMuted_SetsMuteAndLevelAgainAsync()
    {
        // Arrange
        using (Speaker before = await this.StartWithDeviceAsync())
        {
            await before.MuteAsync(Token);
            await before.SetLevelAsync(65, Token);
        }

        (this._sink.Muted, this._sink.Level) = (false, 40);
        this._time.Advance(TimeSpan.FromHours(1));
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 65, Muted: true, Connected: true), speaker.State);
        Assert.Equal((true, 65), (this._sink.Muted, this._sink.Level));
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":65}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>A restart with a device that is as the file says runs no command that changes it.</summary>
    [Fact]
    public async Task Look_RestartWithTheSameSink_ChangesNothingAsync()
    {
        // Arrange
        using (Speaker before = await this.StartWithDeviceAsync())
        {
            await before.MuteAsync(Token);
        }

        int changes = this._sink.Changes.Count;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: true, Connected: true), speaker.State);
        Assert.Equal(changes, this._sink.Changes.Count);
    }

    /// <summary>An agent that starts while muted and without the device knows of the mute, not of the level.</summary>
    [Fact]
    public async Task Look_RestartWhileMutedWithoutTheDevice_ShowsTheMuteAsync()
    {
        // Arrange
        using (Speaker before = await this.StartWithDeviceAsync())
        {
            await before.MuteAsync(Token);
        }

        this._sink.DefaultName = null;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: null, Muted: true, Connected: false), speaker.State);
    }

    /// <summary>A device that comes back before the time of the unmute gets the mute and the level of before.</summary>
    [Fact]
    public async Task Look_DeviceComesBack_SetsMuteAndLevelAgainAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        await speaker.SetLevelAsync(65, Token);
        this._sink.DefaultName = OtherSink;
        await speaker.LookAsync(Token);
        SpeakerState away = speaker.State;
        (this._sink.DefaultName, this._sink.Muted, this._sink.Level) = (AudioOutputTestHost.SinkName, false, 80);

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 65, Muted: true, Connected: false), away);
        Assert.Equal(new SpeakerState(Level: 65, Muted: true, Connected: true), speaker.State);
        Assert.Equal(["set-mute 47 1", "set-volume 47 65%", "set-volume 47 65%", "set-mute 47 1"], this._sink.Changes);
    }

    /// <summary>A device that comes back muted while the file has no mute is unmuted; without a saved level its own stays.</summary>
    [Fact]
    public async Task Look_DeviceComesBackMuted_UnmutesItAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        this._sink.DefaultName = null;
        await speaker.LookAsync(Token);
        (this._sink.DefaultName, this._sink.Muted, this._sink.Level) = (AudioOutputTestHost.SinkName, true, 80);

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 80, Muted: false, Connected: true), speaker.State);
        Assert.Equal(["set-mute 47 0"], this._sink.Changes);
    }

    /// <summary>A call that is the first to find the device again gives it the mute of before as well.</summary>
    [Fact]
    public async Task SetLevel_FirstToFindTheDeviceAgain_SetsTheMuteOfBeforeTooAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._sink.DefaultName = null;
        await speaker.LookAsync(Token);
        (this._sink.DefaultName, this._sink.Muted) = (AudioOutputTestHost.SinkName, false);

        // Act
        (SpeakerState? state, _) = await speaker.SetLevelAsync(65, Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 65, Muted: true, Connected: true), state);
        Assert.Equal((true, 65), (this._sink.Muted, this._sink.Level));
    }

    /// <summary>The time of the unmute ends a mute at the first look from that instant on, not before, and the level stays.</summary>
    [Fact]
    public async Task Look_UnmuteTimePasses_EndsTheMuteAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._time.SetUtcNow(s_unmuteTime.AddTicks(-1));
        await speaker.LookAsync(Token);
        bool mutedBefore = speaker.State.Muted && this._sink.Muted;
        this._time.SetUtcNow(s_unmuteTime);

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.True(mutedBefore);
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
        Assert.False(this._sink.Muted);
        Assert.Equal("""{"muted_at":null,"level":null}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>A time of the unmute that passed while the agent did not run ends the mute at the next start.</summary>
    [Fact]
    public async Task Look_UnmuteTimePassedWhileStopped_EndsTheMuteAtTheStartAsync()
    {
        // Arrange
        using (Speaker before = await this.StartWithDeviceAsync())
        {
            await before.MuteAsync(Token);
        }

        this._time.SetUtcNow(s_unmuteTime.AddHours(3));
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
        Assert.False(this._sink.Muted);
    }

    /// <summary>A time of the unmute that passes without the device changes nothing then; the mute ends when the device comes back.</summary>
    [Fact]
    public async Task Look_UnmuteTimePassesWithoutTheDevice_EndsTheMuteAtItsReturnAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._sink.DefaultName = OtherSink;
        this._time.SetUtcNow(s_unmuteTime.AddMinutes(1));
        await speaker.LookAsync(Token);
        (SpeakerState away, int changesAway) = (speaker.State, this._sink.Changes.Count);
        this._sink.DefaultName = AudioOutputTestHost.SinkName;

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 40, Muted: true, Connected: false), 1), (away, changesAway));
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), speaker.State);
        Assert.Equal(["set-mute 47 1", "set-mute 47 0"], this._sink.Changes);
        Assert.Equal("""{"muted_at":null,"level":null}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>A mute set at the very minute of the unmute, also at its first instant, lasts until that time of the next day.</summary>
    /// <param name="secondsAfter">The seconds from the time of the unmute to the mute.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public async Task Look_MuteSetAtTheUnmuteTime_LastsUntilTheNextDayAsync(int secondsAfter)
    {
        // Arrange
        this._time.SetUtcNow(s_unmuteTime.AddSeconds(secondsAfter));
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._time.SetUtcNow(s_unmuteTime.AddDays(1).AddTicks(-1));
        await speaker.LookAsync(Token);
        bool mutedBefore = this._sink.Muted;
        this._time.SetUtcNow(s_unmuteTime.AddDays(1));

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.True(mutedBefore);
        Assert.False(this._sink.Muted);
    }

    /// <summary>
    /// A mute that is the first call from the time of the unmute on, before any look, is a new one: its time is now, and it lasts until the next day.
    /// </summary>
    /// <param name="secondsAfter">The seconds from the time of the unmute to the call.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public async Task Mute_FirstCallFromTheUnmuteTimeOn_LastsUntilTheNextDayAsync(int secondsAfter)
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._time.SetUtcNow(s_unmuteTime.AddSeconds(secondsAfter));

        // Act
        (SpeakerState? state, _) = await speaker.MuteAsync(Token);
        string file = await File.ReadAllTextAsync(this.StateFile, Token);
        this._time.SetUtcNow(s_unmuteTime.AddDays(1).AddTicks(-1));
        await speaker.LookAsync(Token);
        bool mutedBefore = this._sink.Muted;
        this._time.SetUtcNow(s_unmuteTime.AddDays(1));
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: true, Connected: true), state);
        Assert.Equal(secondsAfter == 0 ? """{"muted_at":"2026-12-31T07:00:00+00:00","level":null}""" : """{"muted_at":"2026-12-31T07:01:30+00:00","level":null}""", file);
        Assert.True(mutedBefore);
        Assert.False(this._sink.Muted);
    }

    /// <summary>A new level that is the first call from the time of the unmute on, before any look, also ends the mute.</summary>
    [Fact]
    public async Task SetLevel_FirstCallFromTheUnmuteTimeOn_EndsTheMuteAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._time.SetUtcNow(s_unmuteTime);

        // Act
        (SpeakerState? state, _) = await speaker.SetLevelAsync(65, Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 65, Muted: false, Connected: true), state);
        Assert.Equal((false, 65), (this._sink.Muted, this._sink.Level));
        Assert.Equal("""{"muted_at":null,"level":65}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>A mute stays, with its time, when the agent restarts with a clock that is still behind, and ends at its time once the clock is right.</summary>
    [Fact]
    public async Task Look_ClockIsBehindAfterARestart_KeepsTheMuteAndItsTimeAsync()
    {
        // Arrange
        using (Speaker before = await this.StartWithDeviceAsync())
        {
            await before.MuteAsync(Token);
        }

        this._time.AdjustTime(s_noon.AddDays(-3));
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);
        (bool mutedBehind, string file) = (this._sink.Muted, await File.ReadAllTextAsync(this.StateFile, Token));
        this._time.AdjustTime(s_unmuteTime.AddTicks(-1));
        await speaker.LookAsync(Token);
        bool mutedBefore = this._sink.Muted;
        this._time.AdjustTime(s_unmuteTime);
        await speaker.LookAsync(Token);

        // Assert
        Assert.True(mutedBehind);
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", file);
        Assert.True(mutedBefore);
        Assert.False(this._sink.Muted);
    }

    /// <summary>
    /// The time of the unmute on both days of a clock change: one in the gap of spring comes later by the gap, and one that comes twice in
    /// autumn is the first of the two, also for a mute between them. The day is that of the time zone, not that of UTC.
    /// </summary>
    /// <param name="unmuteTime">The local time.</param>
    /// <param name="mutedAt">The time of the mute.</param>
    /// <param name="expected">The end of the mute.</param>
    [Theory]
    [InlineData("02:30", "2026-03-08T04:00:00Z", "2026-03-08T07:30:00Z")]
    [InlineData("02:30", "2026-03-08T07:10:00Z", "2026-03-08T07:30:00Z")]
    [InlineData("07:00", "2026-03-08T04:00:00Z", "2026-03-08T11:00:00Z")]
    [InlineData("01:30", "2026-11-01T04:00:00Z", "2026-11-01T05:30:00Z")]
    [InlineData("01:30", "2026-11-01T05:45:00Z", "2026-11-02T06:30:00Z")]
    [InlineData("07:00", "2026-11-01T03:00:00Z", "2026-11-01T12:00:00Z")]
    [InlineData("23:00", "2026-11-02T00:30:00Z", "2026-11-02T04:00:00Z")]
    public async Task Look_UnmuteTimeAtAClockChange_EndsTheMuteOnceAsync(string unmuteTime, string mutedAt, string expected)
    {
        // Arrange
        FakeTimeProvider time = new(At(mutedAt));
        this._values[TimeZoneKey] = NewYork;
        this._values[UnmuteTimeKey] = unmuteTime;
        using Speaker speaker = AudioOutputTestHost.CreateSpeaker(this._values, this._sink, time, this._logs);
        await speaker.MuteAsync(Token);
        time.SetUtcNow(At(expected).AddTicks(-1));
        await speaker.LookAsync(Token);
        bool mutedBefore = this._sink.Muted;
        time.SetUtcNow(At(expected));

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.True(mutedBefore);
        Assert.False(this._sink.Muted);
    }

    /// <summary>What somebody else changes at the sink stays as it is and shows in the state; the file stays too.</summary>
    [Fact]
    public async Task Look_SomebodyElseChangedTheSink_ShowsItAndChangesNothingAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        await speaker.SetLevelAsync(65, Token);
        string file = File.ReadAllText(this.StateFile);
        int changes = this._sink.Changes.Count;
        (this._sink.Muted, this._sink.Level) = (false, 80);

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 80, Muted: false, Connected: true), speaker.State);
        Assert.Equal(changes, this._sink.Changes.Count);
        Assert.Equal(file, File.ReadAllText(this.StateFile));
    }

    /// <summary>A mute that somebody else has undone is set again by the next call and keeps its first time.</summary>
    [Fact]
    public async Task Mute_UndoneBySomebodyElse_MutesAgainWithTheFirstTimeAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._sink.Muted = false;
        this._time.Advance(TimeSpan.FromHours(2));

        // Act
        (SpeakerState? state, _) = await speaker.MuteAsync(Token);

        // Assert
        Assert.True(state!.Muted);
        Assert.True(this._sink.Muted);
        Assert.Equal(2, this._logs.Messages.Count(m => m == "Speaker change mute: done."));
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", File.ReadAllText(this.StateFile));
    }

    /// <summary>
    /// With a state file that cannot be used, or none, the sink stays as it is; a mute that is on counts from now, so the next time of the
    /// unmute still ends it. Only a file that is there gives an error line. A new file is written.
    /// </summary>
    /// <param name="text">The text of the file; null for no file.</param>
    /// <param name="errorLines">The number of error lines.</param>
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 1)]
    [InlineData("{\"muted_at\":", 1)]
    [InlineData("""{"level":40}""", 1)]
    [InlineData("""{"muted_at":null,"level":101}""", 1)]
    [InlineData("""{"muted_at":null,"level":-1}""", 1)]
    public async Task Look_NoUsableStateFile_KeepsTheSinkAndEndsItsMuteAtTheNextTimeAsync(string? text, int errorLines)
    {
        // Arrange
        if (text is not null)
        {
            await File.WriteAllTextAsync(this.StateFile, text, Token);
        }

        (this._sink.Muted, this._sink.Level) = (true, 55);
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);
        (SpeakerState first, int changes, string file) = (speaker.State, this._sink.Changes.Count, await File.ReadAllTextAsync(this.StateFile, Token));
        this._time.SetUtcNow(s_unmuteTime);
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 55, Muted: true, Connected: true), 0), (first, changes));
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", file);
        Assert.Equal(errorLines, this._logs.Messages.Count(m => m.StartsWith("The state file of the speaker cannot be used", StringComparison.Ordinal)));
        Assert.False(this._sink.Muted);
    }

    /// <summary>A state file that cannot be used is read once: the looks that wait for the device do not write its error line again.</summary>
    [Fact]
    public async Task Look_UnusableStateFileWithoutTheDevice_WritesOneErrorLineAsync()
    {
        // Arrange
        await File.WriteAllTextAsync(this.StateFile, "{", Token);
        this._sink.DefaultName = null;
        using Speaker speaker = this.Start();

        // Act
        await speaker.LookAsync(Token);
        await speaker.LookAsync(Token);

        // Assert
        Assert.Single(this._logs.Messages);
    }

    /// <summary>A file that cannot be written gives one error line; the change of the sink and its reply stay, and the mute still ends in time.</summary>
    [Fact]
    public async Task Mute_FileCannotBeWritten_StillMutesAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        Directory.CreateDirectory(this.StateFile + ".tmp");

        // Act
        (SpeakerState? state, string? error) = await speaker.MuteAsync(Token);
        this._time.SetUtcNow(s_unmuteTime);
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal((new SpeakerState(Level: 40, Muted: true, Connected: true), null), (state, error));
        Assert.False(this._sink.Muted);
        Assert.Equal(1, this.WriteFailures());
    }

    /// <summary>
    /// A file that could not be written is written at a later look, with or without the device, and gets the last values: a restart would else
    /// bring back what they replaced. All failures until then give one error line.
    /// </summary>
    /// <param name="defaultSink">The node name of the default sink at the later look; null for none.</param>
    [Theory]
    [InlineData(AudioOutputTestHost.SinkName)]
    [InlineData(null)]
    public async Task Look_FileCouldNotBeWritten_WritesItLaterAsync(string? defaultSink)
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        Directory.CreateDirectory(this.StateFile + ".tmp");
        await speaker.UnmuteAsync(Token);
        await speaker.SetLevelAsync(65, Token);
        await speaker.LookAsync(Token);
        string behind = await File.ReadAllTextAsync(this.StateFile, Token);
        Directory.Delete(this.StateFile + ".tmp");
        this._sink.DefaultName = defaultSink;

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", behind);
        Assert.Equal("""{"muted_at":null,"level":65}""", File.ReadAllText(this.StateFile));
        Assert.Equal(1, this.WriteFailures());
    }

    /// <summary>A file that is written again stays as it is at the next looks, and a later failure has its own error line.</summary>
    [Fact]
    public async Task Look_FileWrittenAfterAFailure_LeavesTheFileAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        for (int failures = 1; failures <= 2; failures++)
        {
            Directory.CreateDirectory(this.StateFile + ".tmp");
            await CallAsync(speaker, failures == 1 ? "mute" : "unmute");
            Directory.Delete(this.StateFile + ".tmp");
            await speaker.LookAsync(Token);
            File.Delete(this.StateFile);

            // Act
            await speaker.LookAsync(Token);

            // Assert
            Assert.False(File.Exists(this.StateFile));
            Assert.Equal(failures, this.WriteFailures());
        }
    }

    /// <summary>A device that comes back but refuses the commands is tried at each look, with one error line for all of them.</summary>
    [Fact]
    public async Task Look_ReturnedDeviceRefusesTheCommand_IsTriedAgainAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        await speaker.MuteAsync(Token);
        this._sink.DefaultName = null;
        await speaker.LookAsync(Token);
        (this._sink.DefaultName, this._sink.Muted, this._sink.ChangeExitCode) = (AudioOutputTestHost.SinkName, false, 3);
        await speaker.LookAsync(Token);
        await speaker.LookAsync(Token);
        SpeakerState refused = speaker.State;
        this._sink.ChangeExitCode = 0;

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), refused);
        Assert.Equal(new SpeakerState(Level: 40, Muted: true, Connected: true), speaker.State);
        Assert.Equal(["set-mute 47 1", "set-mute 47 1", "set-mute 47 1", "set-mute 47 1"], this._sink.Changes);
        Assert.Single(this._logs.Messages, m => m.Contains(CommandFailed, StringComparison.Ordinal));
    }

    /// <summary>An unmute that fails at its time is tried at each look, with one error line for all of them; a later failure has its own line.</summary>
    [Fact]
    public async Task Look_UnmuteFailsAtItsTime_IsTriedAgainAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        for (int day = 0; day < 2; day++)
        {
            await speaker.MuteAsync(Token);
            this._time.SetUtcNow(s_unmuteTime.AddDays(day));
            this._sink.ChangeExitCode = 3;
            await speaker.LookAsync(Token);
            await speaker.LookAsync(Token);
            Assert.True(this._sink.Muted);
            this._sink.ChangeExitCode = 0;

            // Act
            await speaker.LookAsync(Token);

            // Assert
            Assert.False(this._sink.Muted);
            Assert.Equal(day + 1, this._logs.Messages.Count(m => m == "Speaker change unmute_time: command_failed."));
        }
    }

    /// <summary>A look whose command hangs ends at the time limit of a call; the device is not connected until a command answers again.</summary>
    [Fact]
    public async Task Look_CommandHangs_EndsAtTheTimeLimitAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_noon);
        using Speaker speaker = AudioOutputTestHost.CreateSpeaker(this._values, this._sink, time, this._logs);
        await speaker.LookAsync(Token);
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, Token);
        TaskCompletionSource never = new();
        this._sink.Before = _ => never.Task;

        // Act
        Task look = speaker.LookAsync(Token);
        await time.AdvanceTimerAsync(AudioOutputTestHost.CallTimeout);
        await look.ConfigureAwait(true);
        SpeakerState hung = speaker.State;
        this._sink.Before = _ => Task.CompletedTask;
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: false), hung);
        Assert.True(speaker.State.Connected);
    }

    /// <summary>A mute that takes effect after its time limit has an error reply, so the next look takes it back: it would else have no end.</summary>
    [Fact]
    public async Task Look_MuteTookEffectAfterItsLimit_TakesItBackAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(s_noon);
        using Speaker speaker = AudioOutputTestHost.CreateSpeaker(this._values, this._sink, time, this._logs);
        await speaker.LookAsync(Token);
        await time.WaitForTimerAsync(AudioOutputTestHost.CallTimeout, Token);
        TaskCompletionSource never = new();
        this._sink.Before = command => command == "set-mute 47 1" ? never.Task : Task.CompletedTask;
        Task<(SpeakerState? State, string? Error)> call = speaker.MuteAsync(Token);
        await time.AdvanceTimerAsync(AudioOutputTestHost.CallTimeout);
        (SpeakerState? state, string? error) = await call.ConfigureAwait(true);
        SpeakerState failed = speaker.State;
        this._sink.Muted = true;

        // Act
        await speaker.LookAsync(Token);

        // Assert
        Assert.Equal((null, CommandFailed), (state, error));
        Assert.Equal(new SpeakerState(Level: 40, Muted: false, Connected: true), failed);
        Assert.False(this._sink.Muted);
        Assert.Equal(failed, speaker.State);
    }

    /// <summary>A caller that goes away while the sink changes does not part the sink from the file: the call runs to its end.</summary>
    [Fact]
    public async Task Mute_CallerGoesAwayDuringTheCommand_StillSavesAsync()
    {
        // Arrange
        using Speaker speaker = await this.StartWithDeviceAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._sink.Before = command => command.StartsWith("set-mute", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        using CancellationTokenSource caller = new();
        Task<(SpeakerState? State, string? Error)> call = speaker.MuteAsync(caller.Token);
        await Eventually.HoldsAsync(() => this._sink.Changes.Count == 1);

        // Act
        await caller.CancelAsync();
        release.SetResult();
        (SpeakerState? state, string? error) = await call.ConfigureAwait(true);

        // Assert
        Assert.Equal((new SpeakerState(Level: 40, Muted: true, Connected: true), null), (state, error));
        Assert.Equal("""{"muted_at":"2026-12-30T12:00:00+00:00","level":null}""", File.ReadAllText(this.StateFile));
    }

    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static Task<(SpeakerState? State, string? Error)> CallAsync(Speaker speaker, string call) => call switch
    {
        "mute" => speaker.MuteAsync(Token),
        "unmute" => speaker.UnmuteAsync(Token),
        _ => speaker.SetLevelAsync(65, Token),
    };

    private int WriteFailures() => this._logs.Messages.Count(m => m.StartsWith("The state file of the speaker could not be written", StringComparison.Ordinal));

    private Speaker Start() => AudioOutputTestHost.CreateSpeaker(this._values, this._sink, this._time, this._logs);

    /// <summary>Starts a speaker that has found its device.</summary>
    private async Task<Speaker> StartWithDeviceAsync()
    {
        Speaker speaker = this.Start();
        await speaker.LookAsync(Token).ConfigureAwait(false);
        return speaker;
    }
}
