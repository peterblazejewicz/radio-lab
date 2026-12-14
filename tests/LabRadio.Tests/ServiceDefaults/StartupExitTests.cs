// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for the start-up exit (contracts/configuration.md "Start-up exit").</summary>
public sealed class StartupExitTests : IDisposable
{
    private const string StackFrame = "   at ";
    private const string PortKey = "LabRadio:Port";
    private const string SpeechBaseUrlKey = "LabRadio:Speech:BaseUrl";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-startup-exit-").FullName;
    private readonly ListLoggerProvider _errors = new();

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>An invalid shared setting exits with 78 and one error line that names the key, not the value, and holds no stack.</summary>
    [Theory]
    [InlineData("LabRadio:ControlToken", "short-secret-value")]
    [InlineData(PortKey, "not-a-port-value")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "other-header=secret-value")]
    public async Task RunAsync_InvalidSetting_Returns78AndOneLineNamingKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[key] = value;
        WebApplication app = this.Build(values, builder => builder.AddLabRadioHostSettings());

        // Act
        int exitCode = await StartupExit.RunAsync(app, () => { });

        // Assert
        Assert.Equal(78, exitCode);
        string line = Assert.Single(this._errors.Messages);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(OptionsValidationException), line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
    }

    /// <summary>In the director, a missing shared key and a missing director key give one line that names both.</summary>
    [Fact]
    public async Task RunAsync_DirectorWithTwoKeysMissing_Returns78AndOneLineNamingBothAsync()
    {
        // Arrange
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, new Uri("http://127.0.0.1:18081/"));
        values.Remove(PortKey);
        values.Remove(SpeechBaseUrlKey);
        WebApplication app = this.Build(values, builder => builder.AddDirector());

        // Act
        int exitCode = await StartupExit.RunAsync(app, () => app.MapDirector());

        // Assert
        Assert.Equal(78, exitCode);
        string line = Assert.Single(this._errors.Messages);
        Assert.Contains(PortKey, line, StringComparison.Ordinal);
        Assert.Contains(SpeechBaseUrlKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
    }

    /// <summary>A failed start-up check (for example the asset check) exits with 78 and one line that names the file.</summary>
    [Fact]
    public async Task RunAsync_StartupCheckFails_Returns78AndOneLineNamingFileAsync()
    {
        // Arrange
        WebApplication app = this.Build(HostTestConfig.Valid(this._stateRoot), builder => builder.AddLabRadioHostSettings());

        // Act
        int exitCode = await StartupExit.RunAsync(app, () => throw new StartupCheckException("Asset check failed: model file voices.bin is missing."));

        // Assert
        Assert.Equal(78, exitCode);
        string line = Assert.Single(this._errors.Messages);
        Assert.Contains("voices.bin", line, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(StartupCheckException), line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
    }

    /// <summary>Any other exception is not caught and nothing is logged by the guard.</summary>
    [Fact]
    public async Task RunAsync_OtherException_IsNotCaughtAsync()
    {
        // Arrange
        WebApplication app = this.Build(HostTestConfig.Valid(this._stateRoot), builder => builder.AddLabRadioHostSettings());

        // Act
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StartupExit.RunAsync(app, () => throw new InvalidOperationException("not a start-up check")));

        // Assert
        Assert.Equal("not a start-up check", ex.Message);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>An aggregate that holds a start-up check failure and any other exception is not caught and nothing is logged.</summary>
    [Fact]
    public async Task RunAsync_AggregateWithOtherException_IsNotCaughtAsync()
    {
        // Arrange
        WebApplication app = this.Build(HostTestConfig.Valid(this._stateRoot), builder => builder.AddLabRadioHostSettings());
        AggregateException thrown = new(new StartupCheckException("x"), new InvalidOperationException("y"));

        // Act
        AggregateException ex = await Assert.ThrowsAsync<AggregateException>(() => StartupExit.RunAsync(app, () => throw thrown));

        // Assert
        Assert.Same(thrown, ex);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>With valid settings the host starts, runs until it is stopped and returns 0 (control case).</summary>
    [Fact]
    public async Task RunAsync_ValidSettings_RunsUntilStoppedAndReturnsZeroAsync()
    {
        // Arrange
        WebApplication app = this.Build(HostTestConfig.Valid(this._stateRoot), builder => builder.AddLabRadioHostSettings());

        // Act
        int exitCode = await StartupExit.RunAsync(app, () => app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Empty(this._errors.Messages);
    }

    /// <summary>Builds a host on a test server that logs only errors, to <see cref="_errors"/>.</summary>
    private WebApplication Build(IDictionary<string, string?> values, Action<WebApplicationBuilder> add)
    {
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(this._errors);
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        add(builder);
        return builder.Build();
    }
}
