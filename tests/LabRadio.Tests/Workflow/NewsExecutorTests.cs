// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Configuration;
using LabRadio.Writer.Host.Model;
using LabRadio.Writer.Host.Replay;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for the news executor.</summary>
public sealed class NewsExecutorTests
{
    private const string NewsExecutorId = "news";

    /// <summary>The replay key of <c>Title: Hall opens</c>.</summary>
    private const string HallKey = "7a97c5106116e30151bca9ca4786ac89c1339b210f46d62e188a9a7a42a172d2";

    private const string LoaderId = "last-good-bulletin";
    private const string DateLineText = "Here is the news from Japan of Tuesday, December fifteenth.";
    private const string AttributionText = "From The Mainichi.";
    private const string NipponAttributionText = "From nippon.com.";
    private const string PhraseText = "From Japanese headlines of The Mainichi, translated by a language model.";
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);

    /// <summary>Eight passing items give at most 5 items, under 60 s summed.</summary>
    [Fact]
    [Skill("build_bulletin", typeof(NewsExecutor))]
    public async Task HandleAsync_EightPassingItems_KeepsFiveItemsUnderSixtySecondsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FeedItem[] items = [.. Enumerable.Range(1, 8).Select(i => ProgrammeRig.Item($"i{i}", $"Hall number {i} opens"))];
        rig.Model.Script([.. Enumerable.Range(1, 8).Select(i => ModelStep.Reply($"A hall opens, number {i}."))]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems(items, DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Null(result.Reason);
        Assert.Equal([EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.NewsItem], result.Entries.Select(e => e.Kind));
        Assert.Equal(["https://feed.example/i1"], result.Entries[2].RefIds);
        Assert.Equal("The Mainichi", result.Entries[2].Credit);
        Assert.Equal(5, rig.Model.Requests.Count);
        BulletinInvariant.Holds(result.Entries, s_gap);
    }

    /// <summary>
    /// A block without news gives its one result at once: no budget starts, no host is asked, not even for its health, and no persona
    /// works. That holds also when speech is not ready.
    /// </summary>
    /// <param name="speechReady">Whether the speech host was ready.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_BlockWithoutNews_IsNotPlannedAtOnceAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[ProgrammeSettings.NewsBudgetKey] = "00:09:31");
        PrepareProgramme window = ProgrammeRig.Window(speechReady);
        window = window with { Block = window.Block with { News = false } };
        SelectedItems items = new([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(items, new FakeWorkflowContext(window), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NotPlanned), (result.Kind, result.Status, result.Reason));
        Assert.Empty(result.Entries);
        Assert.Empty(rig.Model.HealthRequests);
        Assert.Empty(rig.Model.Requests);
        Assert.Empty(rig.Speech.Calls);
        Assert.False(rig.Time.HasTimer(new TimeSpan(0, 9, 31)));
        rig.Host.Newsroom.AssertOthersWaited();
    }

    /// <summary>A gate drop is not retried and appends its gate result; a reasoning reply drops the item with no gate result.</summary>
    [Fact]
    public async Task HandleAsync_GateDropAndReasoningReply_DropBothWithOneGateRowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FeedItem[] items = [ProgrammeRig.Item("a", "Halls open"), ProgrammeRig.Item("b", "Docks open"), ProgrammeRig.Item("c", "Parks open")];
        rig.Model.Script(
            ModelStep.Reply("Kawa opened 9 halls."),
            ModelStep.Reply("Docks open today.", reasoning: "I should restate it."),
            ModelStep.Reply("The parks are open."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems(items, DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["https://feed.example/c"], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
        Assert.Equal(3, rig.Model.Requests.Count);
        IReadOnlyList<GateResult> rows = rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows;
        Assert.Equal(2, rows.Count);
        GateResult drop = Assert.Single(rows, r => r.ItemId == "https://feed.example/a");
        Assert.Equal(new GateResult("https://feed.example/a", GateVerdict.Drop, GateRule.Number, "9", 0, "2026-12-15", "mainichi-en", ProgrammeRig.Now), drop);
        Assert.DoesNotContain(rows, r => r.ItemId == "https://feed.example/b");
    }

    /// <summary>The item that brings the sum to 60 s or more is discarded, and the loop stops.</summary>
    [Fact]
    public async Task HandleAsync_ItemReachingSixtySeconds_IsDiscardedAndStopsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Seconds = 12;
        FeedItem[] items = [.. Enumerable.Range(1, 5).Select(i => ProgrammeRig.Item($"i{i}", $"Hall number {i} opens"))];
        rig.Model.Script([.. Enumerable.Range(1, 5).Select(i => ModelStep.Reply($"A hall opens, number {i}."))]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems(items, DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, result.Entries.Count(e => e.Kind == EntryKind.NewsItem));
        Assert.Equal(3, rig.Model.Requests.Count);
        Assert.Equal(5, rig.Speech.Calls.Count);
        BulletinInvariant.Holds(result.Entries, s_gap);
    }

    /// <summary>
    /// The date line and the attribution are rendered with <c>speak</c> on the first pass and counted; <c>speak</c> runs one call
    /// at a time in entry order; the continuity texts go into the phrase index.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FirstPass_RendersDateLineAndAttributionFirstAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The dock opens."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", "The dock opens."], rig.Speech.Calls.Select(c => c.Text));
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", "The dock opens."], result.Entries.Select(e => e.DisplayText));
        Assert.All(result.Entries, e => Assert.Equal(0.5, e.Seconds));
        PhraseIndex phrases = rig.Services.GetRequiredService<PhraseIndex>();
        Assert.NotNull(await phrases.LookupAsync(DateLineText, TestContext.Current.CancellationToken));
        Assert.NotNull(await phrases.LookupAsync(AttributionText, TestContext.Current.CancellationToken));
    }

    /// <summary>A scheduled run that ends ready stores the last good bulletin, its build time the run's end.</summary>
    [Fact]
    public async Task HandleAsync_ReadyRun_StoresTheLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // The first writer call gets no response, so the run waits Writer:RetryDelay (1 s) on the fake clock and ends 1 s after its start.
        rig.Model.Script(ModelStep.Abort, ModelStep.Reply("The hall opens."));

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken).AsTask();
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        LastGoodBulletin? stored = await rig.Services.GetRequiredService<LastGoodBulletinStore>().ReadAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(ProgrammeRig.Now.AddSeconds(1), stored.BuildTime);
        Assert.Equal("2026-12-15", stored.ProgrammeId);
        Assert.Equal(DateLineText, stored.DateLine);
        Assert.Equal("The Mainichi", stored.Source);
        Assert.Equal(["The hall opens."], stored.EnglishText);
        Assert.Equal(["https://feed.example/a"], stored.RefIds);
        Assert.Equal(result.Entries.Select(e => e.AudioKey), stored.Entries.Select(e => e.AudioKey));
    }

    /// <summary>The gate's source is the title only: a number or a name from the lead, used by the writer, drops the item.</summary>
    /// <param name="reply">The writer text.</param>
    /// <param name="rule">The expected rule.</param>
    [Theory]
    [InlineData("The ferry adds a run at 9 p.m.", GateRule.Number)]
    [InlineData("A Kobe ferry adds a run.", GateRule.Name)]
    public async Task HandleAsync_WriterUsesTheLead_DropsAtTheGateAsync(string reply, GateRule rule)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply(reply));
        FeedItem item = ProgrammeRig.Item("a", "Ferry adds a run", "KOBE -- The ferry adds a run at 9 p.m. from next month.");

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([item], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.AllItemsDropped, result.Reason);
        GateResult row = Assert.Single(rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows);
        Assert.Equal(rule, row.Rule);
    }

    /// <summary>A failed item <c>speak</c> or a failed item download drops the item.</summary>
    [Fact]
    public async Task HandleAsync_ItemSpeakOrDownloadFails_DropsTheItemAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The dock opens."), ModelStep.Reply("The park opens."));
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));
        rig.Speech.ScriptAudio(AudioBehaviour.Valid, AudioBehaviour.Valid, AudioBehaviour.ServerError, AudioBehaviour.ServerError);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens"), ProgrammeRig.Item("c", "Park opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["https://feed.example/c"], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
    }

    /// <summary>
    /// An item reply whose seconds are 0, or above the segment limit of 60 s, drops the item like a failed <c>speak</c>: its
    /// audio is not downloaded, the next item is tried and its gate row stays.
    /// </summary>
    /// <param name="seconds">The seconds of the item reply.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(60.001)]
    public async Task HandleAsync_ItemReplySecondsOutOfRange_DropsTheItemAsync(double seconds)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The dock opens."));
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.SuccessWithRawSeconds(seconds), SpeechStep.Success);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["https://feed.example/b"], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
        Assert.Equal(4, rig.Speech.Calls.Count);
        Assert.Equal(3, rig.Speech.AudioRequests);
        IReadOnlyList<GateResult> rows = rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows;
        Assert.Contains(rows, r => r.ItemId == "https://feed.example/a" && r.Verdict == GateVerdict.Pass);
    }

    /// <summary>
    /// A date-line or attribution reply above the segment limit of 60 s ends fresh news with <c>continuity_failed</c> and leaves
    /// that text out of the phrase index; the news is omitted.
    /// </summary>
    /// <param name="successesBefore">The successful <c>speak</c> calls before the rejected one.</param>
    /// <param name="text">The text of the rejected reply.</param>
    [Theory]
    [InlineData(0, DateLineText)]
    [InlineData(1, AttributionText)]
    public async Task HandleAsync_ContinuityReplyAboveSegmentLimit_EndsContinuityFailedWithoutPhraseAsync(int successesBefore, string text)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        rig.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, successesBefore), SpeechStep.SuccessWithRawSeconds(60.001)]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentReason.ContinuityFailed, result.Reason);
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(successesBefore + 1, rig.Speech.Calls.Count);
        Assert.Null(await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(text, TestContext.Current.CancellationToken));
    }

    /// <summary>A failed item download is retried once, with no second <c>speak</c>.</summary>
    [Fact]
    public async Task HandleAsync_ItemDownloadFailsOnce_RetriesTheDownloadWithoutASecondSpeakAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        rig.Speech.ScriptAudio(AudioBehaviour.Valid, AudioBehaviour.Valid, AudioBehaviour.ServerError, AudioBehaviour.Valid);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(3, rig.Speech.Calls.Count);
        Assert.Equal(4, rig.Speech.AudioRequests);
    }

    /// <summary>Each fresh-news failure ends with exactly one omitted result and its reason.</summary>
    [Fact]
    public async Task HandleAsync_FreshNewsFailures_EndOmittedWithTheirReasonsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));
        rig.Model.Script(ModelStep.Reply("Kawa opened 9 halls."), ModelStep.Reply("The hall opens."));
        NewsExecutor news = rig.Create<NewsExecutor>(NewsExecutorId);
        SelectedItems one = new([ProgrammeRig.Item("a", "Halls open")], DirectorTestHost.MainichiFeedId);

        // Act
        SegmentResult speechDown = await news.HandleAsync(one, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)), TestContext.Current.CancellationToken);
        SegmentResult noItems = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([], null), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);
        SegmentResult dropped = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(one, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);
        SegmentResult continuity = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(one, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.SpeechUnavailable, []), speechDown with { Entries = [] });
        Assert.Empty(speechDown.Entries);
        Assert.Equal(SegmentReason.NoItems, noItems.Reason);
        Assert.Equal(SegmentReason.AllItemsDropped, dropped.Reason);
        Assert.Equal(SegmentReason.ContinuityFailed, continuity.Reason);
        Assert.All([speechDown, noItems, dropped, continuity], r => Assert.Equal(SegmentStatus.Omitted, r.Status));
    }

    /// <summary>A model server that never answers health ends as <c>writer_unavailable</c>.</summary>
    [Fact]
    public async Task HandleAsync_WriterNeverHealthy_EndsWriterUnavailableAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.ScriptHealth([.. Enumerable.Repeat(503, 100)]);

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask();
        for (int poll = 1; poll <= 30; poll++)
        {
            await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(2));
        }

        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(SegmentReason.WriterUnavailable, result.Reason);
        Assert.Equal(31, rig.Model.HealthRequests.Count);
        Assert.Empty(rig.Model.Requests);
    }

    /// <summary>
    /// An executor failure goes through the loader of the last good bulletin too: with a fresh stored bulletin the news executor ends
    /// omitted, reason <c>executor_failed</c>, and the loader gives the fallback with that reason and the stored entries. The workflow state
    /// fails for the news executor only, because the loader reads its block from it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ExceptionWithFreshStoredBulletin_EndsFallbackExecutorFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        LastGoodBulletin stored = await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { ReadFailure = new InvalidOperationException("state store failed") };

        // Act
        SegmentResult news = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), context, TestContext.Current.CancellationToken);
        context.ReadFailure = null;
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.ExecutorFailed), (news.Status, news.Reason));
        Assert.Empty(news.Entries);
        Assert.Equal((SegmentStatus.Fallback, SegmentReason.ExecutorFailed), (result.Status, result.Reason));
        Assert.Equal(stored.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
    }

    /// <summary>An exception, or an <see cref="OperationCanceledException"/> not from the run token, ends as <c>executor_failed</c>.</summary>
    /// <param name="cancelled">Whether the exception is a cancellation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_Exception_EndsExecutorFailedAsync(bool cancelled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window())
        {
            ReadFailure = cancelled ? new OperationCanceledException() : new InvalidOperationException("state store failed"),
        };

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.ExecutorFailed, []), result with { Entries = [] });
        Assert.Empty(result.Entries);
        Assert.Empty(context.Sent);
        Assert.Empty(context.Outputs);
    }

    /// <summary>
    /// A failure that is not a cancellation, raised after the run token is cancelled, propagates: no result and no line of a failed
    /// executor.
    /// </summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { ReadFailure = new IOException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), context, runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAsync<IOException>(() => run);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith("News executor failed ", StringComparison.Ordinal));
    }

    /// <summary>
    /// News-budget expiry with no item ends as <c>budget_exhausted</c>; the <see cref="OperationCanceledException"/> that the writer call
    /// throws after the budget expired is budget expiry, not <c>executor_failed</c>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsBudgetExpires_EndsBudgetExhaustedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.NewsBudgetKey] = "00:00:30";
            values[WriterClientSettings.HealthWaitKey] = "00:00:10";
        });
        rig.Model.Script(ModelStep.Hang, ModelStep.Hang, ModelStep.Hang);

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask();
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(20));
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(10));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.BudgetExhausted, result.Reason);
    }

    /// <summary>Budget expiry after a kept item ends ready with the items done so far.</summary>
    [Fact]
    public async Task HandleAsync_NewsBudgetExpiresAfterAnItem_EndsReadyWithItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.NewsBudgetKey] = "00:00:30";
            values[WriterClientSettings.HealthWaitKey] = "00:00:10";
        });
        rig.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Hang);

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens"), ProgrammeRig.Item("b", "Dock opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask();
        await rig.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["https://feed.example/a"], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
    }

    /// <summary>A cancelled run token propagates out of the executor while the news budget still runs; no result is returned.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledDuringWriterCall_ThrowsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Hang);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token)
            .AsTask();
        await rig.Model.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>A failed write of the last good bulletin does not discard the ready bulletin.</summary>
    [Fact]
    public async Task HandleAsync_LastGoodBulletinWriteFails_StillEndsReadyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, "news", "last-good-bulletin.json"));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["https://feed.example/a"], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds));
    }

    /// <summary>A corpus that the writer host cannot write costs the record only: one model call, the item is in the bulletin, one line of each host says that it is not recorded.</summary>
    [Fact]
    public async Task HandleAsync_ReplayCorpusNotWritable_EndsReadyWithTheItemAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync());
        Directory.CreateDirectory(rig.WriterHost.CorpusPath);
        rig.WriterHost.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["The hall opens."], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText));
        Assert.Single(rig.WriterHost.Model.Requests);
        Assert.Single(rig.WriterHost.Logs.Messages, m => m.StartsWith("The reply is not recorded: the corpus cannot be written (", StringComparison.Ordinal));
        Assert.Single(rig.Host.Logs.Messages, m => m.EndsWith("source model, recorded False.", StringComparison.Ordinal));
    }

    /// <summary>With a writer host in <c>replay</c> mode the news executor waits for no model server, and a recorded item needs none.</summary>
    [Fact]
    public async Task HandleAsync_ReplayMode_WaitsForNoHealthCheckAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync(ModelSettings.ReplayMode));
        ReplayRecord record = new(HallKey, WriterPrompt.Sha256, "Title: Hall opens", "The hall opens.", null, "stop", "test-model.gguf", ProgrammeRig.Now);
        await new ReplayCorpus(rig.WriterHost.StateRoot, NullLogger<ReplayCorpus>.Instance).AppendAsync(record, TestContext.Current.CancellationToken);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(["The hall opens."], result.Entries.Where(e => e.Kind == EntryKind.NewsItem).Select(e => e.DisplayText));
        Assert.Empty(rig.WriterHost.Model.HealthRequests);
        Assert.Empty(rig.WriterHost.Model.Requests);
    }

    /// <summary>With a writer host in <c>replay</c> mode an item with no record is dropped; it never falls back to a live call.</summary>
    [Fact]
    public async Task HandleAsync_ReplayModeKeyWithNoRecord_DropsTheItemWithNoLiveCallAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync(ModelSettings.ReplayMode));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId)
            .HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.AllItemsDropped, result.Reason);
        Assert.Empty(result.Entries);
        Assert.Contains("Item https://feed.example/a dropped: writer error replay_miss.", rig.Host.Logs.Messages);
        Assert.Empty(rig.WriterHost.Model.Requests);
        Assert.Empty(rig.WriterHost.Model.HealthRequests);
        Assert.False(File.Exists(rig.WriterHost.CorpusPath));
    }

    /// <summary>A gate-result write that fails is fatal to the segment: one writer call, no news item, reason <c>executor_failed</c>.</summary>
    [Fact]
    public async Task HandleAsync_GateResultsNotWritable_EndsExecutorFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(new StateRootPaths(rig.Host.StateRoot).GateResults);
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], DirectorTestHost.MainichiFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Omitted, result.Status);
        Assert.Equal(SegmentReason.ExecutorFailed, result.Reason);
        Assert.DoesNotContain(result.Entries, e => e.Kind == EntryKind.NewsItem);
        Assert.Single(rig.Model.Requests);
    }

    /// <summary>
    /// nippon.com items reach the writer host as their titles only, and the model server through the frozen title-only prompt of the
    /// writer host; no lead is sent.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NipponItems_SendsTitlesOnlyThroughTheFrozenPromptAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(writerHost: await WriterHostRig.StartAsync());
        rig.WriterHost.Model.Script(ModelStep.Reply("The hall opens."), ModelStep.Reply("The dock opens."));
        FeedItem[] items = [ProgrammeRig.NipponItem("a", "Hall opens", "A lead about the hall."), ProgrammeRig.NipponItem("b", "Dock opens", "A lead about the dock.")];
        string instructions = WriterPrompt.LoadEmbedded().Instructions;

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems(items, DirectorTestHost.NipponFeedId), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(
            [("system", instructions), ("user", "Title: Hall opens"), ("system", instructions), ("user", "Title: Dock opens")],
            rig.WriterHost.Model.Requests.SelectMany(r => Messages(r.Body)));
        Assert.All(rig.WriterHost.Model.Requests, r => Assert.DoesNotContain("A lead about", r.Body, StringComparison.Ordinal));
    }

    /// <summary>A nippon.com bulletin opens with the date line of its programme and the attribution of its feed, not of the first feed.</summary>
    [Fact]
    public async Task HandleAsync_NipponBulletin_CarriesItsDateLineAndAttributionAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.NipponItem("a", "Hall opens")], DirectorTestHost.NipponFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem], result.Entries.Select(e => e.Kind));
        Assert.Equal([DateLineText, NipponAttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal([DateLineText, NipponAttributionText, "The hall opens."], rig.Speech.Calls.Select(c => c.Text));
        Assert.Equal("nippon.com", result.Entries[2].Credit);
    }

    /// <summary>
    /// When every nippon.com brief drops at the gate, here because each names the feed's source, the news executor ends omitted and
    /// the loader gives the last good bulletin; each drop row names the nippon.com feed.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EveryNipponBriefDrops_TakesTheLastGoodBulletinAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        LastGoodBulletin stored = await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        rig.Model.Script(ModelStep.Reply("A Nippon hall opens."), ModelStep.Reply("A Nippon dock opens."));
        FeedItem[] items = [ProgrammeRig.NipponItem("a", "Nippon hall opens"), ProgrammeRig.NipponItem("b", "Nippon dock opens")];

        // Act
        FakeWorkflowContext context = new(ProgrammeRig.Window());
        SegmentResult news = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(new SelectedItems(items, DirectorTestHost.NipponFeedId), context, TestContext.Current.CancellationToken);
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.AllItemsDropped), (news.Status, news.Reason));
        Assert.Empty(news.Entries);
        Assert.Equal((SegmentStatus.Fallback, SegmentReason.AllItemsDropped), (result.Status, result.Reason));
        Assert.Equal(stored.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
        Assert.Equal(2, rig.Model.Requests.Count);
        Assert.Equal(
            [("https://news.example/a", GateVerdict.Drop, GateRule.Name, "Nippon", "nippon-en"), ("https://news.example/b", GateVerdict.Drop, GateRule.Name, "Nippon", "nippon-en")],
            rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Select(r => (r.ItemId, r.Verdict, r.Rule, r.Token, r.FeedId)));
    }

    /// <summary>A brief of a nippon.com item that names the feed's host is dropped by the names rule of that feed's gate.</summary>
    [Fact]
    public async Task HandleAsync_NipponBriefNamesTheFeedHost_DropsAtTheGateAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        rig.Model.Script(ModelStep.Reply("A dock opens, news.example says."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.NipponItem("a", "Dock opens")], DirectorTestHost.NipponFeedId),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.AllItemsDropped), (result.Status, result.Reason));
        Assert.Equal(
            [("https://news.example/a", GateVerdict.Drop, GateRule.Name, "news", "nippon-en")],
            rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Select(r => (r.ItemId, r.Verdict, r.Rule, r.Token, r.FeedId)));
    }

    /// <summary>
    /// A selection whose feed id is the podcast feed, not a news feed, is an executor failure; the stored bulletin is not taken by the
    /// news executor.
    /// </summary>
    [Fact]
    public async Task HandleAsync_FeedIdNotANewsFeed_EndsExecutorFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(
            new SelectedItems([ProgrammeRig.Item("a", "Hall opens")], "radio-podcast-en"),
            new FakeWorkflowContext(ProgrammeRig.Window()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.ExecutorFailed), (result.Status, result.Reason));
    }

    /// <summary>
    /// The items from Japanese follow the English ones after the phrase, each with its own id and the credit of its feed; each is asked of
    /// the translator, then of the writer host, and has one gate row of its feed; the phrase goes into the phrase index.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EnglishAndJapaneseItems_PutsThePhraseBeforeTheFirstItemFromJapaneseAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."), WriterStep.Reply("A park closes."));
        rig.Translator.Script(WriterStep.Reply("The library reopens."), WriterStep.Reply("The park closes 9 days."));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開", "公園が休業"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        string[] texts = [DateLineText, AttributionText, "The hall opens.", PhraseText, "The library reopens.", "A park closes."];
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem], result.Entries.Select(e => e.Kind));
        Assert.Equal(texts, result.Entries.Select(e => e.DisplayText));
        Assert.Equal(texts, rig.Speech.Calls.Select(c => c.Text));
        Assert.Equal(["https://feed.example/en1", "https://feed.example/ja1", "https://feed.example/ja2"], result.Entries.SelectMany(e => e.RefIds));
        Assert.Equal([null, null, "The Mainichi", null, "The Mainichi", "The Mainichi"], result.Entries.Select(e => e.Credit));
        Assert.Equal(["図書館が再開", "公園が休業"], rig.Translator.Requests.Select(r => r.Title));
        Assert.Equal([("write", "Hall 1 opens"), ("translate", "図書館が再開"), ("translate", "公園が休業")], rig.Model.Requests.Select(r => (r.MetadataOp, r.Title)));
        Assert.Equal(
            [
                new GateResult("https://feed.example/ja1", GateVerdict.Pass, null, null, 0, "2026-12-15", "mainichi-ja", ProgrammeRig.Now),
                new GateResult("https://feed.example/ja2", GateVerdict.Pass, null, null, 0, "2026-12-15", "mainichi-ja", ProgrammeRig.Now),
            ],
            rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Skip(1));
        Assert.NotNull(await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(PhraseText, TestContext.Current.CancellationToken));
        BulletinInvariant.Holds(result.Entries, s_gap);
    }

    /// <summary>
    /// The phrase index cannot be written, because a folder lies at its path: each line that was spoken airs all the same, the two of the
    /// bulletin and the phrase before the item from Japanese, with one log line for each.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PhraseIndexNotWritable_AirsEverySpokenLineAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."));
        rig.Translator.Script(WriterStep.Reply("The library reopens."));
        Directory.CreateDirectory(new StateRootPaths(rig.Host.StateRoot).PhraseIndex);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Ready, null), (result.Status, result.Reason));
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", PhraseText, "The library reopens."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal(result.Entries.Select(e => rig.Speech.Seed(e.DisplayText)), result.Entries.Select(e => e.AudioKey));
        Assert.Equal(3, rig.Host.Logs.Messages.Count(m => m.StartsWith("Phrase index not updated (", StringComparison.Ordinal)));
    }

    /// <summary>With no English item left, no headline is translated and the present fallback airs.</summary>
    /// <param name="english">The number of selected English items; each drops.</param>
    /// <param name="reason">The reason of the omitted result.</param>
    [Theory]
    [InlineData(0, SegmentReason.NoItems)]
    [InlineData(1, SegmentReason.AllItemsDropped)]
    public async Task HandleAsync_NoEnglishItemLeft_TranslatesNothingAndTakesTheLastGoodBulletinAsync(int english, SegmentReason reason)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        LastGoodBulletin stored = await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        rig.Model.Script(WriterStep.Reply("Kawa opened 9 halls."));
        FakeWorkflowContext context = new(ProgrammeRig.Window());

        // Act
        SegmentResult news = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(english, "図書館が再開"), context, TestContext.Current.CancellationToken);
        SegmentResult result = await rig.Create<LastGoodBulletinExecutor>(LoaderId).HandleAsync(news, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, reason), (news.Status, news.Reason));
        Assert.Empty(news.Entries);
        Assert.Empty(rig.Translator.Requests);
        Assert.Equal(english, rig.Model.Requests.Count);
        Assert.Equal((SegmentStatus.Fallback, reason), (result.Status, result.Reason));
        Assert.Equal(stored.Entries.Select(e => e.AudioKey), result.Entries.Select(e => e.AudioKey));
    }

    /// <summary>A phrase that cannot be rendered leaves out every item from Japanese, with no further translation; the English part airs.</summary>
    [Fact]
    public async Task HandleAsync_PhraseNotRendered_AirsTheEnglishPartOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."));
        rig.Translator.Script(WriterStep.Reply("The library reopens."));
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開", "公園が休業"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([DateLineText, AttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", PhraseText], rig.Speech.Calls.Select(c => c.Text));
        Assert.Single(rig.Translator.Requests);
    }

    /// <summary>An item from Japanese that cannot be rendered is dropped; the phrase, rendered once, stands before the next one.</summary>
    [Fact]
    public async Task HandleAsync_FirstItemFromJapaneseNotRendered_PutsThePhraseBeforeTheNextOneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."), WriterStep.Reply("A park closes."));
        rig.Translator.Script(WriterStep.Reply("The library reopens."), WriterStep.Reply("The park closes."));
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Success, SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開", "公園が休業"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", PhraseText, "The park closes."], result.Entries.Select(e => e.DisplayText));
        Assert.Single(rig.Speech.Calls, c => c.Text == PhraseText);
    }

    /// <summary>The bulletin has at most 5 items of both languages together; a full one asks for no translation.</summary>
    /// <param name="english">The number of English items.</param>
    /// <param name="translated">The number of headlines that are translated.</param>
    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 1)]
    [InlineData(5, 0)]
    public async Task HandleAsync_MoreItemsThanTheBulletinTakes_StopsAtFiveInAllAsync(int english, int translated)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script([.. Enumerable.Range(1, english).Select(i => WriterStep.Reply($"A hall opens, number {i}.")), .. Enumerable.Repeat(WriterStep.Reply("A library reopens."), 3)]);
        rig.Translator.Script([.. Enumerable.Repeat(WriterStep.Reply("The library reopens."), 3)]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(english, "図書館が再開", "図書館が再開へ", "図書館の再開"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, result.Entries.Count(e => e.Kind == EntryKind.NewsItem));
        Assert.Equal(translated, result.Entries.Count(e => e.DisplayText == "The library reopens."));
        Assert.Equal(translated, rig.Translator.Requests.Count);
        Assert.Equal(translated > 0 ? 1 : 0, result.Entries.Count(e => e.DisplayText == PhraseText));
        BulletinInvariant.Holds(result.Entries, s_gap);
    }

    /// <summary>
    /// The phrase counts in the 60 s and is checked with the first item from Japanese: when both do not fit, neither airs, and a later item
    /// that does not fit is left out. An English item that did not fit has filled the bulletin, so no headline is translated.
    /// </summary>
    /// <param name="seconds">The length of each entry, with a gap of 0.5 s after it.</param>
    /// <param name="english">The number of English items.</param>
    /// <param name="entries">The number of entries of the bulletin.</param>
    /// <param name="translated">The number of headlines that are translated.</param>
    [Theory]
    [InlineData(9, 1, 6, 2)]
    [InlineData(10, 1, 5, 2)]
    [InlineData(11.5, 1, 3, 1)]
    [InlineData(14, 1, 3, 1)]
    [InlineData(14, 3, 4, 0)]
    public async Task HandleAsync_PhraseAndItemsReachSixtySeconds_KeepsWhatFitsAsync(double seconds, int english, int entries, int translated)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Speech.Seconds = seconds;
        rig.Model.Script([.. Enumerable.Range(1, english).Select(i => WriterStep.Reply($"A hall opens, number {i}.")), .. Enumerable.Repeat(WriterStep.Reply("A library reopens."), 2)]);
        rig.Translator.Script([.. Enumerable.Repeat(WriterStep.Reply("The library reopens."), 2)]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(english, "図書館が再開", "図書館が再開へ"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(entries, result.Entries.Count);
        Assert.Equal(EntryKind.NewsItem, result.Entries[^1].Kind);
        Assert.Equal(translated, rig.Translator.Requests.Count);
        BulletinInvariant.Holds(result.Entries, s_gap);
    }

    /// <summary>
    /// One of the two hosts down, one of them without the operation, or one model behind both drops the item with its failure in the log and
    /// no gate row; the English bulletin airs.
    /// </summary>
    /// <param name="fault">What is wrong.</param>
    /// <param name="failure">The failure in the log.</param>
    [Theory]
    [InlineData("translator down", "HttpRequestException")]
    [InlineData("writer host down", "HttpRequestException")]
    [InlineData("translator model down", "model_unreachable")]
    [InlineData("old writer host", "unsupported_op")]
    [InlineData("one model file", "same_model_file")]
    public async Task HandleAsync_NoTwoTranslations_DropsTheItemOnlyAsync(string fault, string failure)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[WriterClientSettings.RetryDelayKey] = "00:00:00", translator: true);
        WriterStep[] down = [WriterStep.Abort, WriterStep.Abort];
        WriterStep[] modelDown = [WriterStep.TypedError(WriteErrorCode.ModelUnreachable), WriterStep.TypedError(WriteErrorCode.ModelUnreachable)];
        rig.Translator.Script(fault switch { "translator down" => down, "translator model down" => modelDown, _ => [WriterStep.Reply("The library reopens.")] });
        rig.Model.Script([WriterStep.Reply("The hall opens."), .. fault == "writer host down" ? down : [WriterStep.Reply("A library reopens.")]]);
        if (fault == "old writer host")
        {
            rig.Model.Ops = [WriteEnvelope.WriteOp];
        }

        if (fault == "one model file")
        {
            rig.Translator.ReplyModelFile = FakeWriterServer.ModelFile;
        }

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([DateLineText, AttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Contains($"Item https://feed.example/ja1 dropped: writer error {failure}.", rig.Host.Logs.Messages);
        Assert.Equal("https://feed.example/en1", Assert.Single(rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows).ItemId);
    }

    /// <summary>A headline whose translations fail the gate, or whose first one is empty, is dropped with one gate row; the next one is tried.</summary>
    /// <param name="first">The text of the translator.</param>
    /// <param name="rule">The rule of the gate row.</param>
    /// <param name="token">The token of the gate row.</param>
    [Theory]
    [InlineData("The library lent 9 books.", GateRule.Number, "9")]
    [InlineData("", GateRule.Empty, "")]
    public async Task HandleAsync_TranslationsFailTheGate_DropsTheItemWithOneRowAsync(string first, GateRule rule, string token)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply(first), WriterStep.Reply("The park closes."));
        rig.Model.Script([WriterStep.Reply("The hall opens."), .. first.Length == 0 ? Array.Empty<WriterStep>() : [WriterStep.Reply("A library lent 8 books.")], WriterStep.Reply("A park closes.")]);

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開", "公園が休業"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([DateLineText, AttributionText, "The hall opens.", PhraseText, "The park closes."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal(
            new GateResult("https://feed.example/ja1", GateVerdict.Drop, rule, token, 0, "2026-12-15", "mainichi-ja", ProgrammeRig.Now),
            Assert.Single(rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows, r => r.ItemId == "https://feed.example/ja1"));
    }

    /// <summary>The news budget that ends in a translation leaves the English bulletin, with no phrase.</summary>
    [Fact]
    public async Task HandleAsync_NewsBudgetExpiresInATranslation_EndsReadyWithTheEnglishItemsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(
            values =>
            {
                values[ProgrammeSettings.NewsBudgetKey] = "00:00:30";
                values[WriterClientSettings.HealthWaitKey] = "00:00:10";
            },
            translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."));
        rig.Translator.Script(WriterStep.Hang);

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken).AsTask();
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([DateLineText, AttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
    }

    /// <summary>A fault of the director in the part from Japanese, here a gate log that is no longer writable, does not cost the English bulletin.</summary>
    [Fact]
    public async Task HandleAsync_FaultInThePartFromJapanese_AirsTheEnglishPartAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.Reply("A library reopens."));
        rig.Translator.Script(WriterStep.Hang, WriterStep.Reply("The library reopens."));

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開"), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken).AsTask();
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        string gateResults = new StateRootPaths(rig.Host.StateRoot).GateResults;
        File.Delete(gateResults);
        Directory.CreateDirectory(gateResults);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal([DateLineText, AttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Contains(rig.Host.Logs.Messages, m => m.StartsWith("Items from Japanese ended (", StringComparison.Ordinal));
    }

    /// <summary>A run token that is cancelled in a translation ends the run with no result.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledInATranslation_ThrowsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(translator: true);
        rig.Model.Script(WriterStep.Reply("The hall opens."));
        rig.Translator.Script(WriterStep.Hang);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<SegmentResult> run = rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(1, "図書館が再開"), new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask();
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>Without the feed of Japanese headlines a run has the calls, the entries and the log lines that it had before there was one.</summary>
    [Fact]
    public async Task HandleAsync_NoJapaneseFeed_GivesThePresentBulletinAndLogLinesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Model.Script(WriterStep.Reply("The hall opens."), WriterStep.TypedError(WriteErrorCode.ModelError));

        // Act
        SegmentResult result = await rig.Create<NewsExecutor>(NewsExecutorId).HandleAsync(Mixed(2), new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([DateLineText, AttributionText, "The hall opens."], result.Entries.Select(e => e.DisplayText));
        Assert.Equal(["write", "write"], rig.Model.Requests.Select(r => r.MetadataOp));
        Assert.Equal(
            [
                "Writer ready after 1 polls.",
                $"Writer call attempt 1 for item https://feed.example/en1, key {rig.Model.Requests[0].IdempotencyKey}.",
                $"Item https://feed.example/en1 written: prompt {FakeWriterServer.PromptSha256}, model file fake-model.gguf, source model, recorded True.",
                $"Writer call attempt 1 for item https://feed.example/en2, key {rig.Model.Requests[1].IdempotencyKey}.",
                "Writer call attempt 1 for item https://feed.example/en2 failed (model_error).",
                "Item https://feed.example/en2 dropped: writer error model_error.",
            ],
            rig.Host.Logs.Messages.Where(m => m.StartsWith("Writer ", StringComparison.Ordinal) || m.StartsWith("Item", StringComparison.Ordinal)));
    }

    /// <summary>English items <c>en1</c>, <c>en2</c>, … of the first news feed and items <c>ja1</c>, <c>ja2</c>, … with the given Japanese headlines.</summary>
    private static SelectedItems Mixed(int english, params string[] headlines) =>
        new([.. Enumerable.Range(1, english).Select(i => ProgrammeRig.Item($"en{i}", $"Hall {i} opens"))], english > 0 ? DirectorTestHost.MainichiFeedId : null)
        {
            FromJapanese = [.. headlines.Select((headline, i) => ProgrammeRig.JapaneseItem($"ja{i + 1}", headline))],
        };

    /// <summary>The role and the text of each message of a chat request body.</summary>
    private static IEnumerable<(string? Role, string? Text)> Messages(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        return [.. document.RootElement.GetProperty("messages").EnumerateArray().Select(m => (m.GetProperty("role").GetString(), ContentText(m)))];
    }

    private static string? ContentText(JsonElement message)
    {
        JsonElement content = message.GetProperty("content");
        return content.ValueKind == JsonValueKind.String
            ? content.GetString()
            : string.Concat(content.EnumerateArray().Select(part => part.GetProperty("text").GetString()));
    }
}
