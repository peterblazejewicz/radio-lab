// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Fetch;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// What the reads of the feeds and the selection step report: the persona that reads the feeds, the one that sorts the items, the one that
/// reads the Japanese headlines and the one that chooses the stories. A failure is that of the persona whose part it was in.
/// </summary>
public sealed class FeedReportTests
{
    private const string Robots = "/robots.txt";
    private const string FeedPath = "/rss";
    private const string FirstHost = "feed.example";
    private const string SecondHost = "news.example";
    private const string PodcastHost = "podcast.example";

    /// <summary>The start of a director whose three feeds are due at once: the podcast feed has its fetch time then.</summary>
    private static readonly DateTimeOffset s_allDue = new(2026, 12, 15, 6, 15, 0, TimeSpan.Zero);

    /// <summary>A document is read: the persona works from the request on and passes on the entries, two of a news feed.</summary>
    [Fact]
    public async Task Read_DocumentIsRead_PassesOnItsEntriesAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(FeedPath, TwoStories());

        // Act
        await FetchAsync(rig);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:00 0", "working 06:00 2", "done 06:00 2"], rig.Newsroom.Of(PersonaId.FeedIntake));
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>The read of a podcast feed is the work of the same persona, with its one episode.</summary>
    [Fact]
    public async Task Read_PodcastFeed_PassesOnItsEntriesAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(feed: FeedRig.Podcast);
        DateTimeOffset preparationStart = FeedRig.Start.AddMinutes(45);

        // Act
        await rig.Etiquette().FetchPodcastFeedAsync(rig.Feed, "2026-12-15T0700", preparationStart, preparationStart.AddDays(1), isAfterRobotsHold: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:00 0", "working 06:00 1", "done 06:00 1"], rig.Newsroom.Of(PersonaId.FeedIntake));
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>A feed that has not changed since its last read is no failure and passes on nothing.</summary>
    [Fact]
    public async Task Read_NotModified_IsDoneWithNothingAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(FeedPath, FeedAnswer.Status(304));

        // Act
        await FetchAsync(rig);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:00 0", "done 06:00 0"], rig.Newsroom.Of(PersonaId.FeedIntake));
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>A due feed that gives no document fails the persona, also when robots.txt is the reason and the feed itself gets no request.</summary>
    /// <param name="fault">What the host does.</param>
    [Theory]
    [InlineData("server error")]
    [InlineData("server error with a hold")]
    [InlineData("no answer")]
    [InlineData("redirect to another host")]
    [InlineData("unreadable document")]
    [InlineData("feed gone")]
    [InlineData("host refuses")]
    [InlineData("robots.txt refused")]
    [InlineData("robots.txt gives a server error")]
    [InlineData("robots.txt disallows the path")]
    public async Task Read_NoDocument_FailsAsync(string fault)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        (string path, FeedAnswer answer) = fault switch
        {
            "server error" => (FeedPath, FeedAnswer.Status(500)),
            "server error with a hold" => (FeedPath, FeedAnswer.Status(503) with { RetryAfter = "7200" }),
            "no answer" => (FeedPath, new FeedAnswer(Abort: true)),
            "redirect to another host" => (FeedPath, FeedAnswer.Redirect("https://other.example/rss")),
            "unreadable document" => (FeedPath, FeedAnswer.Text("not a feed")),
            "feed gone" => (FeedPath, FeedAnswer.Status(410)),
            "host refuses" => (FeedPath, FeedAnswer.Status(403)),
            "robots.txt refused" => (Robots, FeedAnswer.Status(403)),
            "robots.txt gives a server error" => (Robots, FeedAnswer.Status(503)),
            _ => (Robots, FeedAnswer.Text("User-agent: *\nDisallow: /rss\n")),
        };
        rig.Server.Script(path, answer);

        // Act
        await FetchAsync(rig);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:00 0", "failed 06:00 0"], rig.Newsroom.Of(PersonaId.FeedIntake));
        Assert.Equal(path, rig.Server.Requests[^1].Path);
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>A read that is cut while its request is open has failed.</summary>
    [Fact]
    public async Task Read_IsCutDuringTheRequest_FailsAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        TaskCompletionSource never = new();
        rig.Server.Script(FeedPath, TwoStories() with { Hold = never.Task });
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<FeedFetch> read = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, stop.Token);
        await rig.Server.WaitForRequestsAsync(2);

        // Act
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:00 0", "failed 06:00 0"], rig.Newsroom.Of(PersonaId.FeedIntake));
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>
    /// An attempt that ends because no further request may be sent today, or none that would end in time, gives the persona back what it had
    /// before: here the read of three hours ago.
    /// </summary>
    /// <param name="end">What ends the attempt.</param>
    /// <param name="requests">The number of requests that the attempt sent before.</param>
    [Theory]
    [InlineData("cap before robots.txt", 0)]
    [InlineData("cap before the feed", 1)]
    [InlineData("cap at a redirect", 1)]
    [InlineData("too late for robots.txt", 0)]
    [InlineData("too late for the feed", 1)]
    public async Task Read_NoMoreRequestMayBeSent_GivesTheStateBackAsync(string end, int requests)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        rig.Server.Script(FeedPath, TwoStories(), FeedAnswer.Redirect(FeedPath));
        await FetchAsync(rig);
        rig.Time.Advance(TimeSpan.FromHours(3));
        DateTimeOffset now = rig.Time.GetUtcNow();
        FetchState state = await rig.StateAsync();
        (state, DateTimeOffset endBy) = end switch
        {
            "cap before robots.txt" => (state with { RequestCount = 20, RobotsGoodRead = null }, DateTimeOffset.MaxValue),
            "cap before the feed" => (state with { RequestCount = 19, RobotsGoodRead = null }, DateTimeOffset.MaxValue),
            "cap at a redirect" => (state with { RequestCount = 19 }, DateTimeOffset.MaxValue),
            "too late for robots.txt" => (state with { RobotsGoodRead = null }, now.AddSeconds(30)),
            _ => (state with { RobotsGoodRead = null }, now.AddSeconds(60)),
        };
        await rig.Store.WriteAsync(state, TestContext.Current.CancellationToken);
        rig.Server.Script(Robots, FeedAnswer.Text("User-agent: *\nCrawl-delay: 60\n"));

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, endBy, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["done 06:00 2", "working 09:00 2", "done 06:00 2"], rig.Newsroom.Of(PersonaId.FeedIntake).Skip(3));
        Assert.Equal(2 + requests, rig.Server.Requests.Count);
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>A feed that is not due, one of a held host and one whose host stopped earlier get no request, so there is no work to show.</summary>
    /// <param name="reason">Why no request is due.</param>
    [Theory]
    [InlineData("feed not due")]
    [InlineData("host held")]
    [InlineData("host stopped earlier")]
    public async Task Read_NoRequestIsDue_ReportsNothingAsync(string reason)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync();
        DateTimeOffset later = FeedRig.Start.AddMinutes(1);
        FetchState state = FetchState.New(rig.Host, FeedRig.Start, TimeSpan.FromHours(3));
        await rig.Store.WriteAsync(
            reason switch
            {
                "feed not due" => state with { NextFetchAt = later },
                "host held" => state with { BackoffUntil = later },
                _ => state with { StopReason = StopReasons.Http403 },
            },
            TestContext.Current.CancellationToken);

        // Act
        await FetchAsync(rig);

        // Assert
        Assert.Single(rig.Newsroom.Kept);
        Assert.Empty(rig.Server.Requests);
        rig.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// The wait of a feed for the open request of another feed of its host is no work: the persona has ended the first read before the second
    /// one begins.
    /// </summary>
    [Fact]
    public async Task Read_WaitsForAnotherFeedOfTheHost_TheWaitIsNoWorkAsync()
    {
        // Arrange
        const string SecondPath = "/second.xml";
        using FeedRig rig = await FeedRig.StartAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(FeedPath, TwoStories() with { Hold = release.Task });
        rig.Server.Script(SecondPath, TwoStories());
        FetchEtiquette etiquette = rig.Etiquette();
        Task<FeedFetch> first = etiquette.FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(2);

        // Act: the call returns when the second feed waits.
        FeedDefinition other = rig.Feed with { Id = "second-feed", Url = new Uri(rig.Server.BaseUrl, SecondPath) };
        Task<FeedFetch> second = etiquette.FetchNewsFeedAsync(other, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(10));
        release.SetResult();
        await Task.WhenAll(first, second);

        // Assert
        Assert.Equal(
            ["waiting - 0", "working 06:00 0", "working 06:00 2", "done 06:00 2", "working 06:00 2", "working 06:00 4", "done 06:00 4"],
            rig.Newsroom.Of(PersonaId.FeedIntake));
        rig.Newsroom.AssertOthersWaited(PersonaId.FeedIntake);
    }

    /// <summary>
    /// Three feeds are read at the same time. One fails and one ends while the third has no answer yet: the persona works on, and it is failed
    /// only when the last read, a good one, has ended.
    /// </summary>
    [Fact]
    public async Task Reads_OfSeveralFeedsOverlap_WorksUntilTheLastOneEndsAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Script(FirstHost + FeedPath, TwoStories() with { Hold = release.Task });
        server.Script(SecondHost + FeedPath, FeedAnswer.Status(503) with { RetryAfter = "50000" });
        using TrackingTimeProvider time = new(s_allDue);
        using DirectorTestHost host = await StartFeedsAsync(server, time, Directory.CreateTempSubdirectory("labradio-feed-report-").FullName);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(50000), TestContext.Current.CancellationToken);
        await time.WaitForTimerAsync(TimeSpan.FromHours(24), TestContext.Current.CancellationToken);
        IReadOnlyList<string> during = host.Newsroom.Of(PersonaId.FeedIntake);

        // Act
        release.SetResult();
        await time.WaitForTimerAsync(TimeSpan.FromHours(3), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:15 0", "working 06:15 1"], during);
        Assert.Equal(["working 06:15 3", "failed 06:15 3"], host.Newsroom.Of(PersonaId.FeedIntake).Skip(during.Count));
        Assert.Equal([PersonaId.FeedIntake], host.Newsroom.Failed);
        host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// The entries of a good read cannot be written into the store of the feed: the persona is failed. The other feeds are those of hosts that
    /// stopped earlier, so nothing else shows. A damaged store of episodes is no failure of a persona: it is kept as it is, and the log says so.
    /// </summary>
    /// <param name="feedId">The feed.</param>
    /// <param name="feedHost">Its host.</param>
    /// <param name="damaged">Whether the store of the feed is damaged; else its folder cannot be made.</param>
    /// <param name="nextMinutes">The wait of the loop of the feed after the attempt, in minutes.</param>
    /// <param name="last">The state after the attempt.</param>
    [Theory]
    [InlineData("mainichi-en", FirstHost, false, 180, "failed 06:15 10")]
    [InlineData("radio-podcast-en", PodcastHost, false, 30, "failed 06:15 1")]
    [InlineData("radio-podcast-en", PodcastHost, true, 1440, "done 06:15 1")]
    public async Task Read_EntriesAreNotStored_FailsUnlessTheStoreIsDamagedAsync(string feedId, string feedHost, bool damaged, int nextMinutes, string last)
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-feed-report-").FullName;
        StateRootPaths paths = new(stateRoot);
        await StopOtherHostsAsync(paths, feedHost);
        string folder = Path.GetDirectoryName(paths.Items(feedId))!;
        if (damaged)
        {
            Directory.CreateDirectory(folder);
        }

        // A file with the name of the folder stands in its way.
        await File.WriteAllTextAsync(damaged ? paths.EpisodeStore(feedId) : folder, "{", TestContext.Current.CancellationToken);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_allDue);

        // Act
        using DirectorTestHost host = await StartFeedsAsync(server, time, stateRoot);
        await time.WaitForTimerAsync(TimeSpan.FromMinutes(nextMinutes), TestContext.Current.CancellationToken);

        // Assert
        IReadOnlyList<string> states = host.Newsroom.Of(PersonaId.FeedIntake);
        Assert.Equal(["waiting - 0", "working 06:15 0"], states.Take(2));
        Assert.Equal(last, states[^1]);
        Assert.Equal(damaged ? [] : [PersonaId.FeedIntake], host.Newsroom.Failed);
        host.Newsroom.AssertBlock("");
        host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// The fetch state of the host cannot be opened, so it is not known whether the feed is due and no request is sent: the persona waits on,
    /// and the log has the failure.
    /// </summary>
    [Fact]
    public async Task Read_FetchStateCannotBeOpened_ReportsNothingAsync()
    {
        // Arrange
        string stateRoot = Directory.CreateTempSubdirectory("labradio-feed-report-").FullName;
        StateRootPaths paths = new(stateRoot);
        await StopOtherHostsAsync(paths, FirstHost);
        await new FetchStateStore(paths).WriteAsync(FetchState.New(FirstHost, s_allDue, TimeSpan.FromHours(3)), TestContext.Current.CancellationToken);
        using FileStream held = new(paths.HostState(FirstHost), FileMode.Open, FileAccess.Read, FileShare.None);
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using TrackingTimeProvider time = new(s_allDue);

        // Act
        using DirectorTestHost host = await StartFeedsAsync(server, time, stateRoot);
        await time.WaitForTimerAsync(TimeSpan.FromHours(3), TestContext.Current.CancellationToken);

        // The host deletes its state root at the end, so the file is free before that.
        await held.DisposeAsync();

        // Assert
        Assert.Equal(["waiting - 0"], host.Newsroom.Of(PersonaId.FeedIntake));
        Assert.Contains(host.Logs.Messages, m => m.StartsWith("Feed source attempt failed (IOException)", StringComparison.Ordinal));
        Assert.Empty(server.Requests);
        host.Newsroom.AssertNoFetchedText();
    }

    /// <summary>
    /// A whole preparation after one of the three news feeds could not be read: only the persona that reads the feeds is failed. The
    /// preparation leaves it as it was, also while it downloads an episode from a host whose robots.txt it reads.
    /// </summary>
    [Fact]
    public async Task Preparation_OneFeedCannotBeRead_OnlyFeedIntakeFailsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Services.AddHttpClient(FetchEtiquette.HttpClientName).AddHttpMessageHandler(() => new SecondFeedFails()));
        IReadOnlyList<string> before = rig.Changes.Of(PersonaId.FeedIntake);

        // Act
        await rig.PrepareAsync();

        // Assert
        Assert.Equal(["waiting - 0", "working 06:45 0"], before.Take(2));
        Assert.Equal("failed 06:45 9", before[^1]);
        Assert.Equal(before, rig.Changes.Of(PersonaId.FeedIntake));
        Assert.Equal([PersonaId.FeedIntake], rig.Changes.Failed);
        Assert.NotEmpty(rig.Programme.Enclosures.Requests);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// The selection of the recorded run: the items are sorted once for the first feed and once for the headlines; whether the feed may be
    /// used, its stories and the headlines in the places left are each work of the choice; the headlines are read once.
    /// </summary>
    [Fact]
    public async Task Selection_StoriesAndHeadlines_EachPersonaPassesOnItsOwnAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();

        // Act
        await SelectAsync(rig.Programme);

        // Assert
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 3", "done 06:45 3", "working 06:45 3", "working 06:45 6", "done 06:45 6"], rig.Changes.Of(PersonaId.ItemFilter));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 4", "done 06:45 4"], rig.Changes.Of(PersonaId.JapaneseHeadlines));
        Assert.Equal(
            ["waiting - 0", "working 06:45 0", "done 06:45 0", "working 06:45 0", "working 06:45 3", "done 06:45 3", "working 06:45 3", "working 06:45 5", "done 06:45 5"],
            rig.Changes.Of(PersonaId.StoryChoice));
        Assert.Empty(rig.Changes.Failed);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>When the first news feed is not chosen, here because its host stopped, no headline is read and the reader of the headlines waits.</summary>
    [Fact]
    public async Task Selection_FirstFeedIsNotChosen_JapaneseHeadlinesWaitsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        FetchStateStore states = rig.Programme.Services.GetRequiredService<FetchStateStore>();
        FetchState state = (await states.ReadAsync(FirstHost, TestContext.Current.CancellationToken))!;
        await states.WriteAsync(state with { StopReason = StopReasons.Http403 }, TestContext.Current.CancellationToken);

        // Act
        SelectedItems selected = await SelectAsync(rig.Programme);

        // Assert
        Assert.Equal("nippon-en", selected.FeedId);
        Assert.Equal(["waiting - 0"], rig.Changes.Of(PersonaId.JapaneseHeadlines));
        Assert.Equal(["waiting - 0", "working 06:45 0", "working 06:45 1", "done 06:45 1"], rig.Changes.Of(PersonaId.ItemFilter));
        Assert.Equal("done 06:45 1", rig.Changes.Of(PersonaId.StoryChoice)[^1]);
        Assert.Empty(rig.Changes.Failed);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// Without a Japanese feed the reader of the headlines waits. The other two are done, also when no feed has an item and they pass on nothing.
    /// </summary>
    /// <param name="stored">Whether the first news feed has an item.</param>
    /// <param name="last">The state of the other two after the step.</param>
    [Theory]
    [InlineData(true, "done 06:45 1")]
    [InlineData(false, "done 06:45 0")]
    public async Task Selection_NoJapaneseFeed_JapaneseHeadlinesWaitsAsync(bool stored, string last)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        if (stored)
        {
            await rig.StoreAsync(NewsroomRig.Story(FirstHost, "1", "Hall opens"));
        }

        // Act
        await SelectAsync(rig);

        // Assert
        NewsroomChanges changes = rig.Host.Newsroom;
        Assert.Equal(["waiting - 0"], changes.Of(PersonaId.JapaneseHeadlines));
        Assert.Equal(last, changes.Of(PersonaId.ItemFilter)[^1]);
        Assert.Equal(last, changes.Of(PersonaId.StoryChoice)[^1]);
        Assert.Empty(changes.Failed);
        changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A file of the state root that cannot be opened fails the persona whose part reads it, and no other. A fault in the work on the
    /// headlines leaves the three English stories.
    /// </summary>
    /// <param name="file">The file that another handle holds.</param>
    /// <param name="failed">The persona that reads it.</param>
    /// <param name="stories">The number of English stories.</param>
    /// <param name="itemFilter">The persona that sorts the items, after the step.</param>
    /// <param name="japaneseHeadlines">The persona that reads the headlines, after the step.</param>
    /// <param name="storyChoice">The persona that chooses, after the step.</param>
    [Theory]
    [InlineData("hosts/feed.example.json", PersonaId.StoryChoice, 0, "waiting - 0", "waiting - 0", "failed 06:45 0")]
    [InlineData("mainichi-en/items.json", PersonaId.ItemFilter, 0, "failed 06:45 0", "waiting - 0", "done 06:45 0")]
    [InlineData("mainichi-ja/items.json", PersonaId.JapaneseHeadlines, 3, "done 06:45 3", "failed 06:45 0", "done 06:45 3")]
    [InlineData("nippon-en/items.json", PersonaId.StoryChoice, 3, "done 06:45 6", "done 06:45 4", "failed 06:45 3")]
    public async Task Selection_FileCannotBeOpened_FailsThePersonaThatReadsItAsync(string file, PersonaId failed, int stories, string itemFilter, string japaneseHeadlines, string storyChoice)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        using FileStream held = new(Path.Combine(rig.Programme.Host.StateRoot, "source", file), FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        SelectedItems selected = await SelectAsync(rig.Programme);

        // Assert
        Assert.Equal(stories, selected.Items.Count);
        Assert.Equal([failed], rig.Changes.Failed);
        Assert.Equal(itemFilter, rig.Changes.Of(PersonaId.ItemFilter)[^1]);
        Assert.Equal(japaneseHeadlines, rig.Changes.Of(PersonaId.JapaneseHeadlines)[^1]);
        Assert.Equal(storyChoice, rig.Changes.Of(PersonaId.StoryChoice)[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>
    /// A fault in the sorting of the headlines is that of the persona that sorts, not of the one that read them; the English stories stay. The
    /// step runs two days after the first date there is, so the age limit of the headlines, three days here, leaves the range of dates.
    /// </summary>
    [Fact]
    public async Task Selection_SortingOfTheHeadlinesFails_FailsItemFilterAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Configuration[FeedListSettings.Key(3, FeedListSettings.MaxItemAgeField)] = "3.00:00:00");
        SelectExecutor select = ActivatorUtilities.CreateInstance<SelectExecutor>(rig.Programme.Services, ProgrammeWorkflow.SelectId, new FakeTimeProvider(DateTimeOffset.MinValue.AddDays(2)));

        // Act
        SelectedItems selected = await select.HandleAsync(ProgrammeRig.Window(), new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(4, selected.Items.Count);
        Assert.Equal([PersonaId.ItemFilter], rig.Changes.Failed);
        Assert.Equal("failed 06:45 4", rig.Changes.Of(PersonaId.ItemFilter)[^1]);
        Assert.Equal("done 06:45 4", rig.Changes.Of(PersonaId.JapaneseHeadlines)[^1]);
        Assert.Equal("done 06:45 4", rig.Changes.Of(PersonaId.StoryChoice)[^1]);
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>A step that the time limit of the preparation ends fails the persona that works then.</summary>
    [Fact]
    public async Task Selection_IsCut_FailsThePersonaThatWorksAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        SelectExecutor select = ActivatorUtilities.CreateInstance<SelectExecutor>(rig.Programme.Services, ProgrammeWorkflow.SelectId, new EndingClock(limit));

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => select.HandleAsync(ProgrammeRig.Window(), new FakeWorkflowContext(), limit.Token).AsTask());

        // Assert
        Assert.Equal([PersonaId.StoryChoice], rig.Changes.Failed);
        Assert.Equal(["waiting - 0", "working 06:45 0", "failed 06:45 0"], rig.Changes.Of(PersonaId.StoryChoice));
        rig.Changes.AssertNoFetchedText();
    }

    /// <summary>A document with two entries whose texts hold the marker.</summary>
    private static FeedAnswer TwoStories() => FeedAnswer.Text(FeedBodies.News(NewsroomRig.Story(FirstHost, "1", "Hall opens"), NewsroomRig.Story(FirstHost, "2", "Park closes")));

    private static Task<FeedFetch> FetchAsync(FeedRig rig) => rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

    /// <summary>
    /// Starts a director that reads the two news feeds and the podcast feed of the test feed list, each on its own host and at the path of its
    /// fixture. The document of a news feed has 10 entries that can be read, two of them with the same id, and that of the podcast feed one. The
    /// intervals have no jitter.
    /// </summary>
    private static Task<DirectorTestHost> StartFeedsAsync(FakeFeedServer server, TrackingTimeProvider time, string stateRoot)
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(stateRoot, new Uri("http://127.0.0.1:18081/"));
        values[FeedListSettings.Key(FeedRig.Podcast, FeedListSettings.UrlField)] = "https://" + PodcastHost + FakeFeedServer.PodcastPath;
        values[ProgrammeSettings.OnAirStartKey] = "07:00";
        DirectorTestHost.MakePodcastShowLasting(values);
        return DirectorTestHost.StartAsync(values, new FakeAudioPlayer(), time, builder =>
        {
            server.PinFeedClient(builder.Services);
            server.RouteFeedClient(builder.Services);
            builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<FetchEtiquetteRegistry>(services, new FixedRandom(0.5)));
            builder.Services.AddFeedSourceService();
        });
    }

    /// <summary>Writes a fetch state of the hosts of the other feeds that stops them, so only the feed of the given host is read.</summary>
    private static async Task StopOtherHostsAsync(StateRootPaths paths, string feedHost)
    {
        FetchStateStore hosts = new(paths);
        foreach (string stopped in new[] { FirstHost, SecondHost, PodcastHost }.Where(h => h != feedHost))
        {
            await hosts.WriteAsync(FetchState.New(stopped, s_allDue, TimeSpan.FromHours(3)) with { StopReason = StopReasons.Http403 }, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private static Task<SelectedItems> SelectAsync(ProgrammeRig rig) =>
        rig.Create<SelectExecutor>(ProgrammeWorkflow.SelectId).HandleAsync(ProgrammeRig.Window(), new FakeWorkflowContext(), TestContext.Current.CancellationToken).AsTask();

    /// <summary>A clock that ends the time limit when the choice of the stories begins: that is where the step reads it.</summary>
    private sealed class EndingClock(CancellationTokenSource limit) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            limit.Cancel();
            return ProgrammeRig.Now;
        }
    }

    /// <summary>Answers each request for the second news feed itself, with an error and a hold as long as the interval of the feed.</summary>
    private sealed class SecondFeedFails : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { Host: SecondHost, AbsolutePath: FeedPath })
            {
                return base.SendAsync(request, cancellationToken);
            }

            HttpResponseMessage error = new(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
            error.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(12));
            return Task.FromResult(error);
        }
    }
}
