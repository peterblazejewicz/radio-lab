// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playback;
using LabRadio.ServiceDefaults.Configuration;
using Microsoft.AspNetCore.TestHost;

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
        return values;
    }

    /// <summary>Builds a director host from a configuration and starts it.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="player">The fake process runner.</param>
    /// <param name="time">The clock; null keeps the system clock.</param>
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
        if (time is not null)
        {
            builder.Services.AddSingleton(time);
        }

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
    /// <param name="time">The clock.</param>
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

    /// <summary>Calls <c>POST /control/ident</c> with the control token.</summary>
    /// <param name="credential">The bearer token; null sends none.</param>
    /// <returns>The response.</returns>
    public async Task<HttpResponseMessage> PostIdentAsync(string? credential = HostTestConfig.ControlToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/control/ident");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        }

        return await this.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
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
