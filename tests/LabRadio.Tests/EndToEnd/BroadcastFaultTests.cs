// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;
using static LabRadio.Tests.Support.DayChecks;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// A short broadcast day from 07:00 to 11:00 on a fake clock, with one fault in each test: four blocks of an hour, the last two repeating
/// the first two, the first and the third one with news. What does not stay on air has a record that says why, and every block that the
/// fault leaves something to air starts on time.
/// </summary>
public sealed class BroadcastFaultTests
{
    private const string FirstBlock = "2026-12-15T0700";
    private const string SecondBlock = "2026-12-15T0800";
    private const string ThirdBlock = "2026-12-15T0900";

    /// <summary>
    /// What a block without a running order costs before it: it starts at its planned time and no earlier, and nothing fits into the last
    /// seconds of the block before it.
    /// </summary>
    private const string BeforeTheSecondBlock = "A silence of 11 s is recorded at 07:59:48: NothingFits.";

    private static readonly DateTimeOffset s_start = SimulatedBroadcast.At(6);

    /// <summary>New episodes besides those of the archive.</summary>
    private static readonly (int Number, int Seconds)[] s_new = [.. BroadcastContent.LongEpisodes.Select(e => (e.Number + 20, e.Seconds))];

    /// <summary>The preparation of the second block ends with an error.</summary>
    [Fact]
    public async Task Broadcast_PreparationFails_FillsTheBlockAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync(builder => ReplaceSecondPreparation(builder, TimeSpan.Zero));

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast, BeforeTheSecondBlock);
        Assert.Equal((AsRunReason.WorkflowFailed, true), (BlockReason(broadcast, SecondBlock), IsAllFill(broadcast, SecondBlock)));
    }

    /// <summary>The preparation of the second block does not end until its time limit ends it.</summary>
    [Fact]
    public async Task Broadcast_PreparationReachesItsLimit_FillsTheBlockAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync(builder => ReplaceSecondPreparation(builder, TimeSpan.FromDays(1)));

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast, BeforeTheSecondBlock);
        Assert.Equal((AsRunReason.PreparationTimeout, true), (BlockReason(broadcast, SecondBlock), IsAllFill(broadcast, SecondBlock)));
    }

    /// <summary>
    /// The preparation of the first block begins just before the block and has two downloads, one after the other, that get no answer until
    /// their limit of ten minutes ends them, so that its running order comes 20 minutes late.
    /// </summary>
    [Fact]
    public async Task Broadcast_RunningOrderTwentyMinutesLate_BridgesTheTimeAsync()
    {
        // Arrange
        Outage outage = new(s_start, SimulatedBroadcast.At(7, 20));
        BroadcastContent content = Content(hasNews: false);
        content.New.AddRange(s_new.Take(2));
        using SimulatedBroadcast broadcast = await StartAsync(
            builder => outage.AddTo(builder.Services, FetchEtiquette.EnclosureHttpClientName),
            content,
            now: SimulatedBroadcast.At(7).AddSeconds(-1),
            adjust: values =>
            {
                values[ProgrammeSettings.PreparationLeadKey] = "00:45:00";
                values[ProgrammeSettings.PodcastBudgetKey] = "00:30:00";
            });

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        DateTimeOffset readyAt = ReadyAt(broadcast, FirstBlock);
        Assert.Equal(SimulatedBroadcast.At(7, 20).AddSeconds(-1), readyAt);
        AsRunEntry planned = broadcast.Left().Records.First(r => r.Event == AsRunEvent.Started && !IsOfFillOrder(r.EntryIndex));
        Assert.Equal((FirstBlock, EntryKind.Ident), (planned.ProgrammeId, planned.Kind));
        Assert.InRange(planned.At, readyAt, readyAt.AddSeconds(15));
    }

    /// <summary>The director is killed in the middle of an episode and starts again a minute later.</summary>
    [Fact]
    public async Task Broadcast_RestartInAnEpisode_GoesOnWithTheNextEntryAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync();
        await broadcast.RunToAsync(SimulatedBroadcast.At(8, 20));
        AsRunEntry cut = broadcast.Left().Records[^1];

        // Act
        await broadcast.RestartAsync(SimulatedBroadcast.At(8, 21));
        await RunToTheEndAsync(broadcast);

        // Assert
        Assert.Equal((EntryKind.Episode, AsRunEvent.Started), (cut.Kind, cut.Event));
        AssertAir(broadcast, "A silence of 61 s is recorded at 08:20:00: NotRunning.");
        Assert.Equal([AsRunEvent.Started, AsRunEvent.Ended], broadcast.Left().Records.Where(r => r.ProgrammeId == cut.ProgrammeId && r.EntryIndex == cut.EntryIndex).Select(r => r.Event));
    }

    /// <summary>
    /// The director is killed while the preparation of the third block waits for the writer host, and starts again a minute later. The
    /// preparation goes on, and the block airs its own running order.
    /// </summary>
    [Fact]
    public async Task Broadcast_RestartInAPreparation_AirsItsRunningOrderAsync()
    {
        // Arrange
        Outage outage = new(SimulatedBroadcast.At(8, 45), SimulatedBroadcast.At(8, 46));
        using SimulatedBroadcast broadcast = await StartAsync(builder => outage.AddTo(builder.Services, WriterClient.HttpClientName));
        await broadcast.RunToAsync(SimulatedBroadcast.At(8, 45).AddSeconds(4));
        bool wasPreparing = broadcast.Host.Services.GetRequiredService<PreparationRunner>().IsPreparing(ThirdBlock);

        // Act
        await broadcast.RestartAsync(SimulatedBroadcast.At(8, 46));
        await RunToTheEndAsync(broadcast);

        // Assert
        Assert.True(wasPreparing);
        AssertAir(broadcast, "A silence of 61 s is recorded at 08:45:00: NotRunning.");
        Assert.Contains(broadcast.Left().Records, r => r is { ProgrammeId: ThirdBlock, Kind: EntryKind.NewsItem, Outcome: AsRunOutcome.Played });
    }

    /// <summary>The sink is gone for 20 minutes from the middle of an episode on.</summary>
    [Fact]
    public async Task Broadcast_SinkGoneForTwentyMinutes_RecordsTheSilenceAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync();
        broadcast.Player.SinkGone = (SimulatedBroadcast.At(8, 5), SimulatedBroadcast.At(8, 25));

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast, "A silence of 1201 s is recorded at 08:05:00: SinkUnavailable.");
    }

    /// <summary>The file of the first long episode of the second block does not play, neither there nor in the block that repeats it.</summary>
    [Fact]
    public async Task Broadcast_EpisodeDoesNotPlay_FillsItsTimeAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync();
        await broadcast.RunToAsync(SimulatedBroadcast.At(7, 50));
        RunningOrder order = broadcast.Left().Orders.Select(Parse).Single(o => o.ProgrammeId == SecondBlock);
        RunningOrderEntry damaged = order.Entries.First(e => e.Kind == EntryKind.Episode && e.Seconds > 1000);
        broadcast.Player.Unscripted = path => Path.GetFileNameWithoutExtension(path) == damaged.AudioKey ? ScriptedResult.Failed : ScriptedResult.Timed;

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        Assert.Equal(
            [(SecondBlock, AsRunOutcome.Failed)],
            broadcast.Left().Records.Where(r => r.Event == AsRunEvent.Ended && r.RefIds.SequenceEqual(damaged.RefIds)).Select(r => (r.ProgrammeId, r.Outcome!.Value)));
    }

    /// <summary>The speech host gives no answer from before the preparation of the second block to after that of the third one, which has no story then.</summary>
    [Fact]
    public async Task Broadcast_SpeechHostSilentForTwoHours_HasNoGapAsync()
    {
        // Arrange
        Outage outage = new(SimulatedBroadcast.At(7, 30), SimulatedBroadcast.At(9, 30));
        using SimulatedBroadcast broadcast = await StartAsync(builder => outage.AddTo(builder.Services, SpeechClient.HttpClientName, AudioDownloader.HttpClientName));

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        Assert.NotEmpty(outage.Held);
        Assert.Equal([FirstBlock], NewsOf(broadcast.Left()).Select(n => n.BlockId).Distinct());
    }

    /// <summary>
    /// The writer host gives no answer on the whole day, and the dated show has one bulletin. The first block airs it in the place of its news;
    /// the third one, which repeats the first one, has neither news nor a bulletin, and episodes and pairs take its time.
    /// </summary>
    [Fact]
    public async Task Broadcast_WriterHostSilent_HasNoGapAsync()
    {
        // Arrange
        Outage outage = new(s_start, SimulatedBroadcast.At(23));
        BroadcastContent content = Content(bulletins: [[(301, SimulatedBroadcast.At(5))]]);
        using SimulatedBroadcast broadcast = await StartAsync(builder => outage.AddTo(builder.Services, WriterClient.HttpClientName), content);

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        Assert.NotEmpty(outage.Held);
        Assert.Equal([(FirstBlock, EpisodeStoreSeed.EpisodeId(301))], NewsOf(broadcast.Left()));
        Assert.Empty(FaultsOf(broadcast.Left()));
    }

    /// <summary>There is no episode and no pair, so that a block has its news or nothing.</summary>
    [Fact]
    public async Task Broadcast_NoEpisodesAndNoPairs_RecordsTheSilencesAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync(content: new BroadcastContent { News = BroadcastContent.NewStories(s_start), Pairs = 0 });

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(
            broadcast,
            "2026-12-15T0800 did not start.",
            "2026-12-15T1000 started at 10:59:00.",
            "A silence of 7131 s is recorded at 07:00:08: NothingFits.",
            "A silence of 7194 s is recorded at 08:59:06: NothingFits.");
    }

    /// <summary>The running order of the second block is damaged after its preparation.</summary>
    [Fact]
    public async Task Broadcast_RunningOrderDamaged_FillsTheBlockAsync()
    {
        // Arrange
        using SimulatedBroadcast broadcast = await StartAsync();
        await broadcast.RunToAsync(SimulatedBroadcast.At(7, 50));
        await DamageAsync(Path.Combine(broadcast.Host.Host.StateRoot, "running-orders", SecondBlock + ".json"));

        // Act
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        Assert.Equal((AsRunReason.RunningOrderUnreadable, true), (BlockReason(broadcast, SecondBlock), IsAllFill(broadcast, SecondBlock)));
    }

    /// <summary>The downloads of the stock get no answer from the start of the first block on. The preparation of the second one takes no time all the same.</summary>
    [Fact]
    public async Task Broadcast_StockDownloadHangs_DelaysNothingAsync()
    {
        // Arrange
        Outage outage = new(SimulatedBroadcast.At(7), SimulatedBroadcast.At(8, 30));
        BroadcastContent content = Content(hasNews: false);
        content.New.AddRange(s_new);
        using SimulatedBroadcast broadcast = await StartAsync(
            builder => outage.AddTo(builder.Services, FetchEtiquette.EnclosureHttpClientName),
            content,
            now: SimulatedBroadcast.At(6, 58),
            values => values[ArchiveSettings.StockDownloadsPerDayKey] = "20");

        // Act
        await broadcast.RunToAsync(SimulatedBroadcast.At(7, 45).AddSeconds(-1));

        // Looked at here, because the preparation would wait for a download that goes on, and then the clock for the preparation.
        Assert.Equal(1, broadcast.Host.Services.GetRequiredService<CallLocks>().Enclosures.CurrentCount);
        await RunToTheEndAsync(broadcast);

        // Assert
        AssertAir(broadcast);
        Assert.NotEmpty(outage.Held);
        Assert.Equal(SimulatedBroadcast.At(7, 45), ReadyAt(broadcast, SecondBlock));
    }

    /// <summary>Episodes and pairs that last for the day, and new stories at each fetch. A test whose first preparation runs beside the first fetch has no stories.</summary>
    private static BroadcastContent Content(bool hasNews = true, (int Number, DateTimeOffset PublishedAt)[][]? bulletins = null)
    {
        BroadcastContent content = new() { News = hasNews ? BroadcastContent.NewStories(s_start) : [[]], IsNewKnown = true, Bulletins = bulletins ?? [] };
        content.Aired.AddRange([.. BroadcastContent.LongEpisodes, .. BroadcastContent.ShortEpisodes]);
        return content;
    }

    private static Task<SimulatedBroadcast> StartAsync(
        Action<WebApplicationBuilder>? configure = null,
        BroadcastContent? content = null,
        DateTimeOffset? now = null,
        Action<IDictionary<string, string?>>? adjust = null) =>
        SimulatedBroadcast.StartAsync(now ?? s_start, AShortDay + adjust, content ?? Content(), configure);

    private static void AShortDay(IDictionary<string, string?> values)
    {
        BroadcastContent.AddShows(values);
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        values[ProgrammeSettings.OnAirEndKey] = "11:00";
        string[] shows = [.. BroadcastContent.Shows.Select(s => s.Id)];
        DirectorTestHost.AddBlock(values, 0, new TimetableEntry(new TimeOnly(7, 0), News: true, Pairs: true, shows, Repeats: null));
        DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(8, 0), News: false, Pairs: true, shows, Repeats: null));
        DirectorTestHost.AddBlock(values, 2, new TimetableEntry(new TimeOnly(9, 0), News: true, Pairs: true, [], Repeats: new TimeOnly(7, 0)));
        DirectorTestHost.AddBlock(values, 3, new TimetableEntry(new TimeOnly(10, 0), News: false, Pairs: true, [], Repeats: new TimeOnly(8, 0)));
    }

    /// <summary>Gives the second preparation of the host a workflow of one step, which waits and then fails.</summary>
    private static void ReplaceSecondPreparation(WebApplicationBuilder builder, TimeSpan wait)
    {
        int runs = 0;
        builder.Services.AddSingleton<Func<bool, Microsoft.Agents.AI.Workflows.Workflow>>(services => resumed =>
        {
            if (++runs != 2)
            {
                return ProgrammeWorkflow.Build(services, resumed);
            }

            Func<string, string, ValueTask<FailingStep>> create = (id, _) => ValueTask.FromResult(new FailingStep(id, wait, services.GetRequiredService<TimeProvider>()));
            ExecutorBinding step = create.BindExecutor("failing");
            return new WorkflowBuilder(step).WithOutputFrom(step).Build();
        });
    }

    /// <summary>Damages a file; the director can read it meanwhile, and then it cannot be written.</summary>
    private static Task DamageAsync(string path) =>
        Eventually.HoldsAsync(async () =>
        {
            try
            {
                await File.WriteAllTextAsync(path, "{", TestContext.Current.CancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        });

    private static Task RunToTheEndAsync(SimulatedBroadcast broadcast) => broadcast.RunToAsync(broadcast.Blocks[^1].End);

    /// <summary>Checks the whole day: nothing is wrong but what the fault costs, which has its record.</summary>
    private static void AssertAir(SimulatedBroadcast broadcast, params string[] faults) => Assert.Equal(faults, AirFaultsOf(broadcast.Blocks, broadcast.Left().Records));

    /// <summary>The reason of the record of a whole block; null without one.</summary>
    private static AsRunReason? BlockReason(SimulatedBroadcast broadcast, string blockId) =>
        broadcast.Left().Records.SingleOrDefault(r => r.ProgrammeId == blockId && r.IsProgrammeLevel && r.Event != AsRunEvent.Silence)?.Reason;

    private static DateTimeOffset ReadyAt(SimulatedBroadcast broadcast, string blockId) => broadcast.Left().Written.Single(w => Parse(w.Text).ProgrammeId == blockId).At;

    private static bool IsAllFill(SimulatedBroadcast broadcast, string blockId) =>
        broadcast.Left().Records.Where(r => r.ProgrammeId == blockId && r.Event == AsRunEvent.Started).All(r => IsOfFillOrder(r.EntryIndex));

    /// <summary>A time in which a host gives no answer: each request waits for its end, on the clock.</summary>
    /// <param name="from">The start of the time.</param>
    /// <param name="until">Its end.</param>
    private sealed class Outage(DateTimeOffset from, DateTimeOffset until)
    {
        /// <summary>Gets the times of the requests that waited.</summary>
        public ConcurrentQueue<DateTimeOffset> Held { get; } = new();

        /// <summary>Lets the requests of some clients wait.</summary>
        /// <param name="services">The services of the host.</param>
        /// <param name="clientNames">The names of the clients.</param>
        public void AddTo(IServiceCollection services, params string[] clientNames)
        {
            foreach (string name in clientNames)
            {
                services.AddHttpClient(name).AddHttpMessageHandler(provider => new Handler(this, provider.GetRequiredService<TimeProvider>()));
            }
        }

        /// <summary>The time that a request waits when it is sent now; zero outside the outage.</summary>
        /// <param name="now">The time.</param>
        /// <returns>The wait.</returns>
        private TimeSpan WaitAt(DateTimeOffset now) => now >= from && now < until ? until - now : TimeSpan.Zero;

        private sealed class Handler(Outage outage, TimeProvider time) : DelegatingHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (outage.WaitAt(time.GetUtcNow()) is { Ticks: > 0 } wait)
                {
                    outage.Held.Enqueue(time.GetUtcNow());
                    await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
                }

                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The one step of a preparation that fails after a wait on the clock.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="wait">The wait.</param>
    /// <param name="time">The clock.</param>
    private sealed class FailingStep(string id, TimeSpan wait, TimeProvider time) : Executor<PrepareProgramme, ProgrammeOutcome>(id)
    {
        public override async ValueTask<ProgrammeOutcome> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("The step fails.");
        }
    }
}
