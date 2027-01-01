// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;

namespace LabRadio.Tests.Support;

/// <summary>
/// A director with recorded answers on a fake clock, in which each of the 16 personas has work: a <see cref="ProgrammeRig"/> whose three
/// news feeds come from a fake feed server, with a pool of pairs, an episode to download, and answers of both writer hosts. Every title,
/// lead, headline, sentence, name of a show, credit and link of the run holds <see cref="NewsroomChanges.Marker"/>.
/// <para>
/// The recorded run: 10 entries in the feeds (4, 1 and 5); of the first feed 3 stories, one more is too old; 4 of the 5 headlines are of an
/// allowed section, one of them is too old, and one more has the number of a story; so 2 headlines are translated, and the translations of
/// one of them have a wrong number. The bulletin has 4 items, the programme 5 pairs, one episode, 4 lines of the station and 22 entries.
/// The day has one block.
/// </para>
/// </summary>
internal sealed class NewsroomRig : IDisposable
{
    /// <summary>The first news feed on the feed server, as host and path.</summary>
    public const string FirstFeed = "feed.example/rss";

    /// <summary>The time from one read of the first news feed to the next one; the rig takes the jitter away.</summary>
    public static readonly TimeSpan FirstFeedInterval = TimeSpan.FromHours(3);

    private const string SecondFeed = "news.example/rss";

    private const string HeadlineFeed = "feed.example/japanese.rss";

    /// <summary>The time from the start of the preparation to that of the programme.</summary>
    private static readonly TimeSpan s_lead = TimeSpan.FromMinutes(15);

    private static readonly FeedDefinition s_show = DirectorTestHost.PodcastShow with
    {
        Kind = ShowKind.Lasting,
        MaxItemAge = null,
        SourceName = Marked("Example Radio"),
        EnclosureHosts = [ProgrammeRig.EnclosureHost],
        ShowTitle = Marked("Example Show"),
        Publisher = Marked("Example Publisher"),
        Credit = Marked("Example credit line"),
        PublisherLink = new Uri(MarkedLink("publisher.example", "show")),
    };

    private NewsroomRig(ProgrammeRig programme, FakeFeedServer feeds)
    {
        this.Programme = programme;
        this.Feeds = feeds;
    }

    /// <summary>Gets the director, its clock and the other fake servers.</summary>
    public ProgrammeRig Programme { get; }

    /// <summary>Gets the server of the news feeds.</summary>
    public FakeFeedServer Feeds { get; }

    /// <summary>Gets every change of the states since before the director started.</summary>
    public NewsroomChanges Changes => this.Programme.Host.Newsroom;

    /// <summary>Starts the director at 06:45 and waits until it has read and stored its news feeds.</summary>
    /// <param name="configure">More changes to the host builder.</param>
    /// <returns>The rig.</returns>
    public static async Task<NewsroomRig> StartAsync(Action<WebApplicationBuilder>? configure = null)
    {
        FakeFeedServer feeds = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        DateTimeOffset old = ProgrammeRig.Now.AddDays(-3);
        feeds.Script(FirstFeed, FeedAnswer.Text(FeedBodies.News(
            Story("feed.example", "1", "Hall opens"),
            Story("feed.example", "2", "Library gets 12 rooms"),
            Story("feed.example", "3", "Park closes"),
            Story("feed.example", "4", "Bridge opens") with { PublishedAt = old })));
        feeds.Script(SecondFeed, FeedAnswer.Text(FeedBodies.News(Story("news.example", "1", "Ferry returns"))));
        feeds.Script(HeadlineFeed, FeedAnswer.Text(FeedBodies.News(
            Story("feed.example", "k00/00m/010/1", "図書館が再開"),
            Story("feed.example", "k00/00m/010/2", "公園が休業"),
            Story("feed.example", "k00/00m/010/3", "図書館に12室"),
            Story("feed.example", "k00/00m/010/4", "橋が開通") with { PublishedAt = old },
            Story("feed.example", "k00/00m/999/5", "店が開店"))));
        ProgrammeRig programme = await ProgrammeRig.StartAsync(
            values =>
            {
                DirectorTestHost.AddDayBlock(values);
                values[ProgrammeSettings.OnAirEndKey] = "08:00";
                DirectorTestHost.AddShow(values, FeedRig.Podcast, s_show);
                foreach (int feed in new[] { FeedRig.Mainichi, FeedRig.Nippon, FeedRig.Podcast + 1 })
                {
                    // The marker ends a word here: a written text with a word of the name of its paper does not air.
                    values[FeedListSettings.Key(feed, FeedListSettings.SourceNameField)] = "Example Paper" + NewsroomChanges.Marker;
                }
            },
            builder =>
            {
                feeds.PinFeedClient(builder.Services);
                feeds.RouteFeedClient(builder.Services);
                builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<FetchEtiquetteRegistry>(services, new FixedRandom(0.5)));
                builder.Services.AddFeedSourceService();
                builder.Services.AddHostedService<DayLayout>();
                configure?.Invoke(builder);
            },
            translator: true).ConfigureAwait(false);
        string stateRoot = programme.Host.StateRoot;
        IReadOnlyList<PairRecord> pairs = await PairPoolSeed.WriteAsync(stateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]).ConfigureAwait(false);
        await PairPoolSeed.WritePoolAsync(stateRoot, pairs.Select(p => JsonSerializer.Serialize(
            p with { Ja = Marked(p.Ja), En = Marked(p.En), SourceUrl = MarkedLink("tatoeba.example", "1"), Credit = Marked(p.Credit) },
            RecordJson.Options))).ConfigureAwait(false);
        await programme.SeedEpisodesAsync(programme.Episode(1, show: s_show) with
        {
            EpisodeId = MarkedLink("podcast.example", "1"),
            Title = Marked("Placeholder episode"),
            EnclosureUrl = ProgrammeRig.EnclosureUrl(ProgrammeRig.EnclosureHost, NewsroomChanges.Marker + ".mp3").ToString(),
        }).ConfigureAwait(false);

        // A loop waits for its next read when it has stored this one and reported it.
        foreach (int hours in new[] { 3, 12, 4 })
        {
            await programme.Time.WaitForTimerAsync(TimeSpan.FromHours(hours)).ConfigureAwait(false);
        }

        // Playout and the layout of the day wait for the start of the day.
        await programme.Time.WaitForTimerAsync(s_lead).ConfigureAwait(false);
        await programme.Time.WaitForTimerAsync(s_lead).ConfigureAwait(false);
        return new NewsroomRig(programme, feeds);
    }

    /// <summary>
    /// Runs the scheduled preparation. The recorded answers of the writer hosts wait behind those that the test has queued, so a test queues
    /// only its faults.
    /// </summary>
    /// <returns>A task that completes when the preparation has ended.</returns>
    public Task PrepareAsync()
    {
        this.Programme.Model.Script(
            WriterStep.Reply(Marked("The hall opens.")),
            WriterStep.Reply(Marked("The library gets 12 rooms.")),
            WriterStep.Reply(Marked("The park closes.")),
            WriterStep.Reply(Marked("A library reopens.")),
            WriterStep.Reply(Marked("A park closes for 8 days.")));
        this.Programme.Translator.Script(WriterStep.Reply(Marked("The library reopens.")), WriterStep.Reply(Marked("The park closes for 9 days.")));
        return this.Programme.PrepareScheduledAsync();
    }

    /// <summary>
    /// Stores one more story and one more headline, with the answers of the writer hosts for them, so that a preparation after the scheduled one
    /// has news too.
    /// </summary>
    /// <returns>A task that completes when both are stored.</returns>
    public async Task ScriptMoreNewsAsync()
    {
        ItemStore items = this.Programme.Services.GetRequiredService<ItemStore>();
        await this.Programme.StoreAsync(Story("feed.example", "11", "Tram returns")).ConfigureAwait(false);
        await items.MergeAsync(DirectorTestHost.JapaneseFeedId, [Story("feed.example", "k00/00m/010/11", "駅が再開") with { FeedId = DirectorTestHost.JapaneseFeedId }], TestContext.Current.CancellationToken).ConfigureAwait(false);
        this.Programme.Model.Script(WriterStep.Reply(Marked("The tram returns.")), WriterStep.Reply(Marked("A station reopens.")));
        this.Programme.Translator.Script(WriterStep.Reply(Marked("The station reopens.")));
    }

    /// <summary>Runs the scheduled preparation and moves the clock to the start of its programme, which airs from then on up to the pause after its first entry.</summary>
    /// <returns>The running order.</returns>
    public async Task<RunningOrder> StartProgrammeAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        RunningOrder order = await this.Programme.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15T0700", TestContext.Current.CancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The preparation wrote no running order.");

        // The time limit of the preparation is as long as the wait for the start and is set first, so the second such timer is that of playout.
        await this.Programme.Time.WaitForTimerAsync(s_lead).ConfigureAwait(false);
        await this.Programme.Time.AdvanceTimerAsync(s_lead).ConfigureAwait(false);
        return order;
    }

    /// <summary>Runs the scheduled preparation and airs its programme to the end.</summary>
    /// <param name="between">
    /// What a test does in the pause after an entry, with the index of the entry; the programme waits for it. Null for nothing.
    /// </param>
    /// <returns>The running order.</returns>
    public async Task<RunningOrder> RunProgrammeAsync(Func<int, Task>? between = null)
    {
        RunningOrder order = await this.StartProgrammeAsync().ConfigureAwait(false);
        foreach (RunningOrderEntry entry in order.Entries.SkipLast(1))
        {
            TimeSpan pause = TimeSpan.FromSeconds(entry.GapAfter);
            await this.Programme.Time.WaitForTimerAsync(pause).ConfigureAwait(false);
            await (between?.Invoke(entry.Index) ?? Task.CompletedTask).ConfigureAwait(false);
            this.Programme.Time.Advance(pause);
        }

        await this.Programme.Time.AdvanceToTheLastMinuteAsync(order.HardOutAt).ConfigureAwait(false);

        // Playout has no block any more after the last record and the end of its own work.
        BlockPlayer player = this.Programme.Services.GetRequiredService<BlockPlayer>();
        AsRunIndex records = this.Programme.Services.GetRequiredService<AsRunIndex>();
        await Eventually.HoldsAsync(() => records.HasEnded(order.ProgrammeId, order) && player.Current is null).ConfigureAwait(false);
        return order;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Programme.Dispose();
        this.Feeds.Dispose();
    }

    /// <summary>An item of a news feed whose title, lead and link hold the marker.</summary>
    /// <param name="host">The host of the link.</param>
    /// <param name="path">The end of the link.</param>
    /// <param name="title">The title before the marker.</param>
    /// <returns>The item.</returns>
    public static FeedItem Story(string host, string path, string title) =>
        ProgrammeRig.Item(path, Marked(title), Marked("A lead.")) with { Url = MarkedLink(host, path) };

    private static string Marked(string text) => text + " " + NewsroomChanges.Marker;

    private static string MarkedLink(string host, string path) => $"https://{host}/{NewsroomChanges.Marker}/{path}";
}
