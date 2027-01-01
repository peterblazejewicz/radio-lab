// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director host wired to a fake speech server, a writer host, fake unless a test gives one, and a fake enclosure server on a fake clock, for the workflow,
/// executor, runner and trace tests of the programme preparation. The podcast feed's enclosure host is <c>localhost</c>; the enclosure
/// client sends every connection to the fake enclosure server, so an enclosure URL names the host on the default HTTPS port, and the
/// feed client sends there only its connections to the configured enclosure hosts of every podcast feed, which read their robots.txt.
/// The episode meter is a <see cref="FakeEpisodeMeter"/>. The as-run log starts with a play of each lasting show in a development run,
/// so these shows may take part in the choice of an episode.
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

    /// <summary>The id of the episode of the development plays with which the as-run log starts; no store has it.</summary>
    private const string FirstPlayedEpisodeId = EpisodeStoreSeed.EpisodeIdOrigin + "first-play";

    private readonly IDictionary<string, string?> _values;
    private readonly Action<WebApplicationBuilder> _configure;
    private readonly bool _ownsServers;

    /// <summary>The preparation that <see cref="KillAtAsync"/> blocked; null without one.</summary>
    private Task? _killed;
    private readonly WriterHostRig? _writerHost;
    private readonly FakeWriterServer? _translator;

    private ProgrammeRig(
        DirectorTestHost host,
        FakeSpeechServer speech,
        FakeWriterServer model,
        FakeWriterServer? translator,
        WriterHostRig? writerHost,
        FakeClipServer enclosures,
        FakeEpisodeMeter meter,
        TrackingTimeProvider time,
        IDictionary<string, string?> values,
        Action<WebApplicationBuilder> configure,
        bool ownsServers)
    {
        this._values = values;
        this._configure = configure;
        this._ownsServers = ownsServers;
        this.Host = host;
        this.Enclosures = enclosures;
        this.Meter = meter;
        this.Speech = speech;
        this.Model = model;
        this._translator = translator;
        this._writerHost = writerHost;
        this.Time = time;
        PrepareProgramme window = Window();
        this.Scheduled = host.Services.GetRequiredService<Timetable>().BlocksOf(DateOnly.FromDateTime(Now.UtcDateTime)) is [Block first, ..]
            ? first
            : window.Block with { Shows = LastingShows(host.Services) };
    }

    /// <summary>Gets the director host.</summary>
    public DirectorTestHost Host { get; }

    /// <summary>
    /// Gets the scheduled programme: the first block of the timetable on the day of <see cref="Now"/>; without a timetable a block with the
    /// id of that day, from 07:00 to 22:00, with the configured lasting shows.
    /// </summary>
    public Block Scheduled { get; }

    /// <summary>Gets the path of the running-order file of the scheduled programme.</summary>
    public string OrderPath => Path.Combine(this.Host.StateRoot, "running-orders", this.Scheduled.Id + ".json");

    /// <summary>Gets the path of the start count of the scheduled programme.</summary>
    public string CounterPath => Path.Combine(this.Host.StateRoot, "programmes", this.Scheduled.Id + ".preparation.json");

    /// <summary>Gets the fake speech server.</summary>
    public FakeSpeechServer Speech { get; }

    /// <summary>Gets the fake writer host, whose script takes the answers of its model.</summary>
    public FakeWriterServer Model { get; }

    /// <summary>Gets the fake writer host that only translates, of a rig that was started with it.</summary>
    public FakeWriterServer Translator => this._translator ?? throw new InvalidOperationException("The rig was started without a translator.");

    /// <summary>Gets the writer host of a rig that was started with one.</summary>
    public WriterHostRig WriterHost => this._writerHost ?? throw new InvalidOperationException("The rig was started without a writer host.");

    /// <summary>Gets the fake enclosure server, with no crawl delay in its robots.txt.</summary>
    public FakeClipServer Enclosures { get; }

    /// <summary>Gets the episode meter that replaces the production meter.</summary>
    public FakeEpisodeMeter Meter { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the services of the host.</summary>
    public IServiceProvider Services => this.Host.Services;

    /// <summary>The start message of the day's scheduled programme, which starts at 07:00.</summary>
    /// <param name="speechReady">Whether the speech host was ready at preparation.</param>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="hardOutAt">The hard out; null for 22:00.</param>
    /// <param name="shows">The feed ids of its shows; null for the podcast feed of the test feed list.</param>
    /// <returns>The start message.</returns>
    public static PrepareProgramme Window(bool speechReady = true, string programmeId = "2026-12-15", DateTimeOffset? hardOutAt = null, IReadOnlyList<string>? shows = null) =>
        new(
            new Block(
                programmeId,
                new DateOnly(2026, 12, 15),
                new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero),
                hardOutAt ?? new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero),
                News: true,
                Pairs: true,
                shows ?? [EpisodeStoreSeed.FeedId],
                Repeats: null,
                Last: true),
            speechReady);

    /// <summary>
    /// The start message of <see cref="Window"/> for a block with every lasting show of this rig's feed list, in the order of the list, or
    /// with the podcast feed of the test feed list when there is no lasting show.
    /// </summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="hardOutAt">The hard out; null for 22:00.</param>
    /// <returns>The start message.</returns>
    public PrepareProgramme ShowsWindow(string programmeId = "2026-12-15", DateTimeOffset? hardOutAt = null)
    {
        string[] lasting = LastingShows(this.Services);
        return Window(programmeId: programmeId, hardOutAt: hardOutAt, shows: lasting.Length == 0 ? null : lasting);
    }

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

    /// <summary>An item of the feed of Japanese headlines, on the host of the first news feed.</summary>
    /// <param name="key">The last segment of its id.</param>
    /// <param name="title">The title.</param>
    /// <returns>The item.</returns>
    public static FeedItem JapaneseItem(string key, string title) => Item(key, title, string.Empty) with { FeedId = DirectorTestHost.JapaneseFeedId };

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
    /// <param name="writerHost">The writer host that the director calls in place of the fake one; the rig owns it.</param>
    /// <param name="translator">Whether the feed list has the feed of Japanese headlines, with a fake writer host that only translates.</param>
    /// <param name="seed">
    /// Writes content into the state root and scripts the fake enclosure server before the host starts; the feed client then sends the
    /// connections of every host to that server, which so serves the feeds too. Null for none.
    /// </param>
    /// <returns>The rig.</returns>
    public static async Task<ProgrammeRig> StartAsync(
        Action<IDictionary<string, string?>>? adjust = null,
        Action<WebApplicationBuilder>? configure = null,
        DateTimeOffset? now = null,
        Exception? speechFault = null,
        string? enclosureClientName = FetchEtiquette.EnclosureHttpClientName,
        FakeEpisodeMeter? meter = null,
        WriterHostRig? writerHost = null,
        bool translator = false,
        Func<string, FakeClipServer, Task>? seed = null)
    {
        TrackingTimeProvider time = new(now ?? Now);
        FakeSpeechServer speech = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        FakeWriterServer model = await FakeWriterServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        FakeClipServer enclosures = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken).ConfigureAwait(false);
        enclosures.EnclosurePathPrefix = EnclosurePathPrefix;
        enclosures.Robots = FakeClipServer.RobotsWithoutDelay;
        FakeEpisodeMeter episodeMeter = meter ?? new FakeEpisodeMeter();
        const string HostKeyPart = ":" + FeedListSettings.EnclosureHostsField + ":";
        string firstHostKey = FeedListSettings.EnclosureHostKey(PodcastFeedEntry, 0);
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(Directory.CreateTempSubdirectory("labradio-director-").FullName, speech.BaseUrl);
        values[WriterClientSettings.BaseUrlKey] = (writerHost?.BaseUrl ?? model.BaseUrl).ToString();
        values[firstHostKey] = EnclosureHost;
        FakeWriterServer? translatorServer = null;
        if (translator)
        {
            translatorServer = await FakeWriterServer.StartTranslatorAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            DirectorTestHost.AddJapaneseFeed(values, PodcastFeedEntry + 1);
            values[WriterClientSettings.TranslatorBaseUrlKey] = translatorServer.BaseUrl.ToString();
        }

        adjust?.Invoke(values);
        HashSet<string> enclosureHosts = values.Where(v => v.Key.Contains(HostKeyPart, StringComparison.Ordinal)).Select(v => v.Value).OfType<string>().ToHashSet(StringComparer.Ordinal);
        await PlayLastingShowsAsync(values, new DateTimeOffset(time.GetUtcNow().Date.AddMinutes(-1), TimeSpan.Zero)).ConfigureAwait(false);
        if (seed is not null)
        {
            await seed(values[HostSettings.StateRootKey]!, enclosures).ConfigureAwait(false);
        }

        DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, Configure).ConfigureAwait(false);

        // This read would else meet the pool file that the test writes or locks.
        await host.PoolWarmUpAsync().ConfigureAwait(false);
        return new ProgrammeRig(host, speech, model, translatorServer, writerHost, enclosures, episodeMeter, time, values, Configure, ownsServers: true);

        void Configure(WebApplicationBuilder builder)
        {
            builder.Services.RemoveAll<IEpisodeMeter>();
            builder.Services.AddSingleton<IEpisodeMeter>(episodeMeter);
            if (enclosureClientName is not null)
            {
                enclosures.RouteClipClient(builder.Services, enclosureClientName);
                enclosures.RouteClipClient(builder.Services, FetchEtiquette.HttpClientName, seed is null ? enclosureHosts : null);
            }

            if (speechFault is not null)
            {
                builder.Services.AddHttpClient(SpeechClient.HttpClientName).AddHttpMessageHandler(() => new SpeechFaultHandler(speechFault));
            }

            configure?.Invoke(builder);
        }
    }

    /// <summary>The ids of the lasting shows of a host's feed list, in the order of the list.</summary>
    private static string[] LastingShows(IServiceProvider services) =>
        [.. services.GetRequiredService<IOptions<FeedListSettings>>().Value.Feeds.Where(f => f.Kind == ShowKind.Lasting).Select(f => f.Id)];

    /// <summary>Writes the play of an episode of each configured lasting show in a development run, each in a run of its own.</summary>
    private static async Task PlayLastingShowsAsync(Dictionary<string, string?> values, DateTimeOffset at)
    {
        for (int index = 0; values.ContainsKey(FeedListSettings.Key(index, FeedListSettings.IdField)); index++)
        {
            if (values.GetValueOrDefault(FeedListSettings.Key(index, FeedListSettings.KindField)) == FeedListSettings.LastingKind)
            {
                string feedId = values[FeedListSettings.Key(index, FeedListSettings.IdField)]!;
                string programmeId = ProgrammeIds.Development(ProgrammeIds.Day(DateOnly.FromDateTime(at.UtcDateTime)), index + 1);
                await EpisodeStoreSeed.AsRunShowAsync(values[HostSettings.StateRootKey]!, programmeId, at, feedId, FirstPlayedEpisodeId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Starts a second host as a restart after a kill finds the state: on a copy of this rig's state root as it is on disk now, with a
    /// clock of its own, this rig's configuration values and builder changes, the present address of the writer host, and the same fake
    /// servers. This rig's host keeps its own root, so it can stay blocked where the kill is; its open calls to the writer host end, as
    /// they do with a killed process. The new rig owns its host, clock and copy; this rig keeps the servers.
    /// </summary>
    /// <param name="now">The fake time at the start; null for this rig's time.</param>
    /// <param name="configure">Changes to the host builder after those of this rig.</param>
    /// <returns>The second rig; dispose it before this one.</returns>
    public async Task<ProgrammeRig> RestartOnCopyAsync(DateTimeOffset? now = null, Action<WebApplicationBuilder>? configure = null)
    {
        TrackingTimeProvider time = new(now ?? this.Time.GetUtcNow());
        Dictionary<string, string?> values = new(this._values) { [HostSettings.StateRootKey] = StateRootCopy.Create(this.Host.StateRoot) };
        if (this._writerHost is not null)
        {
            this._writerHost.CutOpenRequests();
            values[WriterClientSettings.BaseUrlKey] = this._writerHost.BaseUrl.ToString();
        }

        Action<WebApplicationBuilder> both = this._configure + configure;
        DirectorTestHost host = await DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, both).ConfigureAwait(false);
        return new ProgrammeRig(host, this.Speech, this.Model, this._translator, this._writerHost, this.Enclosures, this.Meter, time, values, both, ownsServers: false);
    }

    /// <summary>Runs one preparation of the scheduled programme through the host's runner, without the checks and the start count.</summary>
    /// <param name="programmeId">Another programme id; null for that of the scheduled programme.</param>
    /// <param name="cancellationToken">The caller's token; null for the test's token.</param>
    /// <returns>The outcome.</returns>
    public Task<ProgrammeOutcome> RunAsync(string? programmeId = null, CancellationToken? cancellationToken = null) =>
        this.Services.GetRequiredService<PreparationRunner>().RunAsync(
            this.Scheduled with { Id = programmeId ?? this.Scheduled.Id }, cancellationToken ?? TestContext.Current.CancellationToken);

    /// <summary>Stores one news item, a pool of five pairs and one episode with its file, so that a running order holds every segment.</summary>
    /// <returns>A task that completes when the content is in the state root.</returns>
    public async Task SeedEverySegmentAsync()
    {
        await this.StoreAsync(Item("a", "Hall opens")).ConfigureAwait(false);
        await PairPoolSeed.WriteAsync(this.Host.StateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]).ConfigureAwait(false);
        await this.SeedEpisodesAsync(this.Episode(1, storedFrames: 25)).ConfigureAwait(false);
    }

    /// <summary>Runs the preparation of the scheduled programme.</summary>
    /// <returns>A task that completes when the preparation has ended.</returns>
    public Task PrepareScheduledAsync() =>
        this.Services.GetRequiredService<PreparationRunner>().PrepareAsync(this.Scheduled, TestContext.Current.CancellationToken);

    /// <summary>
    /// Runs the preparation of a block of the timetable, before the start of the block once playout waits for it, then advances each timer
    /// until playout waits for the end of the block: the block has aired, or it has nothing to air.
    /// </summary>
    /// <param name="block">The block of now.</param>
    /// <returns>A task that completes when playout is idle.</returns>
    public async Task PrepareAndAirAsync(Block block)
    {
        TimeSpan toTheStart = block.PlannedStart - this.Time.GetUtcNow();
        if (toTheStart > TimeSpan.Zero)
        {
            await this.Time.WaitForTimerAsync(toTheStart).ConfigureAwait(false);
        }

        await this.Services.GetRequiredService<PreparationRunner>().PrepareAsync(block, TestContext.Current.CancellationToken).ConfigureAwait(false);
        await this.Time.AdvanceTimersToAsync(block.End, this.Services.GetRequiredService<PlayoutService>().ExecuteTask!).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the scheduled preparation and blocks it where a step sets the timer of its budget: the state on disk is that of a kill
    /// there, with the checkpoints of the steps before it.
    /// </summary>
    /// <param name="budget">The budget of the step, a due time that no other timer has.</param>
    /// <returns>The hold; declare it after this rig, whose end stops the host and waits for the run.</returns>
    public async Task<TimerHold> KillAtAsync(TimeSpan budget)
    {
        TimerHold hold = this.Time.HoldNextTimer(budget);
        Task preparation = this.PrepareScheduledAsync();
        this._killed = preparation;
        Task blocked = hold.WaitForTimerAsync();
        if (await Task.WhenAny(blocked, preparation).ConfigureAwait(false) == preparation)
        {
            hold.Dispose();
            await preparation.ConfigureAwait(false);
            Assert.Fail("The preparation ended before the step.");
        }

        await blocked.ConfigureAwait(false);
        return hold;
    }

    /// <summary>
    /// Stops this host and waits for the end of its preparation, which is blocked in a download: the end closes the file of the cut
    /// download, so that the state root can be deleted.
    /// </summary>
    /// <param name="preparation">The preparation.</param>
    /// <returns>A task that completes when the preparation has ended.</returns>
    public async Task StopInTheDownloadAsync(Task preparation)
    {
        await this.Host.StopAsync().ConfigureAwait(false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preparation).ConfigureAwait(false);
    }

    /// <summary>Checks that this host resumed the scheduled preparation once, after a superstep, and refused no resume.</summary>
    /// <param name="step">The superstep of the checkpoint.</param>
    public void AssertResumed(int step) =>
        Assert.Equal([$"Preparation of {this.Scheduled.Id} resumed after step {step}."], this.Host.Logs.Messages.Where(m => m.Contains("resumed", StringComparison.Ordinal)));

    /// <summary>Reads the running-order file of the scheduled programme.</summary>
    /// <returns>The JSON text.</returns>
    public Task<string> OrderTextAsync() => File.ReadAllTextAsync(this.OrderPath, TestContext.Current.CancellationToken);

    /// <summary>
    /// Runs some work and reads which executors of the programme workflow handled a message in it, from the activities of the workflow
    /// package. The work runs under an activity of its own, so the runs of other tests and of another host are not read.
    /// </summary>
    /// <param name="work">The work.</param>
    /// <returns>The executor ids, one per handled message, in the order in which the executors ended; one that has not ended with the work is not listed.</returns>
    public static async Task<IReadOnlyList<string>> ExecutorsOfAsync(Func<Task> work)
    {
        ConcurrentQueue<string> executors = new();
        using Activity trace = new Activity("test").Start();
        ActivityTraceId id = trace.TraceId;
        using ActivityListener listener = new()
        {
            ShouldListenTo = source => source.Name == "Microsoft.Agents.AI.Workflows",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == id && activity.GetTagItem("executor.id") is string executor)
                {
                    executors.Enqueue(executor);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        await work().ConfigureAwait(false);
        return [.. executors];
    }

    /// <summary>Creates an executor with its dependencies from the host; the news executor as in a run that is not resumed.</summary>
    /// <typeparam name="T">The executor type.</typeparam>
    /// <param name="id">The executor id.</param>
    /// <returns>The executor.</returns>
    public T Create<T>(string id) =>
        ActivatorUtilities.CreateInstance<T>(this.Services, typeof(T) == typeof(NewsExecutor) ? [id, false] : [id]);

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

    /// <summary>An episode of a podcast feed whose enclosure is on the fake enclosure server, fetched at the fake time of now.</summary>
    /// <param name="number">The episode number.</param>
    /// <param name="storedFrames">The frames of the stored file, written into the state root; null for no file.</param>
    /// <param name="feedSeconds">The length of the feed; null for none.</param>
    /// <param name="tag">The ID3 text that makes the stored file's SHA-256 distinct; null for none.</param>
    /// <param name="show">The podcast feed, whose first enclosure host has the enclosure; null for that of the test feed list on <see cref="EnclosureHost"/>.</param>
    /// <returns>The record.</returns>
    public EpisodeRecord Episode(int number, int? storedFrames = null, int? feedSeconds = 60, string? tag = null, FeedDefinition? show = null) =>
        EpisodeStoreSeed.Episode(this.Host.StateRoot, number, EnclosureUrl(show?.EnclosureHosts[0] ?? EnclosureHost, number + ".mp3"), this.Time.GetUtcNow(), feedSeconds, storedFrames, tag, show);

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

    /// <summary>Reads the episode store of a podcast feed.</summary>
    /// <param name="feedId">The feed id; by default that of the test feed list.</param>
    /// <returns>The episodes in store order.</returns>
    public async Task<IReadOnlyList<EpisodeRecord>> StoredEpisodesAsync(string feedId = EpisodeStoreSeed.FeedId) =>
        await this.Services.GetRequiredService<EpisodeStore>().ReadAsync(feedId, TestContext.Current.CancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The episode store is unreadable.");

    /// <summary>Stores items in the feed's item store.</summary>
    /// <param name="items">The items.</param>
    /// <returns>A task that completes when they are stored.</returns>
    public Task StoreAsync(params FeedItem[] items) =>
        this.Services.GetRequiredService<ItemStore>().MergeAsync(DirectorTestHost.MainichiFeedId, items, TestContext.Current.CancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this._killed is { } killed)
        {
            // The run goes on when its hold is released, and it writes into the state root that the host deletes.
            this.Host.StopAsync().GetAwaiter().GetResult();
            Task.WhenAny(killed).GetAwaiter().GetResult();
        }

        this.Host.Dispose();
        if (this._ownsServers)
        {
            this.Model.Dispose();
            this._translator?.Dispose();
            this._writerHost?.Dispose();
            this.Enclosures.Dispose();
            this.Speech.Dispose();
        }

        this.Time.Dispose();
    }

    /// <summary>Throws a given exception on every request, before sending; added to a named HTTP client through the configure hook.</summary>
    /// <param name="fault">The exception.</param>
    public sealed class ThrowingHandler(Exception fault) : DelegatingHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw fault;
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
