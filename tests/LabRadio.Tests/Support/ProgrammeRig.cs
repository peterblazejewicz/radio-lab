// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director host wired to a fake speech server, a fake model server and a fake enclosure server on a fake clock, for the workflow,
/// executor, runner and trace tests of the programme preparation. The podcast feed's enclosure host is <c>localhost</c>; the enclosure
/// client sends every connection to the fake enclosure server, so an enclosure URL names the host on the default HTTPS port, and the
/// feed client sends there only its connections to the configured enclosure hosts, which read their robots.txt.
/// The episode meter is a <see cref="FakeEpisodeMeter"/>.
/// </summary>
internal sealed class ProgrammeRig : IDisposable
{
    /// <summary>The index of the podcast feed in the test feed list.</summary>
    private const int PodcastFeedEntry = 2;

    /// <summary>The fake time at which every rig starts.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 15, 6, 45, 0, TimeSpan.Zero);

    /// <summary>The path prefix of the enclosures of the fake enclosure server.</summary>
    public const string EnclosurePathPrefix = "/episodes/";

    /// <summary>The enclosure host of the podcast feed.</summary>
    public const string EnclosureHost = "localhost";

    private ProgrammeRig(DirectorTestHost host, FakeSpeechServer speech, FakeModelServer model, FakeClipServer enclosures, FakeEpisodeMeter meter, TrackingTimeProvider time)
    {
        this.Host = host;
        this.Enclosures = enclosures;
        this.Meter = meter;
        this.Speech = speech;
        this.Model = model;
        this.Time = time;
    }

    /// <summary>Gets the director host.</summary>
    public DirectorTestHost Host { get; }

    /// <summary>Gets the fake speech server.</summary>
    public FakeSpeechServer Speech { get; }

    /// <summary>Gets the fake model server.</summary>
    public FakeModelServer Model { get; }

    /// <summary>Gets the fake enclosure server, with no crawl delay in its robots.txt.</summary>
    public FakeClipServer Enclosures { get; }

    /// <summary>Gets the episode meter that replaces the production meter.</summary>
    public FakeEpisodeMeter Meter { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this.Host.Services;

    /// <summary>The start message of the day's scheduled programme.</summary>
    /// <param name="speechReady">Whether the speech host was ready at preparation.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <returns>The start message.</returns>
    public static PrepareProgramme Window(bool speechReady = true, string programmeId = "2026-12-15") =>
        new(programmeId, new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero), speechReady);

    /// <summary>An item of the feed.</summary>
    /// <param name="key">The last segment of its id.</param>
    /// <param name="title">The title.</param>
    /// <param name="lead">The lead.</param>
    /// <returns>The item.</returns>
    public static FeedItem Item(string key, string title, string lead = "A lead.") =>
        new("https://feed.example/" + key, DirectorTestHost.MainichiFeedId, DirectorTestHost.MainichiSourceName, title, lead, Now.AddHours(-1), Now.AddMinutes(-30), "https://feed.example/" + key);

    /// <summary>An item of the runtime fallback news feed, on the host of its feed URL.</summary>
    /// <param name="key">The last segment of its id.</param>
    /// <param name="title">The title.</param>
    /// <param name="lead">The lead.</param>
    /// <returns>The item.</returns>
    public static FeedItem NipponItem(string key, string title, string lead = "A lead.") =>
        new("https://news.example/" + key, DirectorTestHost.NipponFeedId, DirectorTestHost.NipponSourceName, title, lead, Now.AddHours(-1), Now.AddMinutes(-30), "https://news.example/" + key);

    /// <summary>Starts the servers and the host.</summary>
    /// <param name="adjust">Changes to the configuration values.</param>
    /// <param name="configure">More changes to the host builder.</param>
    /// <param name="now">The fake time at the start; null for <see cref="Now"/>.</param>
    /// <param name="speechFault">
    /// An exception that the speech client's HTTP pipeline throws, before sending, on each <c>speak</c> request that carries a placeholder
    /// English text of <see cref="PairPoolSeed"/>: the first English call of the pairs executor and its retry fail, and the executor sends
    /// no English call after a failed one. Every other request passes. Null for no fault.
    /// </param>
    /// <param name="enclosureClientName">
    /// The name of the enclosure HTTP client, which is routed to the fake enclosure server and pinned to its certificate, with the feed
    /// client for the configured enclosure hosts, whose robots.txt it reads; by default the production enclosure client; null routes
    /// neither.
    /// </param>
    /// <param name="meter">The episode meter; null for an available one that answers <see cref="FakeEpisodeMeter.DefaultMeasurement"/>.</param>
    /// <returns>The rig.</returns>
    public static async Task<ProgrammeRig> StartAsync(
        Action<IDictionary<string, string?>>? adjust = null,
        Action<WebApplicationBuilder>? configure = null,
        DateTimeOffset? now = null,
        Exception? speechFault = null,
        string? enclosureClientName = FetchEtiquette.EnclosureHttpClientName,
        FakeEpisodeMeter? meter = null)
    {
        TrackingTimeProvider time = new(now ?? Now);
        FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        FakeModelServer model = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        FakeClipServer enclosures = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken).ConfigureAwait(false);
        enclosures.EnclosurePathPrefix = EnclosurePathPrefix;
        enclosures.Robots = FakeClipServer.RobotsWithoutDelay;
        FakeEpisodeMeter episodeMeter = meter ?? new FakeEpisodeMeter();
        string hostKeyPrefix = FeedListSettings.Key(PodcastFeedEntry, FeedListSettings.EnclosureHostsField) + ":";
        HashSet<string> enclosureHosts = new(StringComparer.Ordinal);
        DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech.BaseUrl,
            new FakeAudioPlayer(),
            time,
            adjust: values =>
            {
                values[WriterSettings.BaseUrlKey] = model.BaseUrl.ToString();
                values[hostKeyPrefix + "0"] = EnclosureHost;
                adjust?.Invoke(values);
                enclosureHosts.UnionWith(values.Where(v => v.Key.StartsWith(hostKeyPrefix, StringComparison.Ordinal)).Select(v => v.Value).OfType<string>());
            },
            configure: builder =>
            {
                builder.Services.RemoveAll<IEpisodeMeter>();
                builder.Services.AddSingleton<IEpisodeMeter>(episodeMeter);
                if (enclosureClientName is not null)
                {
                    enclosures.RouteClipClient(builder.Services, enclosureClientName);
                    enclosures.RouteClipClient(builder.Services, FetchEtiquette.HttpClientName, enclosureHosts);
                }

                if (speechFault is not null)
                {
                    builder.Services.AddHttpClient(SpeechClient.HttpClientName).AddHttpMessageHandler(() => new SpeechFaultHandler(speechFault));
                }

                configure?.Invoke(builder);
            }).ConfigureAwait(false);
        return new ProgrammeRig(host, speech, model, enclosures, episodeMeter, time);
    }

    /// <summary>Runs one preparation through the host's runner with the window of <see cref="Window"/> (start 07:00, hard out 22:00).</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="cancellationToken">The caller's token; null for the test's token.</param>
    /// <returns>The outcome.</returns>
    public Task<ProgrammeOutcome> RunAsync(string programmeId = "2026-12-15", CancellationToken? cancellationToken = null)
    {
        PrepareProgramme window = Window(programmeId: programmeId);
        return this.Services.GetRequiredService<PreparationRunner>().RunAsync(window.ProgrammeId, window.StartAt, window.HardOutAt, cancellationToken ?? TestContext.Current.CancellationToken);
    }

    /// <summary>Creates an executor with its dependencies from the host.</summary>
    /// <typeparam name="T">The executor type.</typeparam>
    /// <param name="id">The executor id.</param>
    /// <returns>The executor.</returns>
    public T Create<T>(string id) => ActivatorUtilities.CreateInstance<T>(this.Services, id);

    /// <summary>
    /// Sends a news result, a pairs result and a podcast result to one new <see cref="RunningOrderExecutor"/> through one context, in
    /// that order, and returns the one outcome that the executor yielded.
    /// </summary>
    /// <param name="news">The news result.</param>
    /// <param name="pairs">The pairs result.</param>
    /// <param name="podcast">The podcast result.</param>
    /// <param name="context">The workflow context; null for one with the window of <see cref="Window"/>.</param>
    /// <param name="cancellationToken">The run token; null for the test's token.</param>
    /// <returns>The outcome.</returns>
    public async Task<ProgrammeOutcome> RunningOrderAsync(SegmentResult news, SegmentResult pairs, SegmentResult podcast, FakeWorkflowContext? context = null, CancellationToken? cancellationToken = null)
    {
        RunningOrderExecutor executor = this.Create<RunningOrderExecutor>(ProgrammeWorkflow.RunningOrderId);
        context ??= new FakeWorkflowContext(Window());
        foreach (SegmentResult result in new[] { news, pairs, podcast })
        {
            await executor.HandleAsync(result, context, cancellationToken ?? TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return Assert.IsType<ProgrammeOutcome>(Assert.Single(context.Outputs));
    }

    /// <summary>An episode of the podcast feed whose enclosure is on the fake enclosure server, fetched at the fake time of now.</summary>
    /// <param name="number">The episode number.</param>
    /// <param name="storedFrames">The frames of the stored file, written into the state root; null for no file.</param>
    /// <param name="feedSeconds">The length of the feed; null for none.</param>
    /// <param name="tag">The ID3 text that makes the stored file's SHA-256 distinct; null for none.</param>
    /// <returns>The record.</returns>
    public EpisodeRecord Episode(int number, int? storedFrames = null, int? feedSeconds = 60, string? tag = null) =>
        EpisodeStoreSeed.Episode(this.Host.StateRoot, number, EnclosureUrl(EnclosureHost, number + ".mp3"), this.Time.GetUtcNow(), feedSeconds, storedFrames, tag);

    /// <summary>The URL of an enclosure of the fake enclosure server on the default HTTPS port of a host.</summary>
    /// <param name="host">The host.</param>
    /// <param name="name">The last path segment.</param>
    /// <returns>The absolute URL.</returns>
    public static Uri EnclosureUrl(string host, string name) => new("https://" + host + EnclosurePathPrefix + name);

    /// <summary>Writes the episode store of the podcast feed.</summary>
    /// <param name="episodes">The episodes.</param>
    /// <returns>A task that completes when the file is in place.</returns>
    public Task SeedEpisodesAsync(params EpisodeRecord[] episodes) => EpisodeStoreSeed.WriteAsync(this.Host.StateRoot, episodes);

    /// <summary>Runs one new podcast candidate, started by an omitted news result.</summary>
    /// <param name="window">The programme window in the workflow state.</param>
    /// <returns>The podcast result.</returns>
    public Task<SegmentResult> CandidateAsync(PrepareProgramme window) =>
        ActivatorUtilities.CreateInstance<PodcastCandidateExecutor>(this.Services, ProgrammeWorkflow.PodcastId, this.Services.GetRequiredService<EnclosureDownload>())
            .HandleAsync(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []), new FakeWorkflowContext(window), TestContext.Current.CancellationToken)
            .AsTask();

    /// <summary>Reads the episode store of the podcast feed.</summary>
    /// <returns>The episodes in store order.</returns>
    public async Task<IReadOnlyList<EpisodeRecord>> StoredEpisodesAsync() =>
        await this.Services.GetRequiredService<EpisodeStore>().ReadAsync(EpisodeStoreSeed.FeedId, TestContext.Current.CancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The episode store is unreadable.");

    /// <summary>Stores items in the feed's item store.</summary>
    /// <param name="items">The items.</param>
    /// <returns>A task that completes when they are stored.</returns>
    public Task StoreAsync(params FeedItem[] items) =>
        this.Services.GetRequiredService<ItemStore>().MergeAsync(DirectorTestHost.MainichiFeedId, items, TestContext.Current.CancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Host.Dispose();
        this.Model.Dispose();
        this.Enclosures.Dispose();
        this.Speech.Dispose();
        this.Time.Dispose();
    }

    /// <summary>Throws a given exception on every request, before sending; added to a named HTTP client through the configure hook.</summary>
    /// <param name="fault">The exception.</param>
    public sealed class ThrowingHandler(Exception fault) : DelegatingHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw fault;
    }

    /// <summary>A logger of the pairs executor: it runs a failure at the line that names the chosen pairs and drops every other line.</summary>
    /// <param name="fail">The failure.</param>
    public sealed class FailingPairsLogger(Action fail) : ILogger<PairsExecutor>
    {
        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).StartsWith("Pairs chosen", StringComparison.Ordinal))
            {
                fail();
            }
        }
    }

    /// <summary>Throws the rig's fault on each request whose body holds a placeholder English text.</summary>
    private sealed class SpeechFaultHandler(Exception fault) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null
                && (await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Contains(PairPoolSeed.EnglishPrefix, StringComparison.Ordinal))
            {
                throw fault;
            }

            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
