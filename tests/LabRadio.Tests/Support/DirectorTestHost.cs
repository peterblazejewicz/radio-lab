// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Source;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Shared.Processes;
using LabRadio.Tests.Fakes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// The director host in a test server, with a fake player, a configurable clock and a remote address: the test server leaves
/// <c>HttpContext.Connection.RemoteIpAddress</c> null, so a startup filter sets it, loopback unless a test changes it. A test that needs a
/// real connection registers another server.
/// </summary>
internal sealed class DirectorTestHost : IDisposable
{
    private readonly WebApplication _app;
    private readonly RemoteAddressFilter _remote;
    private bool _stopped;

    private DirectorTestHost(WebApplication app, HttpClient client, string stateRoot, ListLoggerProvider logs, RemoteAddressFilter remote, NewsroomChanges newsroom)
    {
        this._app = app;
        this.Client = client;
        this.StateRoot = stateRoot;
        this.Logs = logs;
        this.Newsroom = newsroom;
        this._remote = remote;
    }

    /// <summary>Gets an HTTP client of the test server.</summary>
    public HttpClient Client { get; }

    /// <summary>Gets the state root folder (deleted on dispose).</summary>
    public string StateRoot { get; }

    /// <summary>Gets the log messages of the host.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets every change of the states of the personas since before the host started.</summary>
    public NewsroomChanges Newsroom { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this._app.Services;

    /// <summary>Gets or sets the remote address of every request; loopback by default, null for a request with none.</summary>
    public IPAddress? RemoteAddress
    {
        get => this._remote.Address;
        set => this._remote.Address = value;
    }

    /// <summary>The placeholder node name of the speaker sink in the test configuration.</summary>
    public const string SinkName = "test.speaker-sink:0";

    /// <summary>The LAN page sign-in token of the test configuration: 32 characters or more, unlike the control token.</summary>
    public const string LanPageToken = "unit-test-lan-page-token-0123456789-abcdef";

    /// <summary>The read-only token of the test configuration: 32 characters or more, unlike the other two tokens.</summary>
    public const string ReadOnlyToken = "unit-test-read-only-token-0123456789-abcdef";

    /// <summary>The feed id of entry 0 of the test feed list, the first news feed.</summary>
    public const string MainichiFeedId = "mainichi-en";

    /// <summary>The feed id of the feed of Japanese headlines that a test adds.</summary>
    public const string JapaneseFeedId = "mainichi-ja";

    /// <summary>The source name of entry 0 of the test feed list.</summary>
    public const string MainichiSourceName = "The Mainichi";

    /// <summary>The own credit of entry 0 of the test feed list.</summary>
    public const string MainichiOwnCredit = "Mainichi";

    /// <summary>The feed id of entry 1 of the test feed list, the runtime fallback news feed.</summary>
    public const string NipponFeedId = "nippon-en";

    /// <summary>The source name of entry 1 of the test feed list.</summary>
    public const string NipponSourceName = "nippon.com";

    /// <summary>
    /// The podcast feed, entry 2 of the test feed list. Its terms date is the start of the default fake clock, so it is not after today
    /// on any test clock.
    /// </summary>
    public static readonly FeedDefinition PodcastShow = new()
    {
        Id = EpisodeStoreSeed.FeedId,
        Url = new Uri("https://podcast.example/feed.xml"),
        SourceName = "Example Radio",
        Role = FeedRole.Podcast,
        Kind = ShowKind.Dated,
        Gain = 0,
        MaxItemAge = TimeSpan.FromHours(6),
        FetchLead = TimeSpan.FromMinutes(30),
        EnclosureHosts = ["media.example"],
        ShowTitle = EpisodeStoreSeed.Show,
        Publisher = "Example Publisher",
        Credit = EpisodeStoreSeed.Credit,
        PublisherLink = new Uri(EpisodeStoreSeed.PublisherLink),
        TermsCheckedOn = EpisodeStoreSeed.TermsCheckedOn,
    };

    /// <summary>
    /// The sink-control timeout of the test configuration: a due time that no other timer
    /// of the host has, so a test of timers takes the timeout timer of the start-up sink
    /// command by it.
    /// </summary>
    public static readonly TimeSpan SinkControlTimeout = TimeSpan.FromSeconds(7);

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
        values[DirectorSettings.SegmentLimitKey] = "00:01:00";
        values[DirectorSettings.LeadInKey] = "00:00:00.7";
        values[DirectorSettings.MarginKey] = "00:00:05";
        values[DirectorSettings.SinkKey] = SinkName;
        values[DirectorSettings.SinkControlTimeoutKey] = SinkControlTimeout.ToString("c", CultureInfo.InvariantCulture);
        values[ProgrammeSettings.TimeZoneKey] = "Etc/UTC";
        values[ProgrammeSettings.OnAirStartKey] = "06:00";
        values[ProgrammeSettings.OnAirEndKey] = "22:00";
        values[ProgrammeSettings.PreparationLeadKey] = "00:15:00";
        values[ProgrammeSettings.NewsBudgetKey] = "00:10:00";
        values[ProgrammeSettings.LastGoodBudgetKey] = "00:00:10";
        values[ProgrammeSettings.RunningOrderBudgetKey] = "00:03:00";
        values[ProgrammeSettings.PairsBudgetKey] = "00:01:00";
        values[ProgrammeSettings.PodcastBudgetKey] = "00:01:00";
        values[ProgrammeSettings.PairPauseKey] = "00:00:03";
        values[ProgrammeSettings.MinimumLengthKey] = "00:02:00";
        values[ProgrammeSettings.EntryGapKey] = "00:00:00.5";
        values[ProgrammeSettings.SyncWaitKey] = "00:05:00";
        values[ProgrammeSettings.SyncPollIntervalKey] = "00:00:05";
        values[FeedSettings.RequestTimeoutKey] = "00:00:30";
        values[FeedSettings.RedirectLimitKey] = "5";
        values[FeedSettings.MaxBodyBytesKey] = "1048576";
        values[FeedSettings.JoinWindowKey] = "14.00:00:00";
        AddFeedList(values);
        values[TimetableSettings.TimetableKey] = string.Empty;
        values[PodcastSettings.MaxEnclosureBytesKey] = "16777216";
        values[PodcastSettings.EnclosureRedirectLimitKey] = "3";
        values[PodcastSettings.FitAllowanceKey] = "00:03:00";
        values[PodcastSettings.MaxEpisodesPerShowKey] = "1000";
        values[ArchiveSettings.MaxBytesKey] = "10737418240";
        values[ArchiveSettings.StockHoursKey] = "24";
        values[ArchiveSettings.StockDownloadsPerDayKey] = "4";
        values[WriterClientSettings.BaseUrlKey] = "http://127.0.0.1:18082/";
        values[WriterClientSettings.ItemBudgetKey] = "00:00:20";
        values[WriterClientSettings.CallTimeoutKey] = "00:00:08";
        values[WriterClientSettings.RetryDelayKey] = "00:00:01";
        values[WriterClientSettings.HealthWaitKey] = "00:01:00";
        values[WriterClientSettings.HealthPollIntervalKey] = "00:00:02";
        values[PlayoutSettings.ProbeIntervalKey] = "00:00:30";
        values[PlayoutSettings.IdleGapLimitKey] = "00:00:02";
        values[PlayoutSettings.SpeechGainKey] = "0";
        values[PlayoutSettings.TatoebaGainKey] = "-9";
        values[PlayoutSettings.PodcastGainKey] = "-9";
        values[ReadOnlyTokenSettings.TokenKey] = ReadOnlyToken;
        values[LanPageSettings.TokenKey] = LanPageToken;
        values[LanPageSettings.CookieLifetimeKey] = "90.00:00:00";
        values[LanPageSettings.SignInAttemptsKey] = "5";
        values[LanPageSettings.SignInWindowKey] = "00:15:00";
        values[McpSettings.HistoryMaxPageSizeKey] = "100";
        return values;
    }

    /// <summary>
    /// Adds a valid feed list on <c>example</c> hosts: the first news feed with the wire drop, the second news feed with the enabled
    /// flag, and the podcast feed.
    /// </summary>
    private static void AddFeedList(Dictionary<string, string?> values)
    {
        values[FeedListSettings.Key(0, FeedListSettings.IdField)] = MainichiFeedId;
        values[FeedListSettings.Key(0, FeedListSettings.UrlField)] = "https://feed.example/rss";
        values[FeedListSettings.Key(0, FeedListSettings.SourceNameField)] = MainichiSourceName;
        values[FeedListSettings.Key(0, FeedListSettings.RoleField)] = FeedListSettings.NewsRole;
        values[FeedListSettings.Key(0, FeedListSettings.MaxItemAgeField)] = "1.12:00:00";
        values[FeedListSettings.Key(0, FeedListSettings.IntervalField)] = "03:00:00";
        values[FeedListSettings.Key(0, FeedListSettings.WireDropField)] = "true";
        values[FeedListSettings.Key(0, FeedListSettings.OwnCreditField)] = MainichiOwnCredit;
        values[FeedListSettings.Key(1, FeedListSettings.IdField)] = NipponFeedId;
        values[FeedListSettings.Key(1, FeedListSettings.UrlField)] = "https://news.example/rss";
        values[FeedListSettings.Key(1, FeedListSettings.SourceNameField)] = NipponSourceName;
        values[FeedListSettings.Key(1, FeedListSettings.RoleField)] = FeedListSettings.NewsRole;
        values[FeedListSettings.Key(1, FeedListSettings.MaxItemAgeField)] = "7.00:00:00";
        values[FeedListSettings.Key(1, FeedListSettings.IntervalField)] = "12:00:00";
        values[FeedListSettings.Key(1, FeedListSettings.WireDropField)] = "false";
        values[FeedListSettings.Key(1, FeedListSettings.EnabledField)] = "true";
        AddShow(values, 2, PodcastShow);
    }

    /// <summary>
    /// Makes the podcast feed of the test feed list a lasting show with the same id and hosts, for a test whose programme has news and an
    /// episode: a programme takes no episode of a dated show.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    public static void MakePodcastShowLasting(IDictionary<string, string?> values)
    {
        values[FeedListSettings.Key(2, FeedListSettings.KindField)] = FeedListSettings.LastingKind;
        values[FeedListSettings.Key(2, FeedListSettings.MaxItemAgeField)] = null;
    }

    /// <summary>
    /// A podcast feed that is not in the test feed list, on hosts of its own and with a source name, title, publisher, credit line and
    /// publisher link of its own; the other values are those of <see cref="PodcastShow"/>.
    /// </summary>
    /// <param name="id">The feed id, also a label of its host names.</param>
    /// <returns>The feed.</returns>
    public static FeedDefinition Show(string id) => PodcastShow with
    {
        Id = id,
        Url = new Uri("https://" + id + ".example/feed.xml"),
        SourceName = "Source of " + id,
        EnclosureHosts = ["media." + id + ".example"],
        ShowTitle = "Title of " + id,
        Publisher = "Publisher of " + id,
        Credit = "Credit line of " + id,
        PublisherLink = new Uri("https://publisher." + id + ".example/show"),
    };

    /// <summary>Writes a podcast feed as one entry of the feed list.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="index">The index of the entry; entries 0 to 2 are those of the test feed list.</param>
    /// <param name="show">The feed.</param>
    public static void AddShow(IDictionary<string, string?> values, int index, FeedDefinition show)
    {
        values[FeedListSettings.Key(index, FeedListSettings.IdField)] = show.Id;
        values[FeedListSettings.Key(index, FeedListSettings.UrlField)] = show.Url.ToString();
        values[FeedListSettings.Key(index, FeedListSettings.SourceNameField)] = show.SourceName;
        values[FeedListSettings.Key(index, FeedListSettings.RoleField)] = FeedListSettings.PodcastRole;
        values[FeedListSettings.Key(index, FeedListSettings.KindField)] = show.Kind == ShowKind.Lasting ? FeedListSettings.LastingKind : FeedListSettings.DatedKind;
        values[FeedListSettings.Key(index, FeedListSettings.GainField)] = show.Gain?.ToString(CultureInfo.InvariantCulture);
        values[FeedListSettings.Key(index, FeedListSettings.MaxItemAgeField)] = show.MaxItemAge?.ToString("c", CultureInfo.InvariantCulture);
        values[FeedListSettings.Key(index, FeedListSettings.FetchLeadField)] = show.FetchLead?.ToString("c", CultureInfo.InvariantCulture);
        for (int host = 0; host < show.EnclosureHosts.Count; host++)
        {
            values[FeedListSettings.EnclosureHostKey(index, host)] = show.EnclosureHosts[host];
        }

        values[FeedListSettings.Key(index, FeedListSettings.ShowTitleField)] = show.ShowTitle;
        values[FeedListSettings.Key(index, FeedListSettings.PublisherField)] = show.Publisher;
        values[FeedListSettings.Key(index, FeedListSettings.CreditField)] = show.Credit;
        values[FeedListSettings.Key(index, FeedListSettings.PublisherLinkField)] = show.PublisherLink?.ToString();
        values[FeedListSettings.Key(index, FeedListSettings.TermsCheckedOnField)] = show.TermsCheckedOn?.ToString("O", CultureInfo.InvariantCulture);
    }

    /// <summary>Writes a block as one entry of the timetable; the first one takes the place of the empty timetable of the test configuration.</summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="index">The index of the entry.</param>
    /// <param name="block">The block; the feed list needs its shows, as lasting ones.</param>
    public static void AddBlock(IDictionary<string, string?> values, int index, TimetableEntry block)
    {
        values.Remove(TimetableSettings.TimetableKey);
        values[TimetableSettings.Key(index, TimetableSettings.StartField)] = block.Start.ToString("HH:mm", CultureInfo.InvariantCulture);
        values[TimetableSettings.Key(index, TimetableSettings.NewsField)] = block.News.ToString();
        values[TimetableSettings.Key(index, TimetableSettings.PairsField)] = block.Pairs.ToString();
        values[TimetableSettings.Key(index, TimetableSettings.RepeatsField)] = block.Repeats?.ToString("HH:mm", CultureInfo.InvariantCulture);
        for (int show = 0; show < block.Shows.Count; show++)
        {
            values[TimetableSettings.ShowKey(index, show)] = block.Shows[show];
        }
    }

    /// <summary>
    /// Writes a timetable of three blocks with news and sentence pairs: at 06:00, at the given time, and at 14:00, which repeats the first one.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="second">The start of the second block.</param>
    /// <param name="firstShows">The shows of the first block; the feed list needs them, as lasting ones.</param>
    /// <param name="secondShows">The shows of the second block, likewise.</param>
    public static void AddRepeatDay(IDictionary<string, string?> values, TimeOnly second, IReadOnlyList<string> firstShows, IReadOnlyList<string> secondShows)
    {
        TimeOnly first = new(6, 0);
        AddBlock(values, 0, new TimetableEntry(first, News: true, Pairs: true, firstShows, Repeats: null));
        AddBlock(values, 1, new TimetableEntry(second, News: true, Pairs: true, secondShows, Repeats: null));
        AddBlock(values, 2, new TimetableEntry(new TimeOnly(14, 0), News: true, Pairs: true, [], Repeats: first));
    }

    /// <summary>
    /// Writes a timetable of one block with news, sentence pairs and the podcast feed of the test feed list, which becomes a lasting show:
    /// from 07:00, then also the start of the on-air hours, to their end.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    public static void AddDayBlock(IDictionary<string, string?> values)
    {
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        MakePodcastShowLasting(values);
        AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, [PodcastShow.Id], Repeats: null));
    }

    /// <summary>
    /// Writes the feed of Japanese headlines, on the host of the first news feed, as one entry of the feed list, and the address of the
    /// writer host that it needs: a closed loopback port.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="index">The index of the entry; entries 0 to 2 are those of the test feed list.</param>
    public static void AddJapaneseFeed(IDictionary<string, string?> values, int index)
    {
        values[WriterClientSettings.TranslatorBaseUrlKey] = "http://127.0.0.1:18084/";
        values[FeedListSettings.Key(index, FeedListSettings.IdField)] = JapaneseFeedId;
        values[FeedListSettings.Key(index, FeedListSettings.UrlField)] = "https://feed.example/japanese.rss";
        values[FeedListSettings.Key(index, FeedListSettings.SourceNameField)] = MainichiSourceName;
        values[FeedListSettings.Key(index, FeedListSettings.RoleField)] = FeedListSettings.NewsJapaneseRole;
        values[FeedListSettings.Key(index, FeedListSettings.MaxItemAgeField)] = "1.00:00:00";
        values[FeedListSettings.Key(index, FeedListSettings.IntervalField)] = "04:00:00";
    }

    /// <summary>
    /// Sets the URL of feed list entry 0 and removes every other entry, so a host that runs the source service fetches only that
    /// feed.
    /// </summary>
    /// <param name="values">The configuration values.</param>
    /// <param name="url">The feed URL of entry 0.</param>
    public static void ServeOnlyFirstFeed(IDictionary<string, string?> values, Uri url)
    {
        const string Entries = FeedListSettings.FeedsKey + ":";
        string first = FeedListSettings.EntryKey(0) + ":";
        foreach (string key in values.Keys.Where(k => k.StartsWith(Entries, StringComparison.Ordinal) && !k.StartsWith(first, StringComparison.Ordinal)).ToList())
        {
            values.Remove(key);
        }

        values[FeedListSettings.Key(0, FeedListSettings.UrlField)] = url.ToString();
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
        RemoteAddressFilter remote = new();
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.Logging.AddProvider(logs);
        builder.AddDirector(isLinux ?? true);
        builder.Services.AddSingleton(player);
        builder.Services.AddDirectorTestServices();
        builder.Services.AddSingleton(time ?? new FakeTimeProvider());
        builder.Services.AddSingleton<IStartupFilter>(remote);

        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.MapDirector();
        NewsroomChanges newsroom = new(app.Services.GetRequiredService<NewsroomStatus>());
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        HttpClient client = app.Services.GetRequiredService<IServer>() is TestServer
            ? app.GetTestClient()
            : new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)), Timeout = Timeout.InfiniteTimeSpan };
        return new DirectorTestHost(app, client, values[HostSettings.StateRootKey]!, logs, remote, newsroom);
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

    /// <summary>Sends a POST with an empty body, with the control token unless another credential or none is given.</summary>
    /// <param name="path">The route.</param>
    /// <param name="credential">The bearer credential, or null for no <c>Authorization</c> header.</param>
    /// <returns>The response.</returns>
    public async Task<HttpResponseMessage> PostAsync(string path, string? credential = HostTestConfig.ControlToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path);
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, credential);
        }

        return await this.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a POST with the control token for a caller that goes away before the reply, and waits until the host has ended the request.</summary>
    /// <param name="path">The route.</param>
    /// <returns>A task that completes when the host has ended the request.</returns>
    public async Task PostAndLeaveAsync(string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, HostTestConfig.ControlToken);
        using CancellationTokenSource caller = new();
        Task call = this.Client.SendAsync(request, caller.Token);
        await caller.CancelAsync().ConfigureAwait(false);

        // The test server ends the call only when its request pipeline has ended, also after the caller has gone.
        await call.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Stops the host as SIGTERM does: <c>ApplicationStopping</c>, then the hosted services in reverse order.</summary>
    /// <returns>A task that completes when the host has stopped.</returns>
    public async Task StopAsync()
    {
        if (!this._stopped)
        {
            this._stopped = true;
            await this._app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Client.Dispose();
        if (!this._stopped)
        {
            this._stopped = true;
            this._app.StopAsync().GetAwaiter().GetResult();
        }

        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();

        // Two hosts of a restart test share one state root; the first one disposed deletes it.
        if (Directory.Exists(this.StateRoot))
        {
            Directory.Delete(this.StateRoot, recursive: true);
        }
    }

    /// <summary>Sets the remote address of every request before any other middleware runs.</summary>
    private sealed class RemoteAddressFilter : IStartupFilter
    {
        public IPAddress? Address { get; set; } = IPAddress.Loopback;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = this.Address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
