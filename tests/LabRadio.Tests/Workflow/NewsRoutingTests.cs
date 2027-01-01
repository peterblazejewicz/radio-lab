// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the way of the news result through the programme workflow, on a day with fresh news, a day with only the last good bulletin
/// and a day with neither: each of the three executors that wait for the news gets one news result, and the whole running order and the
/// whole segment summary are those of the day. The loader of the last good bulletin runs only on a day without fresh news; when it fails,
/// spends its budget or is killed, each of the three still gets one result. Every day has one pair and one stored episode; the fake clock
/// starts at 06:45.
/// </summary>
public sealed class NewsRoutingTests
{
    private const string LoaderId = "last-good-bulletin";
    private const string BudgetKey = "LabRadio:Programme:LastGoodBudget";
    private const string BudgetLine = BudgetKey + " expired.";
    private const string LoaderLinePrefix = "Last good bulletin loader ";
    private const string ResultLinePrefix = "Fresh news failed ";
    private const string OmittedLine = ResultLinePrefix + "(NoItems); news is Omitted.";

    private const string ReadyOrder = """
        {"programme_id":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"c60ff9ce4501a3a89318c6e66f7ac3ce80cc2629b48f42eecb8a3b6070ac5202","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"This is Lab Radio calling, read by Kokoro, a synthetic voice.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"date_line","audio_key":"ce037cbfd06646c486b1fcf4bed1d507e4a4264e8715f3ee11d54747cce30050","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Here is the news from Japan of Tuesday, December fifteenth.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"attribution","audio_key":"30bdd2910f1adfdda7ff9c7a725b591cef6dd67e6cf09aaebc4da08f32504ac6","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"From The Mainichi.","credit":null,"ref_ids":[]},
        {"index":3,"unit":1,"kind":"news_item","audio_key":"944d85490daaadf518c5e83b1b05e58ae63495a37b5f4bc4e73539404607ae72","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"The hall opens.","credit":"The Mainichi","ref_ids":["https://feed.example/a"]},
        {"index":4,"unit":2,"kind":"link","audio_key":"a41acad1a0662edbccbcc3f5a8009ceec860a5b0b99c65eecd35ab80432d0aac","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Now, one sentence in Japanese.","credit":null,"ref_ids":[]},
        {"index":5,"unit":2,"kind":"pair_japanese","audio_key":"e5ea01a23fcb85fd8e608c5c672ea5c22dfab6b0e581d782242f478e4b1c5900","seconds":1,"gap_after":3,"gain_db":-9,"display_text":"\u30A2\u30A2\u30A2\u30A2","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":6,"unit":2,"kind":"pair_english","audio_key":"fd122bf5949a7327931c8a04814797fe382fce32c8c51e0700d265f83a97890f","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Placeholder sentence 9000001.","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":7,"unit":3,"kind":"link","audio_key":"7066ca494136a3bf3855cf971081242ed337c1ad17889ce8b658917634fb12ed","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"And now, Example Show, from Example Publisher.","credit":null,"ref_ids":[]},
        {"index":8,"unit":3,"kind":"episode","audio_key":"f09aeaf7d56d71b5d63acf506f4988d640b7fc64c439c9b096d18a9d9778b141","seconds":0.6530612244897959,"gap_after":0.5,"gain_db":-9,"display_text":"Example Show: Placeholder episode 1","credit":"Example credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://publisher.example/show","feed_id":"radio-podcast-en"},
        {"index":9,"unit":4,"kind":"sign_off","audio_key":"afb5bc87d198f7f1abc143c212db0333d9456cb903fe555ce2cb464a90373113","seconds":0.5,"gap_after":0,"gain_db":0,"display_text":"This is Lab Radio. That is the end of today\u0027s programme.","credit":null,"ref_ids":[]}
        ]}
        """;

    private const string FallbackOrder = """
        {"programme_id":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"c60ff9ce4501a3a89318c6e66f7ac3ce80cc2629b48f42eecb8a3b6070ac5202","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"This is Lab Radio calling, read by Kokoro, a synthetic voice.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"date_line","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3.5,"gap_after":0.5,"gain_db":0,"display_text":"Here is the news from Japan of Sunday, December thirteenth.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"attribution","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":1.5,"gap_after":0.5,"gain_db":0,"display_text":"From The Mainichi.","credit":null,"ref_ids":[]},
        {"index":3,"unit":1,"kind":"news_item","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":4.25,"gap_after":0.5,"gain_db":0,"display_text":"The ferry adds a late run.","credit":"The Mainichi","ref_ids":["https://feed.example/old"]},
        {"index":4,"unit":2,"kind":"link","audio_key":"a41acad1a0662edbccbcc3f5a8009ceec860a5b0b99c65eecd35ab80432d0aac","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Now, one sentence in Japanese.","credit":null,"ref_ids":[]},
        {"index":5,"unit":2,"kind":"pair_japanese","audio_key":"e5ea01a23fcb85fd8e608c5c672ea5c22dfab6b0e581d782242f478e4b1c5900","seconds":1,"gap_after":3,"gain_db":-9,"display_text":"\u30A2\u30A2\u30A2\u30A2","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":6,"unit":2,"kind":"pair_english","audio_key":"fd122bf5949a7327931c8a04814797fe382fce32c8c51e0700d265f83a97890f","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Placeholder sentence 9000001.","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":7,"unit":3,"kind":"link","audio_key":"7066ca494136a3bf3855cf971081242ed337c1ad17889ce8b658917634fb12ed","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"And now, Example Show, from Example Publisher.","credit":null,"ref_ids":[]},
        {"index":8,"unit":3,"kind":"episode","audio_key":"f09aeaf7d56d71b5d63acf506f4988d640b7fc64c439c9b096d18a9d9778b141","seconds":0.6530612244897959,"gap_after":0.5,"gain_db":-9,"display_text":"Example Show: Placeholder episode 1","credit":"Example credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://publisher.example/show","feed_id":"radio-podcast-en"},
        {"index":9,"unit":4,"kind":"sign_off","audio_key":"afb5bc87d198f7f1abc143c212db0333d9456cb903fe555ce2cb464a90373113","seconds":0.5,"gap_after":0,"gain_db":0,"display_text":"This is Lab Radio. That is the end of today\u0027s programme.","credit":null,"ref_ids":[]}
        ]}
        """;

    private const string OmittedOrder = """
        {"programme_id":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"c60ff9ce4501a3a89318c6e66f7ac3ce80cc2629b48f42eecb8a3b6070ac5202","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"This is Lab Radio calling, read by Kokoro, a synthetic voice.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"link","audio_key":"a41acad1a0662edbccbcc3f5a8009ceec860a5b0b99c65eecd35ab80432d0aac","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Now, one sentence in Japanese.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"pair_japanese","audio_key":"e5ea01a23fcb85fd8e608c5c672ea5c22dfab6b0e581d782242f478e4b1c5900","seconds":1,"gap_after":3,"gain_db":-9,"display_text":"\u30A2\u30A2\u30A2\u30A2","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":3,"unit":1,"kind":"pair_english","audio_key":"fd122bf5949a7327931c8a04814797fe382fce32c8c51e0700d265f83a97890f","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"Placeholder sentence 9000001.","credit":"Tatoeba, https://tatoeba.example/en/sentences/show/9000001; audio: \u003Ccontributor\u003E, CC BY 4.0, loudness-normalised; text: CC BY 2.0 FR","ref_ids":["9000001"]},
        {"index":4,"unit":2,"kind":"link","audio_key":"7066ca494136a3bf3855cf971081242ed337c1ad17889ce8b658917634fb12ed","seconds":0.5,"gap_after":0.5,"gain_db":0,"display_text":"And now, Example Show, from Example Publisher.","credit":null,"ref_ids":[]},
        {"index":5,"unit":2,"kind":"episode","audio_key":"f09aeaf7d56d71b5d63acf506f4988d640b7fc64c439c9b096d18a9d9778b141","seconds":0.6530612244897959,"gap_after":0.5,"gain_db":-9,"display_text":"Example Show: Placeholder episode 1","credit":"Example credit line","ref_ids":["https://podcast.example/episodes/1"],"publisher_link":"https://publisher.example/show","feed_id":"radio-podcast-en"},
        {"index":6,"unit":3,"kind":"sign_off","audio_key":"afb5bc87d198f7f1abc143c212db0333d9456cb903fe555ce2cb464a90373113","seconds":0.5,"gap_after":0,"gain_db":0,"display_text":"This is Lab Radio. That is the end of today\u0027s programme.","credit":null,"ref_ids":[]}
        ]}
        """;

    private const string ReadySummary = """
        {"programme_id":"2026-12-15","segments":[{"kind":"news","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"podcast","status":"ready","reason":null,"bulletin_built_at":null}]}
        """;

    private const string FallbackSummary = """
        {"programme_id":"2026-12-15","segments":[{"kind":"news","status":"fallback","reason":"no_items","bulletin_built_at":"2026-12-15T05:45:00+00:00"},{"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"podcast","status":"ready","reason":null,"bulletin_built_at":null}]}
        """;

    private const string OmittedSummary = """
        {"programme_id":"2026-12-15","segments":[{"kind":"news","status":"omitted","reason":"no_items","bulletin_built_at":null},{"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"podcast","status":"ready","reason":null,"bulletin_built_at":null}]}
        """;

    /// <summary>A budget of the loader that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_loaderBudget = TimeSpan.FromSeconds(17);

    /// <summary>The result of the news executor on a day without fresh news.</summary>
    private static readonly SegmentResult s_omittedNews = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    /// <summary>Fresh news beside a last good bulletin: each consumer gets the one ready result, and the fresh item airs.</summary>
    [Fact]
    public async Task Run_FreshNews_GivesEachConsumerOneReadyResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedPairAndEpisodeAsync(rig);
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Ready, null);
        await AssertDayAsync(rig, ReadyOrder, ReadySummary);
    }

    /// <summary>
    /// No fresh news and a last good bulletin of an hour ago: each consumer gets one fallback result with the reason of the news
    /// failure, and the bulletin airs with its own date line.
    /// </summary>
    [Fact]
    public async Task Run_NoFreshNewsAndAStoredBulletin_GivesEachConsumerOneFallbackResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedPairAndEpisodeAsync(rig);
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Fallback, SegmentReason.NoItems);
        await AssertDayAsync(rig, FallbackOrder, FallbackSummary);
    }

    /// <summary>
    /// No fresh news and no last good bulletin: each consumer gets one omitted result with the reason of the news failure, and the
    /// programme airs without news.
    /// </summary>
    [Fact]
    public async Task Run_NoFreshNewsAndNoStoredBulletin_GivesEachConsumerOneOmittedResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedPairAndEpisodeAsync(rig);

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Omitted, SegmentReason.NoItems);
        await AssertDayAsync(rig, OmittedOrder, OmittedSummary);
    }

    /// <summary>
    /// Nothing new: the only item of the feed has aired, and so has that of the last good bulletin of an hour ago. Each consumer gets one
    /// omitted result with the reason of the news failure, and the programme airs without news.
    /// </summary>
    [Fact]
    public async Task Run_EveryItemAndTheStoredBulletinAired_GivesEachConsumerOneOmittedResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedPairAndEpisodeAsync(rig);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        await StateSeed.PlayedItemAsync(rig.Host.StateRoot, "2026-12-14", "https://feed.example/a", ProgrammeRig.Now.AddHours(-20));
        await StateSeed.PlayedItemAsync(rig.Host.StateRoot, "2026-12-14", "https://feed.example/old", ProgrammeRig.Now.AddHours(-20));

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Omitted, SegmentReason.NoItems);
        Assert.Empty(rig.Model.Requests);
        await AssertDayAsync(rig, OmittedOrder, OmittedSummary);
    }

    /// <summary>Fresh news beside a last good bulletin: the loader does not run.</summary>
    [Fact]
    public async Task Run_FreshNews_DoesNotRunTheLoaderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPairAndEpisodeAsync(rig);
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        Assert.DoesNotContain(LoaderId, events.OfType<ExecutorInvokedEvent>().Select(e => e.ExecutorId));
    }

    /// <summary>
    /// The loader fails while it reads the last good bulletin: each consumer gets one omitted result with the reason of the news
    /// failure, the failure gives one log line, and the programme airs without news. A cancellation that comes from neither the run nor
    /// the loader's budget is such a failure too.
    /// </summary>
    /// <param name="cancelled">Whether the failure is a cancellation.</param>
    /// <param name="name">The name of the failure in the log line.</param>
    [Theory]
    [InlineData(false, "InvalidOperationException")]
    [InlineData(true, "OperationCanceledException")]
    public async Task Run_LoaderFails_GivesEachConsumerOneOmittedResultAsync(bool cancelled, string name)
    {
        // Arrange
        Exception failure = cancelled ? new OperationCanceledException() : new InvalidOperationException("store failed");
        StoreLogger logger = new() { OnWarning = () => throw failure };
        using ProgrammeRig rig = await StartAsync(logger);
        await SeedPairAndEpisodeAsync(rig);
        await StoreUnreadableBulletinAsync(rig);

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Omitted, SegmentReason.NoItems);
        Assert.Equal([LoaderLinePrefix + $"failed ({name}).", OmittedLine], LoaderLines(rig));
        await AssertDayAsync(rig, OmittedOrder, OmittedSummary);
    }

    /// <summary>
    /// The loader's budget ends before it has read the last good bulletin: each consumer gets one omitted result with the reason of the
    /// news failure, not the bulletin, the end of the budget gives one log line, and the programme airs without news.
    /// </summary>
    [Fact]
    public async Task Run_LoaderBudgetEnds_GivesEachConsumerOneOmittedResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await SeedPairAndEpisodeAsync(rig);
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));

        // Act
        TimerHold hold = rig.Time.HoldNextTimer(s_loaderBudget);
        Task<IReadOnlyList<WorkflowEvent>> watching = ProgrammeRun.WatchAsync(rig);
        using (hold)
        {
            await WaitForLoaderAsync(hold, watching);
            rig.Time.Advance(s_loaderBudget);
        }

        IReadOnlyList<WorkflowEvent> events = await watching.ConfigureAwait(true);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Omitted, SegmentReason.NoItems);
        Assert.Equal([BudgetLine, OmittedLine], LoaderLines(rig));
        await AssertDayAsync(rig, OmittedOrder, OmittedSummary);
    }

    /// <summary>
    /// The loader's budget ends after the file of the last good bulletin is read and before the result is there: the end of the budget is
    /// seen, with its log line, and each consumer gets one omitted result.
    /// </summary>
    [Fact]
    public async Task Run_LoaderBudgetEndsAfterTheRead_GivesEachConsumerOneOmittedResultAsync()
    {
        // Arrange
        StoreLogger logger = new();
        using ProgrammeRig rig = await StartAsync(logger);
        logger.OnWarning = () => rig.Time.Advance(s_loaderBudget);
        await SeedPairAndEpisodeAsync(rig);
        await StoreUnreadableBulletinAsync(rig);

        // Act
        IReadOnlyList<WorkflowEvent> events = await ProgrammeRun.WatchAsync(rig);

        // Assert
        ProgrammeRun.AssertOneNewsResultPerConsumer(events, SegmentStatus.Omitted, SegmentReason.NoItems);
        Assert.Equal([BudgetLine, OmittedLine], LoaderLines(rig));
        await AssertDayAsync(rig, OmittedOrder, OmittedSummary);
    }

    /// <summary>
    /// Killed at the start of the loader, after the checkpoint of the news step: the next start runs the loader and the steps after it,
    /// not the news step; each consumer gets one news result, and the day is that of a run with no kill.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheLoader_GivesEachConsumerOneFallbackResultAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(adjust: DirectorTestHost.AddDayBlock);
        await SeedPairAndEpisodeAsync(first);
        await StateSeed.BulletinAsync(first.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        using TimerHold kill = await first.KillAtAsync(s_loaderBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert: the running order handles the news result and the two branch results, and refuses none as a second one.
        second.AssertResumed(step: 1);
        Assert.Equal([LoaderId, "pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(second.Host.Logs.Messages, m => m.StartsWith("A second ", StringComparison.Ordinal));
        await AssertDayAsync(second, OfTheBlock(FallbackOrder), OfTheBlock(FallbackSummary), id: "2026-12-15T0700");
    }

    /// <summary>The run is cancelled while the loader works, also when its budget has ended too: no result and no result line.</summary>
    /// <param name="budgetEnded">Whether the loader's budget has ended too.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_RunCancelledInTheLoader_ThrowsWithoutResultAsync(bool budgetEnded)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        LastGoodBulletinExecutor loader = rig.Create<LastGoodBulletinExecutor>(LoaderId);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        TimerHold hold = rig.Time.HoldNextTimer(s_loaderBudget);
        Task<SegmentResult> run = Task.Run(() => loader.HandleAsync(s_omittedNews, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask(), TestContext.Current.CancellationToken);

        // Act
        using (hold)
        {
            await WaitForLoaderAsync(hold, run);
            await runToken.CancelAsync();
            if (budgetEnded)
            {
                rig.Time.Advance(s_loaderBudget);
            }
        }

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(LoaderLines(rig));
    }

    /// <summary>
    /// A failure that is not a cancellation, raised in the loader after the run is cancelled, propagates: no result and no log line.
    /// </summary>
    [Fact]
    public async Task HandleAsync_RunCancelledThenOtherFailureInTheLoader_ThrowsWithoutResultAsync()
    {
        // Arrange
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        InvalidOperationException failure = new("store failed");
        StoreLogger logger = new()
        {
            OnWarning = () =>
            {
                runToken.Cancel();
                throw failure;
            },
        };
        using ProgrammeRig rig = await StartAsync(logger);
        await StoreUnreadableBulletinAsync(rig);

        // Act
        Task<SegmentResult> run = rig.Create<LastGoodBulletinExecutor>(LoaderId)
            .HandleAsync(s_omittedNews, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask();

        // Assert
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => run));
        Assert.Empty(LoaderLines(rig));
    }

    /// <summary>Starts a rig with the loader budget of these tests.</summary>
    /// <param name="logger">The logger of the last-good-bulletin store; null for that of the host.</param>
    /// <param name="adjust">Adjusts the configuration values.</param>
    private static Task<ProgrammeRig> StartAsync(StoreLogger? logger = null, Action<IDictionary<string, string?>>? adjust = null) =>
        ProgrammeRig.StartAsync(
            values =>
            {
                values[ProgrammeSettings.LastGoodBudgetKey] = s_loaderBudget.ToString();
                DirectorTestHost.MakePodcastShowLasting(values);
                adjust?.Invoke(values);
            },
            builder =>
            {
                if (logger is not null)
                {
                    builder.Services.AddSingleton<ILogger<LastGoodBulletinStore>>(logger);
                }
            });

    /// <summary>Waits until the loader has set the timer of its budget; fails when the work ends without it.</summary>
    private static async Task WaitForLoaderAsync(TimerHold hold, Task work)
    {
        Task timer = hold.WaitForTimerAsync();
        Assert.Same(timer, await Task.WhenAny(timer, work).ConfigureAwait(false));
        await timer.ConfigureAwait(false);
    }

    /// <summary>Stores a last good bulletin that is not JSON, so that the store logs a warning after its read.</summary>
    private static async Task StoreUnreadableBulletinAsync(ProgrammeRig rig)
    {
        string path = Path.Combine(rig.Host.StateRoot, "news", "last-good-bulletin.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "not json", TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stores one pair and one episode with its file.</summary>
    private static async Task SeedPairAndEpisodeAsync(ProgrammeRig rig)
    {
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4)]).ConfigureAwait(false);
        await rig.SeedEpisodesAsync(rig.Episode(1, storedFrames: 25)).ConfigureAwait(false);
    }

    /// <summary>The log lines of the loader, in order.</summary>
    private static IEnumerable<string> LoaderLines(ProgrammeRig rig) =>
        rig.Host.Logs.Messages.Where(m =>
            m.StartsWith(LoaderLinePrefix, StringComparison.Ordinal)
            || m.StartsWith(BudgetKey, StringComparison.Ordinal)
            || m.StartsWith(ResultLinePrefix, StringComparison.Ordinal));

    /// <summary>Asserts the text of the running-order file and of the segment-summary file; an expected text has line ends for reading only.</summary>
    private static async Task AssertDayAsync(ProgrammeRig rig, string order, string summary, string id = "2026-12-15")
    {
        string segments = Path.Combine(rig.Host.StateRoot, "programmes", $"{id}.segments.json");
        Assert.Equal(order.ReplaceLineEndings(string.Empty), await rig.OrderTextAsync().ConfigureAwait(false));
        Assert.Equal(summary.ReplaceLineEndings(string.Empty), await File.ReadAllTextAsync(segments, TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    /// <summary>The expected file of the day with the id of its block.</summary>
    private static string OfTheBlock(string file) => file.Replace("""
        "programme_id":"2026-12-15"
        """, """
        "programme_id":"2026-12-15T0700"
        """, StringComparison.Ordinal);

    /// <summary>A logger of the last-good-bulletin store: it runs an action at each warning and drops every line.</summary>
    private sealed class StoreLogger : ILogger<LastGoodBulletinStore>
    {
        /// <summary>Gets or sets the action.</summary>
        public Action OnWarning { get; set; } = () => { };

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.OnWarning();
            }
        }
    }
}
