// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.AudioOutput.Host;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;

namespace LabRadio.Tests.Support;

/// <summary>The audio output agent under test over a scripted sink, its valid test configuration, and its start-up and its speaker built from that configuration.</summary>
internal sealed class AudioOutputTestHost : IDisposable
{
    /// <summary>The token of the agent in the test configuration.</summary>
    public const string AgentToken = "unit-test-audio-output-token-0123456789-abcdef";

    /// <summary>The sink of the radio in the test configuration.</summary>
    public const string SinkName = "test.speaker-sink:0";

    /// <summary>The limit of one call in the test configuration, a due time that no other timer of the agent has.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);

    private readonly WebApplication _app;

    private AudioOutputTestHost(WebApplication app, ListLoggerProvider logs)
    {
        this._app = app;
        this.Logs = logs;
    }

    /// <summary>Gets the log messages of the agent.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets the services of the agent.</summary>
    public IServiceProvider Services => this._app.Services;

    /// <summary>A complete, valid configuration of the agent.</summary>
    /// <param name="stateFolder">The state folder.</param>
    /// <returns>The configuration values.</returns>
    public static Dictionary<string, string?> ValidConfig(string stateFolder)
    {
        Dictionary<string, string?> shared = HostTestConfig.Valid(stateFolder);
        return new()
        {
            [AudioOutputSettings.TokenKey] = AgentToken,
            [AudioOutputSettings.PortKey] = "18084",
            [AudioOutputSettings.SinkKey] = SinkName,
            [AudioOutputSettings.TimeZoneKey] = "UTC",
            [AudioOutputSettings.UnmuteTimeKey] = "07:00",
            [AudioOutputSettings.CallTimeoutKey] = CallTimeout.ToString("c"),
            [AudioOutputSettings.StateFolderKey] = stateFolder,
            [HostSettings.OtlpEndpointKey] = shared[HostSettings.OtlpEndpointKey],
            [HostSettings.OtlpHeadersKey] = shared[HostSettings.OtlpHeadersKey],
        };
    }

    /// <summary>Starts the agent in a test server.</summary>
    /// <param name="stateFolder">The state folder.</param>
    /// <param name="sink">The sound system.</param>
    /// <param name="time">The clock, or null for the system clock.</param>
    /// <param name="configure">A change of the builder before it builds, or null.</param>
    /// <returns>The running agent.</returns>
    public static async Task<AudioOutputTestHost> StartAsync(string stateFolder, ScriptedSink sink, TimeProvider? time = null, Action<WebApplicationBuilder>? configure = null)
    {
        ListLoggerProvider logs = new();
        WebApplicationBuilder builder = CreateBuilder(ValidConfig(stateFolder), logs, sink);
        builder.Services.AddSingleton(time ?? TimeProvider.System);
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.MapAudioOutput();
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        return new AudioOutputTestHost(app, logs);
    }

    /// <summary>
    /// Runs the agent through <see cref="StartupExit"/>; an agent that starts stops at once. The server is the real one, which reads the
    /// settings already when the host is built, and opens no socket.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <returns>The exit code, the error log lines and the endpoints that the server binds.</returns>
    public static async Task<(int ExitCode, IReadOnlyCollection<string> Errors, IReadOnlyCollection<EndPoint> Bound)> RunStartupAsync(IDictionary<string, string?> values)
    {
        ListLoggerProvider errors = new(LogLevel.Error);
        RecordingListenerFactory listeners = new();
        WebApplicationBuilder builder = CreateBuilder(values, errors, new ScriptedSink(), useTestServer: false);
        builder.Services.AddSingleton<IConnectionListenerFactory>(listeners);
        WebApplication app = builder.Build();
        int exitCode = await StartupExit.RunAsync(app, () =>
        {
            app.MapAudioOutput();
            app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication);
        }).ConfigureAwait(false);
        return (exitCode, errors.Messages, listeners.Bound);
    }

    /// <summary>Builds the speaker alone, as an agent that has just started; nothing looks at the sink unless the test does.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="sink">The sound system.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logs">The log messages.</param>
    /// <returns>The speaker.</returns>
    public static Speaker CreateSpeaker(IDictionary<string, string?> values, ScriptedSink sink, TimeProvider time, ListLoggerProvider logs)
    {
        AudioOutputSettings settings = new();
        Assert.Empty(settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
        IOptions<AudioOutputSettings> options = Options.Create(settings);
        LoggerFactory loggers = new([logs]);
        return new Speaker(new SinkCommands(sink, options), new SpeakerStore(options, loggers.CreateLogger<SpeakerStore>()), options, time, loggers.CreateLogger<Speaker>());
    }

    /// <summary>Creates a client of the agent.</summary>
    /// <param name="token">The bearer token of every request; null for none.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(string? token = AgentToken)
    {
        HttpClient client = this._app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, token);
        return client;
    }

    /// <summary>Creates a transport to the agent, for a client that is a part of the code under test.</summary>
    /// <returns>The transport.</returns>
    public HttpMessageHandler CreateHandler() => this._app.GetTestServer().CreateHandler();

    /// <summary>Stops the agent first, so its look at the sink no longer writes into the state folder, which the test then deletes.</summary>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        ((IDisposable)this._app).Dispose();
    }

    private static WebApplicationBuilder CreateBuilder(IDictionary<string, string?> values, ListLoggerProvider logs, ScriptedSink sink, bool useTestServer = true)
    {
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values, useTestServer);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.AddAudioOutput();

        // No test has a collector for the log lines: the refused export would hold the end of each host for seconds.
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(null, LogLevel.None);
        builder.Services.AddSingleton<IProcessRunner>(sink);
        return builder;
    }
}
