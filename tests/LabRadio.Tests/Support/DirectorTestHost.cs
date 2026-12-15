// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Tests.Fakes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>The director host in a test server, with a fake player and a configurable clock.</summary>
internal sealed class DirectorTestHost : IDisposable
{
    private readonly WebApplication _app;

    private DirectorTestHost(WebApplication app, HttpClient client, string stateRoot, ListLoggerProvider logs)
    {
        this._app = app;
        this.Client = client;
        this.StateRoot = stateRoot;
        this.Logs = logs;
    }

    /// <summary>Gets an HTTP client of the test server.</summary>
    public HttpClient Client { get; }

    /// <summary>Gets the state root folder (deleted on dispose).</summary>
    public string StateRoot { get; }

    /// <summary>Gets the log messages of the host.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this._app.Services;

    /// <summary>The placeholder node name of the speaker sink in the test configuration.</summary>
    public const string SinkName = "test.speaker-sink:0";

    /// <summary>A complete, valid configuration of the director host.</summary>
    /// <param name="stateRoot">The state root folder.</param>
    /// <param name="speechBaseUrl">The speech base URL.</param>
    /// <returns>The configuration values.</returns>
    public static Dictionary<string, string?> ValidConfig(string stateRoot, Uri speechBaseUrl)
    {
        Dictionary<string, string?> values = HostTestConfig.Valid(stateRoot);
        values[DirectorSettings.SpeechBaseUrlKey] = speechBaseUrl.ToString();
        values[DirectorSettings.CallTimeoutKey] = "00:00:05";
        values[DirectorSettings.CallBudgetKey] = "00:00:30";
        values[DirectorSettings.DownloadTimeoutKey] = "00:00:05";
        values[DirectorSettings.LeadInKey] = "00:00:00.7";
        values[DirectorSettings.MarginKey] = "00:00:05";
        values[DirectorSettings.SinkKey] = SinkName;
        values[ProgrammeSettings.TimeZoneKey] = "Etc/UTC";
        values[ProgrammeSettings.OnAirStartKey] = "06:00";
        values[ProgrammeSettings.OnAirEndKey] = "22:00";
        values[ProgrammeSettings.SlotTimeKey] = "07:00";
        values[ProgrammeSettings.PreparationLeadKey] = "00:15:00";
        values[ProgrammeSettings.NewsBudgetKey] = "00:10:00";
        values[ProgrammeSettings.RunningOrderBudgetKey] = "00:03:00";
        values[ProgrammeSettings.MinimumLengthKey] = "00:02:00";
        values[ProgrammeSettings.EntryGapKey] = "00:00:00.5";
        values[ProgrammeSettings.SyncWaitKey] = "00:05:00";
        values[ProgrammeSettings.SyncPollIntervalKey] = "00:00:05";
        values[FeedSettings.UrlKey] = "https://feed.example/rss";
        values[FeedSettings.RequestTimeoutKey] = "00:00:30";
        values[FeedSettings.RedirectLimitKey] = "5";
        values[FeedSettings.MaxBodyBytesKey] = "1048576";
        values[FeedSettings.MaxItemAgeKey] = "1.12:00:00";
        values[WriterSettings.ModeKey] = WriterSettings.LiveMode;
        values[WriterSettings.BaseUrlKey] = "http://127.0.0.1:18082/";
        values[WriterSettings.ApiKeyKey] = "unit-test-writer-api-key-0123456789";
        values[WriterSettings.ModelFileKey] = "test-model.gguf";
        values[WriterSettings.ItemBudgetKey] = "00:00:20";
        values[WriterSettings.CallTimeoutKey] = "00:00:08";
        values[WriterSettings.RetryDelayKey] = "00:00:01";
        values[WriterSettings.MaxOutputTokensKey] = "128";
        values[WriterSettings.HealthWaitKey] = "00:01:00";
        values[WriterSettings.HealthPollIntervalKey] = "00:00:02";
        values[PlayoutSettings.ProbeIntervalKey] = "00:00:30";
        values[PlayoutSettings.IdleGapLimitKey] = "00:00:02";
        values[PlayoutSettings.SpeechGainKey] = "0";
        return values;
    }

    /// <summary>
    /// Runs the director through <see cref="StartupExit"/> with only error logs collected; a host that starts stops at once.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="configure">More changes to the builder, for example a scripted clock-sync probe.</param>
    /// <returns>The exit code and the error log lines.</returns>
    public static async Task<(int ExitCode, IReadOnlyCollection<string> Errors)> RunStartupAsync(IDictionary<string, string?> values, Action<WebApplicationBuilder>? configure = null)
    {
        ListLoggerProvider errors = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(errors);
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.AddDirector(isLinux: true);
        builder.Services.AddSingleton<IProcessRunner>(new FakeAudioPlayer());
        builder.Services.AddDirectorTestServices();
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        int exitCode = await StartupExit.RunAsync(app, () =>
        {
            app.MapDirector();
            app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication);
        }).ConfigureAwait(false);
        return (exitCode, errors.Messages);
    }

    /// <summary>Builds a director host from a configuration and starts it.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="player">The fake process runner.</param>
    /// <param name="time">The clock; null gives a <see cref="FakeTimeProvider"/>, so a host test that needs the system clock passes it.</param>
    /// <param name="configure">More changes to the builder, for example more telemetry.</param>
    /// <param name="isLinux">The OS seam of the player choice; null chooses the PipeWire player, so the fake process runner is used on any OS.</param>
    /// <returns>The running host.</returns>
    public static async Task<DirectorTestHost> StartAsync(
        IDictionary<string, string?> values,
        IProcessRunner player,
        TimeProvider? time = null,
        Action<WebApplicationBuilder>? configure = null,
        bool? isLinux = null)
    {
        ListLoggerProvider logs = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.AddProvider(logs);
        builder.AddDirector(isLinux ?? true);
        builder.Services.AddSingleton(player);
        builder.Services.AddDirectorTestServices();
        builder.Services.AddSingleton(time ?? new FakeTimeProvider());

        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.MapDirector();
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        HttpClient client = app.GetTestClient();
        return new DirectorTestHost(app, client, values[HostSettings.StateRootKey]!, logs);
    }

    /// <summary>Starts a host with a fresh state root (owned by the caller through <see cref="StateRoot"/>).</summary>
    /// <param name="speechBaseUrl">The speech base URL.</param>
    /// <param name="player">The fake process runner.</param>
    /// <param name="time">The clock; null gives a <see cref="FakeTimeProvider"/>.</param>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="configure">More changes to the builder.</param>
    /// <param name="isLinux">The OS seam of the player choice; null chooses the PipeWire player, so the fake process runner is used on any OS.</param>
    /// <returns>The running host.</returns>
    public static Task<DirectorTestHost> StartAsync(
        Uri speechBaseUrl,
        IProcessRunner player,
        TimeProvider? time = null,
        Action<IDictionary<string, string?>>? adjust = null,
        Action<WebApplicationBuilder>? configure = null,
        bool? isLinux = null)
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-director-").FullName;
        Dictionary<string, string?> values = ValidConfig(stateRoot, speechBaseUrl);
        adjust?.Invoke(values);
        return StartAsync(values, player, time, configure, isLinux);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Client.Dispose();
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Directory.Delete(this.StateRoot, recursive: true);
    }
}
