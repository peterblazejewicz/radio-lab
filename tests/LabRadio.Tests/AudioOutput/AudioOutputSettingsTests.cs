// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.AudioOutput;

/// <summary>Tests for the settings of the audio output agent and the addresses that it listens on.</summary>
public sealed class AudioOutputSettingsTests : IDisposable
{
    private const string TokenKey = "LabRadio:AudioOutput:Token";
    private const string PortKey = "LabRadio:AudioOutput:Port";
    private const string FirstBindAddressKey = "LabRadio:AudioOutput:BindAddresses:0";
    private const string SinkKey = "LabRadio:AudioOutput:Sink";
    private const string TimeZoneKey = "LabRadio:AudioOutput:TimeZone";
    private const string UnmuteTimeKey = "LabRadio:AudioOutput:UnmuteTime";
    private const string CallTimeoutKey = "LabRadio:AudioOutput:CallTimeout";
    private const string StateFolderKey = "LabRadio:AudioOutput:StateFolder";
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string KestrelUrlKey = "Kestrel:Endpoints:Http:Url";
    private const string TooShortToken = "thirty-one-characters-long-tok-";
    private const int ConfigExitCode = 78;

    private readonly string _folder = Directory.CreateTempSubdirectory("labradio-speaker-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._folder, recursive: true);

    /// <summary>The smallest and the largest valid values start the agent.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [InlineData(TokenKey, TooShortToken + "x")]
    [InlineData(PortKey, "1024")]
    [InlineData(PortKey, "65535")]
    [InlineData(FirstBindAddressKey, "192.0.2.10")]
    [InlineData(TimeZoneKey, "Asia/Tokyo")]
    [InlineData(UnmuteTimeKey, "00:00")]
    [InlineData(UnmuteTimeKey, "23:59")]
    [InlineData(CallTimeoutKey, "00:00:01")]
    [InlineData(CallTimeoutKey, "00:00:09")]
    public async Task Start_ValidValue_Exits0Async(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = AudioOutputTestHost.ValidConfig(this._folder);
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors, _) = await AudioOutputTestHost.RunStartupAsync(values);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(0, exitCode);
        Assert.Equal(31, TooShortToken.Length);
    }

    /// <summary>Each required key missing stops start-up with exit 78 and one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(TokenKey)]
    [InlineData(PortKey)]
    [InlineData(SinkKey)]
    [InlineData(TimeZoneKey)]
    [InlineData(UnmuteTimeKey)]
    [InlineData(CallTimeoutKey)]
    [InlineData(StateFolderKey)]
    [InlineData(OtlpEndpointKey)]
    [InlineData(OtlpHeadersKey)]
    public async Task Start_EachKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = AudioOutputTestHost.ValidConfig(this._folder);
        Assert.True(values.Remove(key));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors, _) = await AudioOutputTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.StartsWith($"Start-up check failed: {key} is missing", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(TokenKey, TooShortToken)]
    [InlineData(PortKey, "1023")]
    [InlineData(PortKey, "65536")]
    [InlineData(PortKey, "18084.5")]
    [InlineData(FirstBindAddressKey, "127.0.0.1")]
    [InlineData(FirstBindAddressKey, "speaker.example")]
    [InlineData(SinkKey, "-test-sink")]
    [InlineData(SinkKey, "test sink")]
    [InlineData(TimeZoneKey, "Tokyo Standard Time")]
    [InlineData(TimeZoneKey, "Nowhere/Town")]
    [InlineData(UnmuteTimeKey, "7:00")]
    [InlineData(UnmuteTimeKey, "24:00")]
    [InlineData(CallTimeoutKey, "00:00:00.999")]
    [InlineData(CallTimeoutKey, "00:00:09.001")]
    [InlineData(StateFolderKey, "relative-folder")]
    [InlineData(OtlpEndpointKey, "ftp://collector.example/")]
    [InlineData(OtlpHeadersKey, "x-other-header=value")]
    [InlineData(KestrelUrlKey, "http://speaker.example:18085")]
    public async Task Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = AudioOutputTestHost.ValidConfig(this._folder);
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors, _) = await AudioOutputTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.StartsWith("Start-up check failed: " + (key == KestrelUrlKey ? "Kestrel:Endpoints is set" : key), line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>A state folder that does not exist stops start-up and is not created.</summary>
    [Fact]
    public async Task Start_StateFolderNotThere_Exits78Async()
    {
        // Arrange
        string missing = Path.Combine(this._folder, "missing");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors, _) = await AudioOutputTestHost.RunStartupAsync(AudioOutputTestHost.ValidConfig(missing));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.StartsWith($"Start-up check failed: {StateFolderKey} is missing", Assert.Single(errors), StringComparison.Ordinal);
        Assert.False(Directory.Exists(missing));
    }

    /// <summary>A state folder in which the agent cannot write stops start-up.</summary>
    [Fact]
    public async Task Start_StateFolderNotWritable_Exits78Async()
    {
        // Arrange
        using DeniedAccess denied = DeniedAccess.To(this._folder, DeniedRight.CreateFiles);
        Assert.SkipWhen(DeniedAccess.CanCreateFileIn(this._folder), "This account writes despite the removed permission (root).");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors, _) = await AudioOutputTestHost.RunStartupAsync(AudioOutputTestHost.ValidConfig(this._folder));

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.StartsWith($"Start-up check failed: {StateFolderKey} is missing", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>With no list the agent binds loopback only; with a list it binds loopback and each listed address, all on its port.</summary>
    /// <param name="listed">The listed addresses.</param>
    /// <param name="expected">The endpoints that the server binds.</param>
    [Theory]
    [InlineData(new string[0], new[] { "127.0.0.1:18084" })]
    [InlineData(new[] { "192.0.2.10", "2001:db8::10" }, new[] { "127.0.0.1:18084", "192.0.2.10:18084", "[2001:db8::10]:18084" })]
    public async Task Start_BindList_ListensOnLoopbackAndTheListedAddressesOnlyAsync(string[] listed, string[] expected)
    {
        // Arrange
        Dictionary<string, string?> values = AudioOutputTestHost.ValidConfig(this._folder);
        for (int index = 0; index < listed.Length; index++)
        {
            values[$"LabRadio:AudioOutput:BindAddresses:{index}"] = listed[index];
        }

        // Act
        (int exitCode, _, IReadOnlyCollection<EndPoint> bound) = await AudioOutputTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(expected, bound.Select(endpoint => endpoint.ToString()));
    }
}
