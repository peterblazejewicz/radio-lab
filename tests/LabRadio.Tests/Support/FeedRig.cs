// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Support;

/// <summary>
/// The fetch etiquette against the fake feed server on a fake clock, for one feed of the test feed list, or a podcast feed that a
/// test adds to it, moved onto the server at its fixture path: the production feed client registration, pinned to the server's
/// certificate, and a state root that outlives each etiquette instance, so a new instance is a restart.
/// </summary>
internal sealed class FeedRig : IDisposable
{
    /// <summary>The index of the Mainichi feed (RSS 1.0) in the test feed list.</summary>
    public const int Mainichi = 0;

    /// <summary>The index of the nippon.com feed (RSS 2.0) in the test feed list.</summary>
    public const int Nippon = 1;

    /// <summary>The index of the podcast feed (RSS 2.0) in the test feed list.</summary>
    public const int Podcast = 2;

    /// <summary>The fake time at which every rig starts.</summary>
    public static readonly DateTimeOffset Start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;
    private readonly NewsroomStatus _newsroom;
    private readonly List<IDisposable> _created = [];

    private FeedRig(FakeFeedServer server, TrackingTimeProvider time, string stateRoot, IOptions<FeedSettings> settings, FeedDefinition feed, ServiceProvider services, ListLoggerProvider logs)
    {
        this.Server = server;
        this.Feed = feed;
        this.Time = time;
        this.StateRoot = stateRoot;
        this.Settings = settings;
        this._services = services;
        this.Logs = logs;
        this.Store = new FetchStateStore(new StateRootPaths(stateRoot));
        this._newsroom = TestSettings.CreateNewsroomStatus(time);
        this.Newsroom = new NewsroomChanges(this._newsroom);
    }

    /// <summary>Gets the fake feed server.</summary>
    public FakeFeedServer Server { get; }

    /// <summary>Gets the fake clock.</summary>
    public TrackingTimeProvider Time { get; }

    /// <summary>Gets the state root (deleted on dispose).</summary>
    public string StateRoot { get; }

    /// <summary>Gets the feed settings.</summary>
    public IOptions<FeedSettings> Settings { get; }

    /// <summary>Gets the chosen feed definition of the test feed list, on the fake server.</summary>
    public FeedDefinition Feed { get; }

    /// <summary>Gets the fetch state store of the state root.</summary>
    public FetchStateStore Store { get; }

    /// <summary>Gets the log messages of every etiquette instance.</summary>
    public ListLoggerProvider Logs { get; }

    /// <summary>Gets every change of the states of the personas that the etiquette instances reported.</summary>
    public NewsroomChanges Newsroom { get; }

    /// <summary>Gets the feed host.</summary>
    public string Host => this.Feed.Url.Host;

    /// <summary>Starts the server and builds the feed client.</summary>
    /// <param name="change">Changes to the configuration values. The rig sets the URL of the chosen feed after them.</param>
    /// <param name="handler">Makes a handler that the feed client sends each request through, before the server; null for none.</param>
    /// <param name="feed">The index of the feed in the test feed list: <see cref="Mainichi"/>, <see cref="Nippon"/>, <see cref="Podcast"/>, or a later index for a podcast feed that <paramref name="change"/> adds.</param>
    /// <returns>The rig.</returns>
    public static async Task<FeedRig> StartAsync(Action<Dictionary<string, string?>>? change = null, Func<DelegatingHandler>? handler = null, int feed = Mainichi)
    {
        string path = feed switch
        {
            Mainichi => FakeFeedServer.FeedPath,
            Nippon => FakeFeedServer.NipponPath,
            >= Podcast => FakeFeedServer.PodcastPath,
            _ => throw new ArgumentOutOfRangeException(nameof(feed)),
        };
        FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        string stateRoot = Directory.CreateTempSubdirectory("labradio-feed-").FullName;
        IConfiguration configuration = TestSettings.Configuration(stateRoot, change: values =>
        {
            change?.Invoke(values);
            values[FeedListSettings.Key(feed, FeedListSettings.UrlField)] = new Uri(server.BaseUrl, path).ToString();
        });
        IOptions<FeedSettings> settings = TestSettings.Feed(configuration);
        TrackingTimeProvider time = new(Start);
        IOptions<FeedListSettings> feeds = TestSettings.FeedList(configuration, time);
        ListLoggerProvider logs = new();
        ServiceCollection services = new();
        services.AddLogging(logging => logging.AddProvider(logs));
        services.AddSingleton(settings);
        IHttpClientBuilder client = DirectorApp.AddFeedClient(services);
        if (handler is not null)
        {
            client.AddHttpMessageHandler(handler);
        }

        server.PinFeedClient(services);
        return new FeedRig(server, time, stateRoot, settings, feeds.Value.Feeds[feed], services.BuildServiceProvider(), logs);
    }

    /// <summary>The state of the rig's feed in the state of its host.</summary>
    /// <param name="state">The state of the host.</param>
    /// <returns>The feed's own entry.</returns>
    public FeedFetchState Entry(FetchState state) => state.Feeds![this.Feed.Url.AbsoluteUri];

    /// <summary>
    /// Creates a registry over the rig's state root whose feed list has the given feeds, which may share a host. They take the place of
    /// the entries of the test feed list: a news feed its URL and interval, a podcast feed the whole entry.
    /// </summary>
    /// <param name="feeds">One feed, or two of the same role, in list order.</param>
    /// <returns>The registry.</returns>
    public FetchEtiquetteRegistry Registry(params FeedDefinition[] feeds)
    {
        IConfiguration configuration = TestSettings.Configuration(this.StateRoot, change: values =>
        {
            for (int i = 0; i < feeds.Length; i++)
            {
                if (feeds[i].Role == FeedRole.Podcast)
                {
                    DirectorTestHost.AddShow(values, Podcast + i, feeds[i]);
                }
                else
                {
                    values[FeedListSettings.Key(i, FeedListSettings.UrlField)] = feeds[i].Url.ToString();
                    values[FeedListSettings.Key(i, FeedListSettings.IntervalField)] = feeds[i].Interval!.Value.ToString("c", CultureInfo.InvariantCulture);
                }
            }
        });
        FetchEtiquetteRegistry registry = new(
            TestSettings.FeedList(configuration, this.Time),
            this._services.GetRequiredService<IHttpClientFactory>(),
            this.Store,
            this.Settings,
            this.Time,
            new FixedRandom(0),
            this._newsroom,
            this._services.GetRequiredService<ILogger<FetchEtiquette>>());
        this._created.Add(registry);
        return registry;
    }

    /// <summary>Creates an etiquette instance over the rig's state root; a second instance is a restart.</summary>
    /// <param name="random">The jitter source; null gives the factor 0.9.</param>
    /// <returns>The etiquette.</returns>
    public FetchEtiquette Etiquette(Random? random = null)
    {
        FetchEtiquette etiquette = new(
            this._services.GetRequiredService<IHttpClientFactory>(),
            this.Store,
            this.Settings,
            this.Time,
            random ?? new FixedRandom(0),
            this._newsroom,
            this._services.GetRequiredService<ILogger<FetchEtiquette>>(),
            this.Feed.Interval ?? FeedDefinition.PodcastInterval);
        this._created.Add(etiquette);
        return etiquette;
    }

    /// <summary>Reads the fetch state of the feed host.</summary>
    /// <returns>The state.</returns>
    public async Task<FetchState> StateAsync() =>
        await this.Store.ReadAsync(this.Host, TestContext.Current.CancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("No fetch state was written.");

    /// <inheritdoc/>
    public void Dispose()
    {
        this._created.ForEach(e => e.Dispose());
        this._services.Dispose();
        this.Time.Dispose();
        this.Server.Dispose();
        Directory.Delete(this.StateRoot, recursive: true);
    }
}
