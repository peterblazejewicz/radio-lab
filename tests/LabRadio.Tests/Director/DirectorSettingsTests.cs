// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the director settings.</summary>
public sealed class DirectorSettingsTests : IDisposable
{
    private const string BindAddressKey = "LabRadio:BindAddress";
    private const string LeadInKey = "LabRadio:Playback:LeadIn";
    private const string MarginKey = "LabRadio:Playback:Margin";
    private const string SinkKey = "LabRadio:Playback:Sink";
    private const string SinkControlTimeoutKey = "LabRadio:Playback:SinkControlTimeout";
    private const string SpeechBaseUrlKey = "LabRadio:Speech:BaseUrl";
    private const string CallBudgetKey = "LabRadio:Speech:CallBudget";
    private const string CallTimeoutKey = "LabRadio:Speech:CallTimeout";
    private const string DownloadTimeoutKey = "LabRadio:Speech:DownloadTimeout";
    private const string SegmentLimitKey = "LabRadio:Speech:SegmentLimit";
    private const int ConfigExitCode = 78;
    private const string RunningOrderBudgetKey = "LabRadio:Programme:RunningOrderBudget";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const string PairsBudgetKey = "LabRadio:Programme:PairsBudget";
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-director-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each required director key missing stops start up and is named.</summary>
    [Theory]
    [InlineData(SpeechBaseUrlKey)]
    [InlineData(CallTimeoutKey)]
    [InlineData(CallBudgetKey)]
    [InlineData(DownloadTimeoutKey)]
    [InlineData(LeadInKey)]
    [InlineData(MarginKey)]
    [InlineData(SinkKey)]
    [InlineData(SinkControlTimeoutKey)]
    public async Task Start_EachRequiredKeyMissing_StopsStartUpAndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(key);

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Each invalid value stops start up and only the key is named.</summary>
    [Theory]
    [InlineData(SpeechBaseUrlKey, "ftp://speech-host.example:1234/")]
    [InlineData(SpeechBaseUrlKey, "not-a-url-value")]
    [InlineData(CallTimeoutKey, "00:00:00")]
    [InlineData(CallTimeoutKey, "not-a-duration")]
    [InlineData(CallTimeoutKey, "00:00:30")]
    [InlineData(CallBudgetKey, "00:00:00")]
    [InlineData(CallBudgetKey, "00:05:01")]
    [InlineData(CallBudgetKey, "00:00:05")]
    [InlineData(DownloadTimeoutKey, "00:00:00")]
    [InlineData(DownloadTimeoutKey, "00:01:01")]
    [InlineData(DownloadTimeoutKey, "00:00:30")]
    [InlineData(LeadInKey, "00:00:03.1")]
    [InlineData(LeadInKey, "-00:00:01")]
    [InlineData(LeadInKey, "not-a-duration")]
    [InlineData(MarginKey, "00:00:00.999")]
    [InlineData(MarginKey, "00:00:30.001")]
    [InlineData(MarginKey, "-00:00:05")]
    [InlineData(MarginKey, "not-a-duration")]
    [InlineData(SinkControlTimeoutKey, "00:00:00.999")]
    [InlineData(SinkControlTimeoutKey, "00:00:30.001")]
    [InlineData(SinkKey, "")]
    [InlineData(SinkKey, "   ")]
    [InlineData(SinkKey, "speaker sink name")]
    [InlineData(SinkKey, "sink;touch-x")]
    [InlineData(SinkKey, "--target-sink")]
    public async Task Start_EachInvalidValue_StopsStartUpAndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key, ex.Message, StringComparison.Ordinal);
        if (value.Length > 8)
        {
            Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Each invalid duration names the expected format, as the speech host settings do. A single-digit hour is refused, although a
    /// lenient parser reads <c>0:00:01</c> as 1 s, a value in range for every key.
    /// </summary>
    [Theory]
    [InlineData(CallTimeoutKey, "not-a-duration")]
    [InlineData(CallBudgetKey, "not-a-duration")]
    [InlineData(DownloadTimeoutKey, "not-a-duration")]
    [InlineData(LeadInKey, "not-a-duration")]
    [InlineData(MarginKey, "not-a-duration")]
    [InlineData(CallTimeoutKey, "0:00:01")]
    [InlineData(CallBudgetKey, "0:00:01")]
    [InlineData(DownloadTimeoutKey, "0:00:01")]
    [InlineData(LeadInKey, "0:00:01")]
    [InlineData(MarginKey, "0:00:01")]
    public async Task Start_EachInvalidDuration_NamesFormatAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(key + " is missing or not a duration ([d.]hh:mm:ss[.fff])", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Settings that were not read from configuration hold no endpoint (no literal default).</summary>
    [Fact]
    public void SpeechBaseUrl_UnreadSettings_HoldsNoEndpoint()
    {
        // Arrange & Act
        DirectorSettings settings = new();

        // Assert
        Assert.Null(settings.SpeechBaseUrl);
    }

    /// <summary>The limits themselves are accepted and read.</summary>
    [Fact]
    public async Task Start_LimitValues_AreAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[CallTimeoutKey] = "00:04:59";
        values[CallBudgetKey] = "00:05:00";
        values[RunningOrderBudgetKey] = "00:05:01";
        values[PairsBudgetKey] = "00:05:01";
        values[PreparationLeadKey] = "00:21:00";
        values[DownloadTimeoutKey] = "00:01:00";
        values[LeadInKey] = "00:00:03";
        values[MarginKey] = "00:00:30";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(299), settings.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(300), settings.CallBudget);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.DownloadTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.LeadIn);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.Margin);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>The bounds of the sink-control timeout are accepted and read.</summary>
    /// <param name="value">The configured value.</param>
    /// <param name="seconds">The expected timeout in seconds.</param>
    [Theory]
    [InlineData("00:00:01", 1)]
    [InlineData("00:00:30", 30)]
    public async Task Start_SinkControlTimeoutBounds_AreAcceptedAndReadAsync(string value, int seconds)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SinkControlTimeoutKey] = value;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(seconds), settings.SinkControlTimeout);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A sink name longer than 256 characters is invalid and only the key is named.</summary>
    [Fact]
    public async Task Start_SinkNameLongerThanLimit_StopsStartUpAndNamesOnlyKeyAsync()
    {
        // Arrange
        string value = new('a', 257);
        Dictionary<string, string?> values = this.Valid();
        values[SinkKey] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(SinkKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A sink name of exactly 256 characters is accepted and read.</summary>
    [Fact]
    public async Task Start_SinkNameAtLimit_IsAcceptedAndReadAsync()
    {
        // Arrange
        string value = new('a', 256);
        Dictionary<string, string?> values = this.Valid();
        values[SinkKey] = value;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(value, settings.Sink);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A node name of letters, digits and the allowed punctuation is accepted and read.</summary>
    [Theory]
    [InlineData("a")]
    [InlineData("speaker.sink_0-main:analog")]
    public async Task Start_ValidSinkName_IsAcceptedAndReadAsync(string name)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SinkKey] = name;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(name, settings.Sink);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A lead-in below 0.1 s, zero included, stops start-up and names the key: the readiness probe is never empty.</summary>
    [Theory]
    [InlineData("00:00:00")]
    [InlineData("00:00:00.099")]
    public async Task Start_LeadInBelowLowerBound_StopsStartUpAndNamesKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[LeadInKey] = value;

        // Act
        OptionsValidationException ex = await StartExpectingFailureAsync(values);

        // Assert
        Assert.Contains(LeadInKey, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A lead-in of 0.1 s, the lower bound, is accepted and read.</summary>
    [Fact]
    public async Task Start_LeadInAtLowerBound_IsAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[LeadInKey] = "00:00:00.1";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(100), settings.LeadIn);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>The lower limit of the playback margin, 1 s, is accepted and read.</summary>
    [Fact]
    public async Task Start_MarginOfOneSecond_IsAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[MarginKey] = "00:00:01";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), settings.Margin);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A missing segment limit stops start-up with exit 78 and one line that names the key.</summary>
    [Fact]
    public async Task Start_SegmentLimitMissing_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values.Remove(SegmentLimitKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(SegmentLimitKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A segment limit that is not a duration or is outside 1 s to 600 s stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Theory]
    [InlineData("not-a-duration")]
    [InlineData("00:00:00.999")]
    [InlineData("00:10:00.001")]
    public async Task Start_SegmentLimitInvalid_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SegmentLimitKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(SegmentLimitKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The bounds of the segment limit, 1 s and 600 s, are accepted and read.</summary>
    [Theory]
    [InlineData("00:00:01", 1)]
    [InlineData("00:10:00", 600)]
    public async Task Start_SegmentLimitAtBound_IsAcceptedAndReadAsync(string value, int seconds)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SegmentLimitKey] = value;
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(seconds), settings.SegmentLimit);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>
    /// Each refused bind-list entry stops start-up and names the key of the entry, never the value: a loopback, an unspecified or a
    /// multicast address (IPv4, IPv6, or IPv4 mapped to IPv6), an IPv4 address not in dotted form, a host name, a repeat, or a gap in
    /// the indices.
    /// </summary>
    /// <param name="first">Entry 0, or null for none.</param>
    /// <param name="second">Entry 1, or null for none.</param>
    /// <param name="third">Entry 2, or null for none.</param>
    /// <param name="namedKey">The key the failure names.</param>
    [Theory]
    [InlineData("127.0.0.1", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("::", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("224.0.0.1", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("radio.example", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("239.255.255.255", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("ff02::1", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("::ffff:127.0.0.1", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("::ffff:0.0.0.0", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("::ffff:224.0.0.1", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("3221225994", null, null, "LabRadio:Director:BindAddresses:0")]
    [InlineData("192.0.2.10", "192.0.2.10", null, "LabRadio:Director:BindAddresses:1")]
    [InlineData("192.0.2.10", null, "192.0.2.11", "LabRadio:Director:BindAddresses:1")]
    public async Task Start_EachRefusedBindEntry_StopsStartUpAndNamesEntryKeyAsync(string? first, string? second, string? third, string namedKey)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        string?[] entries = [first, second, third];
        for (int index = 0; index < entries.Length; index++)
        {
            if (entries[index] is not null)
            {
                values["LabRadio:Director:BindAddresses:" + index] = entries[index];
            }
        }

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(namedKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(first!, line, StringComparison.Ordinal);
    }

    /// <summary>An IPv4 address and the same address mapped to IPv6 are one repeated entry.</summary>
    [Fact]
    public async Task Start_BindAddressRepeatedAsIPv4MappedIPv6_IsRefusedAsARepeatAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Director:BindAddresses:0"] = "192.0.2.10";
        values["LabRadio:Director:BindAddresses:1"] = "::ffff:192.0.2.10";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains("LabRadio:Director:BindAddresses:1 repeats an earlier entry of LabRadio:Director:BindAddresses.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bind list that is not a list of indices stops start-up and names the key, never the value: one value at the list key itself,
    /// or an entry whose key is not an index.
    /// </summary>
    /// <param name="key">The key that is set.</param>
    [Theory]
    [InlineData("LabRadio:Director:BindAddresses")]
    [InlineData("LabRadio:Director:BindAddresses:x")]
    [InlineData("LabRadio:Director:BindAddresses:00")]
    public async Task Start_BindListNotIndexed_StopsStartUpAndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = "192.0.2.10";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", line, StringComparison.Ordinal);
    }

    /// <summary>A speech host base URL with a path stops start-up with exit 78 and one line that names the key, never the value.</summary>
    [Fact]
    public async Task Start_SpeechBaseUrlWithAPath_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SpeechBaseUrlKey] = "http://speech-host.example:1234/radio";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(SpeechBaseUrlKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("speech-host.example", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A speech host base URL with a query, a fragment (also an empty one) or user information stops start-up with exit 78 and one
    /// line that names the key, never the value.
    /// </summary>
    /// <param name="value">The refused base URL.</param>
    [Theory]
    [InlineData("http://speech-host.example:1234/?q=1")]
    [InlineData("http://speech-host.example:1234/#f")]
    [InlineData("http://user:placeholder@speech-host:1234/")]
    [InlineData("http://speech-host.example:1234/?")]
    [InlineData("http://speech-host.example:1234/#")]
    public async Task Start_SpeechBaseUrlWithQueryFragmentOrUserInformation_Exits78AndNamesOnlyKeyAsync(string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[SpeechBaseUrlKey] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(SpeechBaseUrlKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("speech-host", line, StringComparison.Ordinal);
    }

    /// <summary>A documentation-range address is accepted and read as the one bind-list entry.</summary>
    [Fact]
    public async Task Start_OneBindAddress_IsAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Director:BindAddresses:0"] = "192.0.2.10";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal([IPAddress.Parse("192.0.2.10")], settings.BindAddresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>Different addresses that end in the same 32 bits are separate entries, read in order.</summary>
    [Fact]
    public async Task Start_BindAddressesWithTheSameLast32Bits_AreAcceptedAndReadAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values["LabRadio:Director:BindAddresses:0"] = "192.0.2.10";
        values["LabRadio:Director:BindAddresses:1"] = "2001:db8::c000:20a";
        values["LabRadio:Director:BindAddresses:2"] = "2001:db8:1::c000:20a";
        WebApplication app = Build(values);
        await app.StartAsync(TestContext.Current.CancellationToken);

        // Act
        DirectorSettings settings = app.Services.GetRequiredService<IOptions<DirectorSettings>>().Value;

        // Assert
        Assert.Equal(
            [IPAddress.Parse("192.0.2.10"), IPAddress.Parse("2001:db8::c000:20a"), IPAddress.Parse("2001:db8:1::c000:20a")],
            settings.BindAddresses);
        await app.StopAsync(TestContext.Current.CancellationToken);
        await app.DisposeAsync();
    }

    /// <summary>A non-loopback bind address stops the real host builder before it serves.</summary>
    [Fact]
    public async Task Start_NonLoopbackBindAddress_StopsRealHostBuilderBeforeItServesAsync()
    {
        // Arrange
        int port = FakeSpeechServer.ClosedPortUrl().Port;
        Dictionary<string, string?> values = this.Valid(port);
        values[BindAddressKey] = "192.0.2.10";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer: false);
        builder.AddDirector();

        // Act
        OptionsValidationException ex = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            using WebApplication app = builder.Build();
            app.MapDirector();
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(true);

        // Assert
        Assert.Contains(BindAddressKey, ex.Message, StringComparison.Ordinal);
        using TcpClient probe = new();
        await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken).AsTask());
    }

    private static WebApplication Build(IDictionary<string, string?> values)
    {
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.AddDirector();
        builder.Services.AddDirectorTestServices();
        WebApplication app = builder.Build();
        app.MapDirector();
        return app;
    }

    private static async Task<OptionsValidationException> StartExpectingFailureAsync(IDictionary<string, string?> values) =>
        await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            using WebApplication app = Build(values);
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

    private Dictionary<string, string?> Valid(int port = 18080)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        values["LabRadio:Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }
}
