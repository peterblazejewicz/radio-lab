// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Workflow;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// The failures of the writer through the whole workflow. A writer that is not ready before the first item gives the last good bulletin;
/// a call that fails later drops its item only. Every run writes a running order, gives each consumer of the news exactly one news
/// result and has no workflow error.
/// </summary>
public sealed class WriterFailureTests
{
    private const string FirstItem = "https://feed.example/a";
    private const string SecondItem = "https://feed.example/b";
    private const string ThirdItem = "https://feed.example/c";
    private const string FourthItem = "https://feed.example/d";
    private const string StoredItem = "https://feed.example/old";
    private const string LoaderId = "last-good-bulletin";
    private const string NotReadyLinePrefix = "Writer not ready within LabRadio:Writer:HealthWait ";
    private const string WrongToken = "a-wrong-token-of-sufficient-length-0123456789";
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// A writer host that refuses the connection gives the last good bulletin when the health wait ends. The wait is one poll interval
    /// here, because a refused connection can take seconds of real time.
    /// </summary>
    [Fact]
    public async Task Run_WriterHostDownBeforeTheFirstItem_AirsTheLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(values =>
        {
            values[WriterClientSettings.BaseUrlKey] = FakeSpeechServer.ClosedPortUrl().ToString();
            values[WriterClientSettings.HealthWaitKey] = "00:00:02";
        });

        // Act
        Task<IReadOnlyList<WorkflowEvent>> running = ProgrammeRun.WatchAsync(rig);
        await AdvanceTimerAsync(rig, s_poll, running);
        IReadOnlyList<WorkflowEvent> run = await running.ConfigureAwait(true);

        // Assert
        await AssertLastGoodBulletinAsync(rig, run);
        Assert.Contains(NotReadyLinePrefix + "(2 polls): writer host unreachable, model server unknown.", rig.Host.Logs.Messages);
    }

    /// <summary>A writer host that is lost after two items costs the later items: each is tried twice, and the two items air.</summary>
    [Fact]
    public async Task Run_WriterHostLostAfterTwoItems_AirsTheTwoItemsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("c", "Park opens"), ProgrammeRig.Item("d", "Pool opens"));
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("The dock opens."), WriterStep.Abort, WriterStep.Abort, WriterStep.Abort, WriterStep.Abort);

        // Act
        Task<IReadOnlyList<WorkflowEvent>> running = ProgrammeRun.WatchAsync(rig);
        await AdvanceTimerAsync(rig, s_retryDelay, running);
        await AdvanceTimerAsync(rig, s_retryDelay, running);
        IReadOnlyList<WorkflowEvent> run = await running.ConfigureAwait(true);

        // Assert
        await AssertFreshNewsAsync(rig, run, FirstItem, SecondItem);
        Assert.Equal(["Hall opens", "Dock opens", "Park opens", "Park opens", "Pool opens", "Pool opens"], rig.Model.Requests.Select(r => r.Title));
        Assert.Equal([Dropped(ThirdItem, "HttpRequestException"), Dropped(FourthItem, "HttpRequestException")], Drops(rig));
    }

    /// <summary>A model server that is down behind a ready writer host gives the last good bulletin, with no call to the writer.</summary>
    [Fact]
    public async Task Run_ModelServerDownBehindTheWriterHost_AirsTheLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Model.HealthBody = """{"model_server":"unreachable"}""";

        // Act
        IReadOnlyList<WorkflowEvent> run = await WatchForTheHealthWaitAsync(rig);

        // Assert
        await AssertLastGoodBulletinAsync(rig, run);
        Assert.Empty(rig.Model.Requests);
        Assert.Contains(NotReadyLinePrefix + "(31 polls): writer host ready, model server unreachable.", rig.Host.Logs.Messages);
    }

    /// <summary>A call and its retry that both end at the call timeout drop the item; the next item airs.</summary>
    [Fact]
    public async Task Run_CallAndRetryTimeOut_DropsThatItemOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        rig.Model.Script(WriterStep.Hang, WriterStep.Hang, WriterStep.Reply("The dock opens."));

        // Act
        Task<IReadOnlyList<WorkflowEvent>> running = ProgrammeRun.WatchAsync(rig);
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(s_callTimeout);
        await AdvanceTimerAsync(rig, s_retryDelay, running);
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(s_callTimeout);
        IReadOnlyList<WorkflowEvent> run = await running.ConfigureAwait(true);

        // Assert
        await AssertFreshNewsAsync(rig, run, SecondItem);
        Assert.Equal(["Hall opens", "Hall opens", "Dock opens"], rig.Model.Requests.Select(r => r.Title));
        Assert.Equal([Dropped(FirstItem, "TaskCanceledException")], Drops(rig));
    }

    /// <summary>A writer host that refuses the director's token gives the last good bulletin after the whole health wait.</summary>
    [Fact]
    public async Task Run_WriterHostRefusesTheToken_AirsTheLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync(configure: builder =>
            builder.Services.AddHttpClient(WriterClient.HttpClientName).AddHttpMessageHandler(() => new WrongTokenHandler()));

        // Act
        IReadOnlyList<WorkflowEvent> run = await WatchForTheHealthWaitAsync(rig);

        // Assert
        await AssertLastGoodBulletinAsync(rig, run);
        Assert.Empty(rig.Model.Requests);
        Assert.Contains(NotReadyLinePrefix + "(31 polls): writer host not_ready, model server unknown.", rig.Host.Logs.Messages);
    }

    /// <summary>
    /// A typed error, an unreadable reply, a reply with reasoning (a typed error of the writer host), a token that is refused after the
    /// health wait and a reply under another key drop the item after one call; the next item airs.
    /// </summary>
    /// <param name="failure">What the writer host does with the first item.</param>
    /// <param name="logged">The failure in the log line of the drop.</param>
    [Theory]
    [InlineData("typed error", "model_error")]
    [InlineData("unreadable reply", "invalid_reply")]
    [InlineData("reasoning", "reasoning")]
    [InlineData("refused token", "a2a_InternalError")]
    [InlineData("other key", "invalid_reply")]
    public async Task Run_FirstCallFails_DropsThatItemOnlyAsync(string failure, string logged)
    {
        // Arrange
        using ProgrammeRig rig = await StartAsync();
        WriterStep step = failure switch
        {
            "typed error" => WriterStep.TypedError(WriteErrorCode.ModelError),
            "unreadable reply" => WriterStep.Answer(200, "not json"),
            "reasoning" => WriterStep.TypedError(WriteErrorCode.Reasoning),
            "refused token" => WriterStep.Answer(401),
            "other key" => WriterStep.OtherKey,
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Not a failure of the writer."),
        };
        rig.Model.Script(step, WriterStep.Reply("The dock opens."));

        // Act
        IReadOnlyList<WorkflowEvent> run = await ProgrammeRun.WatchAsync(rig);

        // Assert
        await AssertFreshNewsAsync(rig, run, SecondItem);
        Assert.Equal(["Hall opens", "Dock opens"], rig.Model.Requests.Select(r => r.Title));
        Assert.Equal([Dropped(FirstItem, logged)], Drops(rig));
    }

    /// <summary>Starts a rig with two news items, the content of the other segments and a stored last good bulletin.</summary>
    private static async Task<ProgrammeRig> StartAsync(Action<IDictionary<string, string?>>? adjust = null, Action<WebApplicationBuilder>? configure = null)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting + adjust, configure).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        await rig.StoreAsync(ProgrammeRig.Item("b", "Dock opens")).ConfigureAwait(false);
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1)).ConfigureAwait(false);
        return rig;
    }

    /// <summary>Watches a run whose writer stays not ready for the health wait of 60 s.</summary>
    private static async Task<IReadOnlyList<WorkflowEvent>> WatchForTheHealthWaitAsync(ProgrammeRig rig)
    {
        Task<IReadOnlyList<WorkflowEvent>> running = ProgrammeRun.WatchAsync(rig);
        for (int poll = 1; poll <= 30; poll++)
        {
            await AdvanceTimerAsync(rig, s_poll, running).ConfigureAwait(false);
        }

        return await running.ConfigureAwait(false);
    }

    /// <summary>Takes the next timer with this due time and advances the clock by it; fails when the run ends before it creates one.</summary>
    private static async Task AdvanceTimerAsync(ProgrammeRig rig, TimeSpan dueTime, Task running)
    {
        Task timer = rig.Time.WaitForTimerAsync(dueTime);
        if (await Task.WhenAny(timer, running).ConfigureAwait(false) == running)
        {
            await running.ConfigureAwait(false);
            Assert.Fail("The run ended before its next timer.");
        }

        await timer.ConfigureAwait(false);
        rig.Time.Advance(dueTime);
    }

    /// <summary>The news executor omitted the news as <c>writer_unavailable</c>, and the last good bulletin is in the running order.</summary>
    private static Task AssertLastGoodBulletinAsync(ProgrammeRig rig, IReadOnlyList<WorkflowEvent> run)
    {
        SegmentResult omitted = Assert.IsType<SegmentResult>(Assert.Single(run.OfType<ExecutorInvokedEvent>(), e => e.ExecutorId == LoaderId).Data);
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.WriterUnavailable), (omitted.Status, omitted.Reason));
        return AssertAiredAsync(rig, run, SegmentStatus.Fallback, SegmentReason.WriterUnavailable, StoredItem);
    }

    /// <summary>The news is fresh and holds these items, and the loader of the last good bulletin did not run.</summary>
    private static Task AssertFreshNewsAsync(ProgrammeRig rig, IReadOnlyList<WorkflowEvent> run, params string[] items)
    {
        Assert.DoesNotContain(run.OfType<ExecutorInvokedEvent>(), e => e.ExecutorId == LoaderId);
        return AssertAiredAsync(rig, run, SegmentStatus.Ready, null, items);
    }

    /// <summary>
    /// The pairs, the podcast and the running order each got one news result with this status and reason, and the running order was
    /// written with these news items.
    /// </summary>
    private static async Task AssertAiredAsync(ProgrammeRig rig, IReadOnlyList<WorkflowEvent> run, SegmentStatus status, SegmentReason? reason, params string[] items)
    {
        ProgrammeRun.AssertOneNewsResultPerConsumer(run, status, reason);
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), Assert.Single(run.OfType<WorkflowOutputEvent>()).Data);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.NotNull(order);
        Assert.Equal(items, order.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
    }

    private static string Dropped(string itemId, string failure) => $"Item {itemId} dropped: writer error {failure}.";

    private static IEnumerable<string> Drops(ProgrammeRig rig) => rig.Host.Logs.Messages.Where(m => m.Contains(" dropped: ", StringComparison.Ordinal));

    /// <summary>Sends each request with a token that the writer host does not have.</summary>
    private sealed class WrongTokenHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", WrongToken);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
