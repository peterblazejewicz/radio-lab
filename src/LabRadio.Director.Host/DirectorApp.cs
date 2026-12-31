// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.Display;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.LanPage;
using LabRadio.Director.Host.Mcp;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Startup;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Shared.Personas;
using LabRadio.Shared.Processes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;

namespace LabRadio.Director.Host;

/// <summary>Registers and maps the director host: settings, authentication, telemetry, start-up checks, storage, the speech client, preparation and playout.</summary>
internal static class DirectorApp
{
    /// <summary>The telemetry service name of the director host.</summary>
    internal const string ServiceName = "labradio.director";

    /// <summary>The name of the director host's activity source.</summary>
    internal const string ActivitySourceName = "labradio.director";

    /// <summary>The activity source of the MAF workflow runtime, the default of <c>WithOpenTelemetry</c>.</summary>
    private const string WorkflowsSourceName = "Microsoft.Agents.AI.Workflows";

    /// <summary>The log category of the ASP.NET Core request start and end lines.</summary>
    private const string HostingDiagnosticsCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    /// <summary>The log category of the ASP.NET Core lines before and after each route handler.</summary>
    private const string EndpointCategory = "Microsoft.AspNetCore.Routing.EndpointMiddleware";

    /// <summary>
    /// The start of the log categories of the ASP.NET Core results, which write a line for each reply, and of the reading of a JSON body,
    /// whose line for a refused body holds the text of the client.
    /// </summary>
    private const string HttpCategory = "Microsoft.AspNetCore.Http";

    /// <summary>The most display requests served at once: a state request, a touch, and as many again of a display that was just restarted.</summary>
    private const int MaxDisplayRequests = 4;

    /// <summary>The most newsroom streams open at once.</summary>
    private const int MaxNewsroomStreams = 8;

    /// <summary>The activity source of the director host.</summary>
    internal static readonly ActivitySource Source = new(ActivitySourceName);

    /// <summary>Registers every service of the director host.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <param name="isLinux">Whether the PipeWire player and the <c>timedatectl</c> probe are chosen; null reads the OS. A seam for tests.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddDirector(this WebApplicationBuilder builder, bool? isLinux = null)
    {
        builder.AddLabRadioHostSettings();
        builder.AddLabRadioTelemetry(ServiceName, ActivitySourceName, WorkflowsSourceName);

        // The request start and end lines hold the full URL with its query, where a client may have put a token.
        builder.Logging.AddFilter(HostingDiagnosticsCategory, LogLevel.Warning);

        // The display asks for the state several times a second, and these lines would come with each request.
        builder.Logging.AddFilter(EndpointCategory, LogLevel.Warning);
        builder.Logging.AddFilter(HttpCategory, LogLevel.Warning);
        IServiceCollection services = builder.Services;
        AddSettings<DirectorSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<ProgrammeSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<FeedSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<FeedListSettings>(services, (settings, configuration, time) => settings.Populate(configuration, time));
        AddSettings<TimetableSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<PodcastSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<ArchiveSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<WriterClientSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<PlayoutSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<LanPageSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<ReadOnlyTokenSettings>(services, (settings, configuration, _) => settings.Populate(configuration));
        AddSettings<McpSettings>(services, (settings, configuration, _) => settings.Populate(configuration));

        // Loopback is bound by the shared host settings; the director also listens on each listed address, on the same port.
        services.AddOptions<KestrelServerOptions>()
            .Configure<IOptions<DirectorSettings>, IOptions<HostSettings>>((kestrel, director, host) =>
                BindAddressList.Listen(kestrel, director.Value.BindAddresses, host.Value.Port));
        services.AddControlTokenAuthentication();
        services.AddLanPageAuthentication();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ReadOnlyTokenAuthentication>(ReadOnlyTokenAuthentication.SchemeName, _ => { });
        services.AddSingleton(sp =>
        {
            LanPageSettings settings = sp.GetRequiredService<IOptions<LanPageSettings>>().Value;
            return new SignInLimiter(settings.SignInAttempts, settings.SignInWindow, sp.GetRequiredService<TimeProvider>());
        });

        // One bound for the display routes together and one for the newsroom streams; no other route takes these policies.
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddConcurrencyLimiter(DisplayRoutes.LimiterPolicy, display =>
            {
                display.PermitLimit = MaxDisplayRequests;
                display.QueueLimit = 0;
            });
            limiter.AddConcurrencyLimiter(NewsroomRoutes.LimiterPolicy, newsroom =>
            {
                newsroom.PermitLimit = MaxNewsroomStreams;
                newsroom.QueueLimit = 0;
            });
        });

        // Stateless Streamable HTTP: no session is kept between requests; the transport's own timer runs on the injected clock.
        services.AddMcpServer()
            .WithHttpTransport(transport => transport.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<StationTools>(RecordJson.Options);
        services.AddOptions<HttpServerTransportOptions>().Configure<TimeProvider>((transport, time) => transport.TimeProvider = time);
        services.AddAGUIServer();

        // In the development environment a refused body would else be an exception with the text of the client, in the log and in the reply.
        services.Configure<RouteHandlerOptions>(routes => routes.ThrowOnBadRequest = false);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton(sp => new StateRootPaths(sp.GetRequiredService<IOptions<HostSettings>>().Value.StateRoot));
        bool linux = isLinux ?? OperatingSystem.IsLinux();

        // The first hosted service: its checks finish before any other hosted service starts, the clean-up second.
        if (linux)
        {
            services.AddSingleton<ITimeSyncProbe, TimedatectlTimeSyncProbe>();
        }
        else
        {
            services.AddSingleton<ITimeSyncProbe, UncheckedTimeSyncProbe>();
        }

        services.AddSingleton(_ => PersonaCards.Load());
        services.AddSingleton<NewsroomStatus>();
        services.AddSingleton(_ => GateData.Load());
        services.AddSingleton(_ => GateData.LoadWireCredits());
        services.AddHostedService<StartupChecks>();

        // Second: the clean-up of cut writes finishes before any hosted service that writes the state root starts.
        services.AddHostedService<TempFileCleanup>();
        AddFeedSource(services);

        // One instance for the clients and the downloader below and the writer client, which are built for each use.
        services.AddSingleton<CallLocks>();
        services.AddSingleton<SpeechFiles>();

        // The speech and download clients have no timeout of their own: each call takes its configured timeout on the time provider.
        services.AddHttpClient<SpeechClient>(SpeechClient.HttpClientName, (sp, http) =>
        {
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.Authorization = Bearer(sp);
        }).ConfigureNoRedirect();
        services.AddHttpClient(AudioDownloader.HttpClientName, (sp, http) =>
        {
            http.BaseAddress = sp.GetRequiredService<IOptions<DirectorSettings>>().Value.SpeechBaseUrl;
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.Authorization = Bearer(sp);
        }).ConfigureNoRedirect().AddTypedClient((http, sp) => new AudioDownloader(
            http,
            sp.GetRequiredService<SpeechFiles>(),
            sp.GetRequiredService<IOptions<DirectorSettings>>().Value.DownloadTimeout,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<CallLocks>(),
            sp.GetRequiredService<ILogger<AudioDownloader>>()));

        if (linux)
        {
            services.AddSingleton<IAudioPlayer>(sp =>
            {
                DirectorSettings settings = sp.GetRequiredService<IOptions<DirectorSettings>>().Value;
                return new PwPlayPlayer(
                    sp.GetRequiredService<IProcessRunner>(),
                    sp.GetRequiredService<StateRootPaths>().Audio,
                    settings.Sink,
                    margin: settings.Margin,
                    settings.SinkControlTimeout,
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<ILogger<PwPlayPlayer>>());
            });
        }
        else
        {
            services.AddSingleton<IAudioPlayer, NoAudioPlayer>();
        }

        services.AddSingleton<AsRunIndex>();
        services.AddSingleton<AsRunLog>();
        services.AddSingleton<MuteStore>();
        services.AddSingleton<MuteControl>();
        services.AddSingleton<GapFiller>();
        services.AddSingleton<SilenceRecorder>();
        services.AddSingleton<BlockPlayer>();
        services.AddSingleton<PlayoutService>();
        services.AddHostedService(sp => sp.GetRequiredService<PlayoutService>());

        // The one read of the pool that the display state and the first read at the start share.
        services.AddSingleton<Func<string, PairRecord?>>(sp => sp.GetRequiredService<PairPool>().Find);
        services.AddSingleton<DisplayStateBuilder>();
        services.AddHostedService<PairPoolWarmUp>();

        // The writer readiness check of the status is a typed HTTP client, which is built per use, so the status is too.
        services.AddSingleton<CurrentProgrammeResolver>();
        services.AddSingleton<FetchHealth>();
        services.AddSingleton<GateDropRates>();
        services.AddTransient<StationStatus>();

        AddPreparation(services);

        // After the preparation runner, whose start deletes checkpoints too.
        services.AddHostedService<StateCleanup>();
        return builder;
    }

    /// <summary>Adds the page headers, the routing, authentication, the bounds of the display routes and the newsroom streams, the control and MCP routes under the control token, the LAN page routes and the newsroom stream.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static WebApplication MapDirector(this WebApplication app)
    {
        app.UseLanPageHeaders();
        app.UseNewsroomRedaction();

        // Without this call the routing comes first, and its lines have the trace ids of the client.
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        // After the authorization, so a request without a valid credential takes no place.
        app.UseRateLimiter();
        app.MapDevelopmentTrigger();
        app.MapControlRoutes();
        app.MapDisplay();
        app.MapLanPage();
        app.MapNewsroom();

        // The default policy names the control-token scheme only, so no other sign-in authenticates an MCP request.
        app.MapMcp(StationTools.Route).RequireAuthorization();
        return app;
    }

    /// <summary>
    /// Registers the named feed client: a <see cref="SocketsHttpHandler"/> with gzip and no automatic redirect as the
    /// primary handler, and no timeout of its own (the etiquette provider applies <c>Feed:RequestTimeout</c> on the time provider).
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The client builder.</returns>
    internal static IHttpClientBuilder AddFeedClient(IServiceCollection services) =>
        services.AddHttpClient(FetchEtiquette.HttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.GZip, AllowAutoRedirect = false });

    /// <summary>
    /// Registers the named enclosure client: a <see cref="SocketsHttpHandler"/> that decompresses nothing and follows no redirect
    /// as the primary handler, and no timeout of its own (the podcast budget on the time provider bounds each download).
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The client builder.</returns>
    internal static IHttpClientBuilder AddEnclosureClient(IServiceCollection services) =>
        services.AddHttpClient(FetchEtiquette.EnclosureHttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, AllowAutoRedirect = false });

    /// <summary>
    /// Registers the writer client and the writer readiness check on one named client, which carries the control token and has no timeout
    /// of its own (each call takes its configured timeout on the time provider).
    /// </summary>
    /// <param name="services">The services.</param>
    internal static void AddWriterClients(IServiceCollection services) =>
        services.AddHttpClient(WriterClient.HttpClientName, (sp, http) =>
        {
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.Authorization = Bearer(sp);
        }).ConfigureNoRedirect().AddTypedClient<WriterClient>().AddTypedClient<WriterReadiness>();

    /// <summary>Gives a named client a primary handler that follows no redirect, so that a request reaches only the configured address.</summary>
    /// <param name="client">The client builder.</param>
    /// <returns>The client builder.</returns>
    internal static IHttpClientBuilder ConfigureNoRedirect(this IHttpClientBuilder client) =>
        client.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });

    /// <summary>
    /// Registers the feed source: its client, the enclosure client, the fetch state, the etiquette providers and the hosted service,
    /// after the start-up checks and the clean-up.
    /// </summary>
    private static void AddFeedSource(IServiceCollection services)
    {
        AddFeedClient(services);
        AddEnclosureClient(services);
        services.AddSingleton<FetchStateStore>();
        services.AddSingleton(sp => new FetchEtiquetteRegistry(
            sp.GetRequiredService<IOptions<FeedListSettings>>(),
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<FetchStateStore>(),
            sp.GetRequiredService<IOptions<FeedSettings>>(),
            sp.GetRequiredService<TimeProvider>(),
            Random.Shared,
            sp.GetRequiredService<NewsroomStatus>(),
            sp.GetRequiredService<ILogger<FetchEtiquette>>()));
        services.AddHostedService<FeedSourceService>();
    }

    /// <summary>
    /// Registers the writer clients, the gate result log, the stores, the episode archive, the enclosure download, the episode meter, the
    /// builder of the programme workflow, its runner, the programme clock, the timetable, what may go on air, what the blocks hold, the
    /// scheduler of the preparations, the fixed phrases and the stock of episodes.
    /// </summary>
    private static void AddPreparation(IServiceCollection services)
    {
        AddWriterClients(services);
        services.AddSingleton<GateResultLog>();
        services.AddSingleton<GateResultIndex>();
        services.AddSingleton<ItemStore>();
        services.AddSingleton<ItemFilter>();
        services.AddSingleton<JapaneseHeadlines>();
        services.AddSingleton<StoryChoice>();
        services.AddSingleton<EpisodeStore>();
        services.AddSingleton<EnclosureDownload>();
        services.AddSingleton<IEpisodeMeter, SndfileEpisodeMeter>();
        services.AddSingleton<PhraseIndex>();
        services.AddSingleton<StationPhrases>();
        services.AddSingleton<LastGoodBulletinStore>();
        services.AddSingleton<RunningOrderStore>();
        services.AddSingleton<EpisodeArchive>();
        services.AddSingleton<SegmentSummaryStore>();
        services.AddSingleton<PairPool>();
        services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(sp => resumed => ProgrammeWorkflow.Build(sp, resumed));
        services.AddSingleton<ProgrammeClock>();
        services.AddSingleton<Timetable>();
        services.AddSingleton<BroadcastControl>();
        services.AddSingleton<Reservations>();
        services.AddSingleton<PreparationCounter>();
        services.AddSingleton<CheckpointStore>();
        services.AddSingleton<SpeechReadiness>();
        services.AddSingleton<PreparationRunner>();

        // Whether the preparation of a block runs, for playout and the status.
        services.AddSingleton<Func<string, bool>>(sp => id => sp.GetRequiredService<PreparationRunner>().IsPreparing(id));

        // After playout, so the host stops them first: the scheduler, then the runner's wait for a development run.
        services.AddHostedService(sp => sp.GetRequiredService<PreparationRunner>());
        services.AddHostedService<PreparationScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<StationPhrases>());

        // After the runner and the scheduler: its downloads begin once they and the services before them have started.
        services.AddHostedService<EpisodeStock>();
    }

    private static AuthenticationHeaderValue Bearer(IServiceProvider services) =>
        new(ControlTokenAuthenticationHandler.BearerScheme, services.GetRequiredService<IOptions<HostSettings>>().Value.ControlToken);

    /// <summary>
    /// Binds a settings type through its <c>Populate</c> method and validates it on start (exit 78 through <c>StartupExit</c>);
    /// the clock is the registered time provider, for a check against today.
    /// </summary>
    private static void AddSettings<TSettings>(IServiceCollection services, Func<TSettings, IConfiguration, TimeProvider, List<string>> populate)
        where TSettings : class, new()
    {
        services.AddOptions<TSettings>()
            .Configure<IConfiguration, TimeProvider>((settings, configuration, time) => populate(settings, configuration, time))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<TSettings>>(sp => new SettingsValidator<TSettings>(
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<TimeProvider>(),
            populate));
    }

    private sealed class SettingsValidator<TSettings>(IConfiguration configuration, TimeProvider time, Func<TSettings, IConfiguration, TimeProvider, List<string>> populate) : IValidateOptions<TSettings>
        where TSettings : class, new()
    {
        public ValidateOptionsResult Validate(string? name, TSettings options)
        {
            List<string> failures = populate(new TSettings(), configuration, time);
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
