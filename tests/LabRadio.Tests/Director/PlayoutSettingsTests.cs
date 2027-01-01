// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the playout settings.</summary>
public sealed class PlayoutSettingsTests : IDisposable
{
    private const string ProbeIntervalKey = "LabRadio:Playback:ProbeInterval";
    private const string IdleGapLimitKey = "LabRadio:Playback:IdleGapLimit";
    private const string SpeechGainKey = "LabRadio:Playback:Gain:Speech";
    private const string TatoebaGainKey = "LabRadio:Playback:Gain:Tatoeba";
    private const string PodcastGainKey = "LabRadio:Playback:Gain:Podcast";
    private const int ConfigExitCode = 78;
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-playout-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each key missing stops start-up with exit 78 and one line that names it.</summary>
    [Theory]
    [InlineData(ProbeIntervalKey)]
    [InlineData(IdleGapLimitKey)]
    [InlineData(SpeechGainKey)]
    public async Task Start_EachKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>Each invalid or out-of-range value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Theory]
    [InlineData(ProbeIntervalKey, "00:00:00.5")]
    [InlineData(ProbeIntervalKey, "00:10:00.001")]
    [InlineData(ProbeIntervalKey, "not-a-duration")]
    [InlineData(IdleGapLimitKey, "-00:00:01")]
    [InlineData(IdleGapLimitKey, "00:01:00.001")]
    [InlineData(SpeechGainKey, "-40.5")]
    [InlineData(SpeechGainKey, "loud")]
    [InlineData(SpeechGainKey, "NaN")]
    public async Task Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>A positive speech gain stops start-up.</summary>
    [Theory]
    [InlineData("0.5")]
    [InlineData("6")]
    public async Task Start_PositiveSpeechGain_Exits78AndNamesKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SpeechGainKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(SpeechGainKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A missing Tatoeba gain stops start-up with exit 78 and one line that names the key.</summary>
    [Fact]
    public async Task Start_TatoebaGainMissing_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(TatoebaGainKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(TatoebaGainKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A positive Tatoeba gain, or one below -40 dB, stops start-up and names the key, never the value.</summary>
    [Theory]
    [InlineData("0.1")]
    [InlineData("-40.1")]
    public async Task Start_TatoebaGainOutOfRange_Exits78AndNamesKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[TatoebaGainKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TatoebaGainKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The Tatoeba gain limits 0 and -40 dB are accepted and read.</summary>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("-40", -40)]
    public async Task Start_TatoebaGainLimits_AreAcceptedAndReadAsync(string value, int expectedDb)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => v[TatoebaGainKey] = value).ConfigureAwait(true);

        // Act
        PlayoutSettings settings = host.Services.GetRequiredService<IOptions<PlayoutSettings>>().Value;

        // Assert
        Assert.Equal(expectedDb, settings.TatoebaGainDb);
    }

    /// <summary>A podcast gain below -40 dB stops start-up and names the key, never the value.</summary>
    [Fact]
    public async Task Start_PodcastGainBelowRange_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[PodcastGainKey] = "-40.1";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(PodcastGainKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("-40.1", line, StringComparison.Ordinal);
    }

    /// <summary>The podcast gain limits 0 and -40 dB are accepted and read.</summary>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("-40", -40)]
    public async Task Start_PodcastGainLimits_AreAcceptedAndReadAsync(string value, int expectedDb)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v => v[PodcastGainKey] = value).ConfigureAwait(true);

        // Act
        PlayoutSettings settings = host.Services.GetRequiredService<IOptions<PlayoutSettings>>().Value;

        // Assert
        Assert.Equal(expectedDb, settings.PodcastGainDb);
    }

    /// <summary>
    /// A story has the gain of the pair clips, whose loudness its recording has; only an episode has the gain of its show on top, and every
    /// other entry has that of speech.
    /// </summary>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="expectedDb">The gain with a show gain of -1 dB.</param>
    [Theory]
    [InlineData(EntryKind.Story, -7)]
    [InlineData(EntryKind.PairJapanese, -7)]
    [InlineData(EntryKind.Episode, -12)]
    [InlineData(EntryKind.Link, -3)]
    public async Task GainOf_EachKind_IsThatOfItsMaterialAsync(EntryKind kind, int expectedDb)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[SpeechGainKey] = "-3";
                v[TatoebaGainKey] = "-7";
                v[PodcastGainKey] = "-11";
            }).ConfigureAwait(true);

        // Act
        double gain = host.Services.GetRequiredService<IOptions<PlayoutSettings>>().Value.GainOf(kind, showGainDb: -1);

        // Assert
        Assert.Equal(expectedDb, gain);
    }

    /// <summary>The upper limits of the ranges are accepted and read.</summary>
    [Fact]
    public async Task Start_UpperLimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[ProbeIntervalKey] = "00:10:00";
                v[IdleGapLimitKey] = "00:01:00";
                v[SpeechGainKey] = "0";
            }).ConfigureAwait(true);

        // Act
        PlayoutSettings settings = host.Services.GetRequiredService<IOptions<PlayoutSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(10), settings.ProbeInterval);
        Assert.Equal(TimeSpan.FromMinutes(1), settings.IdleGapLimit);
        Assert.Equal(0, settings.SpeechGainDb);
    }

    /// <summary>The lower limits of the ranges are accepted and read.</summary>
    [Fact]
    public async Task Start_LowerLimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            s_speech,
            new FakeAudioPlayer(),
            adjust: v =>
            {
                v[ProbeIntervalKey] = "00:00:01";
                v[IdleGapLimitKey] = "00:00:00";
                v[SpeechGainKey] = "-40";
            }).ConfigureAwait(true);

        // Act
        PlayoutSettings settings = host.Services.GetRequiredService<IOptions<PlayoutSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), settings.ProbeInterval);
        Assert.Equal(TimeSpan.Zero, settings.IdleGapLimit);
        Assert.Equal(-40, settings.SpeechGainDb);
    }

    private Dictionary<string, string?> Valid() => DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
}
