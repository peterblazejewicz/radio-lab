// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// The writer clients of the director, with their production registration, wired to a fake writer server on a fake clock. The item budget
/// is 20 s, the call timeout 8 s, the retry delay 1 s, the health wait 60 s and the health poll interval 2 s unless a test changes them.
/// With the feed of Japanese headlines there is a second fake server, the writer host that only translates.
/// </summary>
internal sealed class WriterClientRig : IDisposable
{
    private readonly string _stateRoot;
    private readonly WebApplication _app;
    private readonly FakeWriterServer? _translator;

    private WriterClientRig(string stateRoot, WebApplication app, FakeWriterServer server, FakeWriterServer? translator, TrackingTimeProvider time, ListLoggerProvider logs)
    {
        this._stateRoot = stateRoot;
        this._app = app;
        this.Server = server;
        this._translator = translator;
        this.Time = time;
        this.Logs = logs;
        this.StartedAt = time.GetTimestamp();
    }

    /// <summary>Gets the fake writer server.</summary>
    public FakeWriterServer Server { get; }

    /// <summary>Gets the fake server that only translates, of a rig that was started with it.</summary>
    public FakeWriterServer Translator => this._translator ?? throw new InvalidOperationException("The rig was started without a translator.");

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets every log message, of the HTTP client too.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets the fake time since the start, on the monotonic clock.</summary>
    public TimeSpan Elapsed => this.Time.GetElapsedTime(this.StartedAt);

    /// <summary>Gets a new writer client.</summary>
    public WriterClient Client => this._app.Services.GetRequiredService<WriterClient>();

    /// <summary>Gets a new writer readiness check.</summary>
    public WriterReadiness Readiness => this._app.Services.GetRequiredService<WriterReadiness>();

    private long StartedAt { get; }

    /// <summary>Starts the server and builds the clients.</summary>
    /// <param name="change">Changes to the configuration values, for example another control token or base URL.</param>
    /// <param name="translator">Whether the feed list has the feed of Japanese headlines, with a writer host that only translates.</param>
    /// <returns>The rig.</returns>
    public static async Task<WriterClientRig> StartAsync(Action<Dictionary<string, string?>>? change = null, bool translator = false)
    {
        FakeWriterServer server = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-writer-client-").FullName;
        Dictionary<string, string?> values = HostTestConfig.Valid(stateRoot);
        values[WriterClientSettings.BaseUrlKey] = server.BaseUrl.ToString();
        values[WriterClientSettings.ItemBudgetKey] = "00:00:20";
        values[WriterClientSettings.CallTimeoutKey] = "00:00:08";
        values[WriterClientSettings.RetryDelayKey] = "00:00:01";
        values[WriterClientSettings.HealthWaitKey] = "00:01:00";
        values[WriterClientSettings.HealthPollIntervalKey] = "00:00:02";
        FakeWriterServer? translatorServer = null;
        if (translator)
        {
            translatorServer = await FakeWriterServer.StartTranslatorAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            DirectorTestHost.AddJapaneseFeed(values, 0);
            values[WriterClientSettings.TranslatorBaseUrlKey] = translatorServer.BaseUrl.ToString();
        }

        change?.Invoke(values);

        TrackingTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 6, 45, 0, TimeSpan.Zero));
        ListLoggerProvider logs = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.AddLabRadioHostSettings();
        builder.Services.AddOptions<WriterClientSettings>().Configure<IConfiguration>((settings, configuration) => Assert.Empty(settings.Populate(configuration)));
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton(PersonaCards.Load());
        builder.Services.AddSingleton<NewsroomStatus>();
        builder.Services.AddSingleton<CallLocks>();
        DirectorApp.AddWriterClients(builder.Services);
        return new WriterClientRig(stateRoot, builder.Build(), server, translatorServer, time, logs);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this.Server.Dispose();
        this._translator?.Dispose();
        this.Time.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }
}
