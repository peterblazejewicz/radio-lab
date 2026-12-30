// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.Programme;

/// <summary>
/// A kill in each step of a scheduled preparation, or two kills in one preparation, and the next start on the state root as it was on
/// disk at the kill. The killed host stays blocked in its step on its own root until the test has ended. The programme has two news
/// items unless a test adds more, written by a writer host that runs through every kill unless a test restarts it, five pairs and an
/// episode that is not stored yet; a second, older episode is the next eligible one.
/// </summary>
public sealed class KillAndResumeTests
{
    private const string ProgrammeId = "2026-12-15";
    private const string FirstBrief = "The hall opens.";
    private const string SecondBrief = "The bridge gets lights.";
    private const string NewestEpisodePath = "/episodes/1.mp3";
    private const string NextEpisodePath = "/episodes/2.mp3";

    /// <summary>The calls of the news step: the date line, the attribution and the two items.</summary>
    private const int NewsSpeakCalls = 4;

    /// <summary>Budgets that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_pairsBudget = TimeSpan.FromSeconds(70);
    private static readonly TimeSpan s_runningOrderBudget = TimeSpan.FromSeconds(170);

    /// <summary>
    /// Killed in the select step, at the line on its choice, after which it has no more work: no checkpoint has its result, so the next
    /// start runs every step, the select step too.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheSelectStep_RunsEveryStepAsync()
    {
        // Arrange
        HeldSelectLogger select = new(TestContext.Current.CancellationToken);
        using ProgrammeRig first = await StartAsync(b => b.Services.AddSingleton<ILogger<SelectExecutor>>(select), ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        using IDisposable release = select;
        Task killed = first.PrepareScheduledAsync();
        await select.Reached.ConfigureAwait(true);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Single(second.Host.Logs.Messages, m => m == "Preparation of 2026-12-15 not resumed: no_checkpoint.");
        await AssertOneProgrammeAsync(second, executors, ["news", "pairs", "podcast", "running-order", "running-order", "running-order", "select"]);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
        Assert.Equal(2, first.WriterHost.Model.Requests.Count);
        Assert.False(killed.IsCompleted);
        await first.Host.StopAsync();
        select.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => killed);
    }

    /// <summary>
    /// Killed while the writer waits for its second item: the news step runs again, with the first item answered from the corpus, and
    /// the select step does not.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheNewsStep_ResumesAfterTheSelectStepAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief));
        Task killed = first.PrepareScheduledAsync();
        await first.WriterHost.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        await AssertResumedRunAsync(second, step: 0, executors, ["news", "pairs", "podcast", "running-order", "running-order", "running-order"]);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
        Assert.Equal(3, first.WriterHost.Model.Requests.Count);
        Assert.False(killed.IsCompleted);
    }

    /// <summary>
    /// Killed while the writer waits for its fourth item, and the writer host restarts before the resume, with a last line of its corpus
    /// that a power loss cut: the records of its state root still answer the first three items, the cut line is skipped and counted, and
    /// the next record gets a line of its own.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_WriterHostRestartedWithACutLastLine_SendsNoRecordedRequestAgainAsync()
    {
        // Arrange
        const string CutLine = "{\"key\":\"0f";
        const string FourthBrief = "The parks are open.";
        ModelStep[] recorded = [ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief), ModelStep.Reply("The docks are open.")];
        using ProgrammeRig uninterrupted = await StartWithFourItemsAsync([.. recorded, ModelStep.Reply(FourthBrief)]);
        await uninterrupted.PrepareScheduledAsync();
        using ProgrammeRig first = await StartWithFourItemsAsync([.. recorded, ModelStep.Hang, ModelStep.Reply(FourthBrief)]);
        Task killed = first.PrepareScheduledAsync();
        await first.WriterHost.Model.WaitForRequestsAsync(4, TestContext.Current.CancellationToken);
        string[] records = await File.ReadAllLinesAsync(first.WriterHost.CorpusPath, TestContext.Current.CancellationToken);
        await File.AppendAllTextAsync(first.WriterHost.CorpusPath, CutLine, TestContext.Current.CancellationToken);
        await first.WriterHost.RestartAsync();
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        await AssertResumedRunAsync(second, step: 0, executors, ["news", "pairs", "podcast", "running-order", "running-order", "running-order"], itemKeys: "abcd");
        Assert.Equal(await uninterrupted.OrderTextAsync(), await second.OrderTextAsync());
        Assert.Equal(["Hall opens", "Bridge gets lights", "Docks open", "Parks open", "Parks open"], first.WriterHost.Model.Requests.Select(TitleOf));
        Assert.Equal(3, records.Length);
        string[] corpus = await File.ReadAllLinesAsync(first.WriterHost.CorpusPath, TestContext.Current.CancellationToken);
        Assert.Equal([.. records, CutLine], corpus[..^1]);
        Assert.Equal(FourthBrief, JsonElement.Parse(corpus[^1]).GetProperty("response").GetString());
        Assert.Contains("writer.jsonl: skipped 1 line(s) that do not parse.", first.WriterHost.Logs.Messages);
        Assert.False(killed.IsCompleted);

        static async Task<ProgrammeRig> StartWithFourItemsAsync(ModelStep[] replies)
        {
            ProgrammeRig rig = await StartAsync(replies).ConfigureAwait(false);
            await rig.StoreAsync(ProgrammeRig.Item("c", "Docks open"), ProgrammeRig.Item("d", "Parks open")).ConfigureAwait(false);
            return rig;
        }

        static string? TitleOf(ModelRequest request) =>
            JsonElement.Parse(request.Body).GetProperty("messages")[1].GetProperty("content").GetString()?.Replace("Title: ", string.Empty, StringComparison.Ordinal);
    }

    /// <summary>Killed after the checkpoint of the news step, before a branch has done any work: both branches run and the news does not.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledAfterTheNewsCheckpoint_ResumesWithTheBranchesAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        using TimerHold kill = await first.KillAtAsync(s_pairsBudget);
        int speakCalls = first.Speech.Calls.Count;
        int enclosureRequests = first.Enclosures.Requests.Count;
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        Assert.Equal((NewsSpeakCalls, 0), (speakCalls, enclosureRequests));
        await AssertResumedRunAsync(second, step: 1, executors, ["pairs", "podcast", "running-order", "running-order", "running-order"]);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
        Assert.Equal(2, first.WriterHost.Model.Requests.Count);
    }

    /// <summary>
    /// Killed while the pairs step waits for its first English line, with the episode of the other branch stored: both branches run
    /// again, and the episode is not requested again.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInThePairsStep_ResumesWithTheBranchesAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        first.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, NewsSpeakCalls), SpeechStep.Hang]);
        Task killed = first.PrepareScheduledAsync();
        await first.Speech.WaitForCallsAsync(NewsSpeakCalls + 1, TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => first.Host.Logs.Messages.Contains("Podcast segment Ready (none)."));
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        await AssertResumedRunAsync(second, step: 1, executors, ["pairs", "podcast", "running-order", "running-order", "running-order"]);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
        Assert.Single(first.Enclosures.RequestsTo(NewestEpisodePath));
        Assert.False(killed.IsCompleted);
    }

    /// <summary>
    /// Killed while the body of the episode arrives: its URL counts as requested and is not asked again, so the podcast unit holds the
    /// next eligible episode; every other entry is that of an uninterrupted run.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInThePodcastDownload_ResumesWithTheNextEpisodeAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        first.Enclosures.Script(NewestEpisodePath, new ClipAnswer(Body: GeneratedMp3.Build(40), HoldBody: new TaskCompletionSource().Task, BodyBeforeHold: 100));
        Task killed = first.PrepareScheduledAsync();
        await Eventually.HoldsAsync(() => first.Enclosures.RequestsTo(NewestEpisodePath).Count == 1 && first.Host.Logs.Messages.Contains("Pairs segment Ready (none)."));
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        await AssertResumedRunAsync(second, step: 1, executors, ["pairs", "podcast", "running-order", "running-order", "running-order"]);
        RunningOrder uninterrupted = Parse(await UninterruptedOrderAsync());
        RunningOrder resumed = Parse(await second.OrderTextAsync());
        Assert.Equal(["https://podcast.example/episodes/1"], EpisodesOf(uninterrupted));
        Assert.Equal(["https://podcast.example/episodes/2"], EpisodesOf(resumed));
        Assert.Equal(WithoutThePodcastUnit(uninterrupted), WithoutThePodcastUnit(resumed));
        Assert.Single(first.Enclosures.RequestsTo(NewestEpisodePath));
        Assert.Single(first.Enclosures.RequestsTo(NextEpisodePath));
        Assert.False(killed.IsCompleted);
        await first.StopInTheDownloadAsync(killed);
    }

    /// <summary>Killed at the start of the running-order build, after the checkpoint of the branches: only the build runs.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheRunningOrderBuild_ResumesWithTheBuildAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        using TimerHold kill = await first.KillAtAsync(s_runningOrderBudget);
        using ProgrammeRig second = await first.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(second.PrepareScheduledAsync);

        // Assert
        await AssertResumedRunAsync(second, step: 2, executors, ["running-order", "running-order"]);
        Assert.Equal(await UninterruptedOrderAsync(), await second.OrderTextAsync());
        Assert.Single(first.Enclosures.RequestsTo(NewestEpisodePath));
    }

    /// <summary>
    /// Killed twice while the writer waits for its second item: each start goes on with the news step, asks the model server for the
    /// second item only, and the third one ends the programme.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledTwiceInTheNewsStep_ResumesTwiceAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Hang, ModelStep.Reply(SecondBrief));
        Task killed = first.PrepareScheduledAsync();
        await first.WriterHost.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync();
        Task killedAgain = Task.CompletedTask;
        IReadOnlyList<string> executorsOfTheSecond = await ProgrammeRig.ExecutorsOfAsync(() =>
        {
            killedAgain = second.PrepareScheduledAsync();
            return first.WriterHost.Model.WaitForRequestsAsync(3, TestContext.Current.CancellationToken);
        });
        using ProgrammeRig third = await second.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(third.PrepareScheduledAsync);

        // Assert
        second.AssertResumed(step: 0);
        Assert.Empty(executorsOfTheSecond);
        await AssertResumedRunAsync(third, step: 0, executors, ["news", "pairs", "podcast", "running-order", "running-order", "running-order"]);
        Assert.Equal(await UninterruptedOrderAsync(), await third.OrderTextAsync());
        Assert.Equal(3, await third.Services.GetRequiredService<PreparationCounter>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken));
        Assert.Equal(4, first.WriterHost.Model.Requests.Count);
        AssertAudioRequestedOnce(first);
        Assert.Single(first.Enclosures.RequestsTo(NewestEpisodePath));
        Assert.False(killed.IsCompleted || killedAgain.IsCompleted);
    }

    /// <summary>
    /// Killed in the news step and, after the resume, in the download of the episode: the second start runs the news step and not the
    /// select step, the third one the branches and not the news step. The podcast unit holds the next eligible episode; every other
    /// entry is that of an uninterrupted run.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_KilledInTheNewsStepAndInTheDownload_ResumesTwiceAsync()
    {
        // Arrange
        using ProgrammeRig first = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief));
        first.Enclosures.Script(NewestEpisodePath, new ClipAnswer(Body: GeneratedMp3.Build(40), HoldBody: new TaskCompletionSource().Task, BodyBeforeHold: 100));
        Task killed = first.PrepareScheduledAsync();
        await first.WriterHost.Model.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        using ProgrammeRig second = await first.RestartOnCopyAsync();
        Task killedAgain = Task.CompletedTask;
        IReadOnlyList<string> executorsOfTheSecond = await ProgrammeRig.ExecutorsOfAsync(() =>
        {
            killedAgain = second.PrepareScheduledAsync();
            return Eventually.HoldsAsync(() => first.Enclosures.RequestsTo(NewestEpisodePath).Count == 1 && second.Host.Logs.Messages.Contains("Pairs segment Ready (none)."));
        });
        using ProgrammeRig third = await second.RestartOnCopyAsync();

        // Act
        IReadOnlyList<string> executors = await ProgrammeRig.ExecutorsOfAsync(third.PrepareScheduledAsync);

        // Assert
        second.AssertResumed(step: 0);
        Assert.Equal(["news"], executorsOfTheSecond.Where(e => e is "select" or "news"));
        await AssertResumedRunAsync(third, step: 1, executors, ["pairs", "podcast", "running-order", "running-order", "running-order"]);
        RunningOrder resumed = Parse(await third.OrderTextAsync());
        Assert.Equal(["https://podcast.example/episodes/2"], EpisodesOf(resumed));
        Assert.Equal(WithoutThePodcastUnit(Parse(await UninterruptedOrderAsync())), WithoutThePodcastUnit(resumed));
        Assert.Equal(3, await third.Services.GetRequiredService<PreparationCounter>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken));
        Assert.Equal(3, first.WriterHost.Model.Requests.Count);
        Assert.Single(first.Enclosures.RequestsTo(NewestEpisodePath));
        Assert.Single(first.Enclosures.RequestsTo(NextEpisodePath));
        AssertAudioRequestedOnce(first);
        Assert.False(killed.IsCompleted || killedAgain.IsCompleted);
        await second.StopInTheDownloadAsync(killedAgain);
    }

    /// <summary>Starts both hosts with the content of the programme and the answers of the model server.</summary>
    private static Task<ProgrammeRig> StartAsync(params ModelStep[] replies) => StartAsync(configure: null, replies);

    /// <summary>Starts both hosts as above, with more changes to the builder of the director. Its player plays each entry on the fake clock.</summary>
    private static async Task<ProgrammeRig> StartAsync(Action<WebApplicationBuilder>? configure, params ModelStep[] replies)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            adjust: values =>
            {
                values[ProgrammeSettings.PairsBudgetKey] = s_pairsBudget.ToString();
                values[ProgrammeSettings.RunningOrderBudgetKey] = s_runningOrderBudget.ToString();
            },
            configure: builder =>
            {
                builder.Services.AddSingleton<IAudioPlayer>(sp => new ScriptedAudioPlayer(
                    (TrackingTimeProvider)sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<IOptions<DirectorSettings>>().Value.Margin));
                configure?.Invoke(builder);
            },
            writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        await rig.StoreAsync(ProgrammeRig.Item("b", "Bridge gets lights")).ConfigureAwait(false);
        EpisodeRecord older = rig.Episode(2);
        await rig.SeedEpisodesAsync(rig.Episode(1), older with { PublishedAt = older.PublishedAt?.AddMinutes(-30) }).ConfigureAwait(false);
        rig.Enclosures.Script(NextEpisodePath, ClipAnswer.Bytes(GeneratedMp3.Build(25, "next")));
        rig.WriterHost.Model.Script(replies);
        return rig;
    }

    /// <summary>The running order of a preparation that nothing interrupts, on a state root of its own.</summary>
    private static async Task<string> UninterruptedOrderAsync()
    {
        using ProgrammeRig rig = await StartAsync(ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief)).ConfigureAwait(false);
        await rig.PrepareScheduledAsync().ConfigureAwait(false);
        return await rig.OrderTextAsync().ConfigureAwait(false);
    }

    /// <summary>What holds after a kill that left a checkpoint: the run went on after the last one, and <see cref="AssertOneProgrammeAsync"/>.</summary>
    /// <param name="rig">The rig of the last start.</param>
    /// <param name="step">The superstep of the checkpoint.</param>
    /// <param name="executors">The executors that handled a message.</param>
    /// <param name="expected">The expected ones, in ordinal order.</param>
    /// <param name="itemKeys">The keys of the news items, one character each.</param>
    private static async Task AssertResumedRunAsync(ProgrammeRig rig, int step, IReadOnlyList<string> executors, string[] expected, string itemKeys = "ab")
    {
        rig.AssertResumed(step);
        await AssertOneProgrammeAsync(rig, executors, expected, itemKeys).ConfigureAwait(false);
    }

    /// <summary>
    /// What holds after every kill: only the expected steps ran, by the messages that the executors handled; one result per segment and one
    /// gate result per item; the programme has its running order and no record of its own; and then it airs to its end, with one record of
    /// the start and one of the end for each entry, and no news item, sentence or episode twice.
    /// </summary>
    /// <param name="rig">The rig of the last start.</param>
    /// <param name="executors">The executors that handled a message.</param>
    /// <param name="expected">The expected ones, in ordinal order.</param>
    /// <param name="itemKeys">The keys of the news items, one character each.</param>
    private static async Task AssertOneProgrammeAsync(ProgrammeRig rig, IReadOnlyList<string> executors, string[] expected, string itemKeys = "ab")
    {
        Assert.Equal(expected, executors.Order(StringComparer.Ordinal));
        SegmentSummary? summary = await rig.Services.GetRequiredService<SegmentSummaryStore>().ReadAsync(ProgrammeId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        Assert.Equal(
            [(SegmentKind.News, SegmentStatus.Ready), (SegmentKind.Pairs, SegmentStatus.Ready), (SegmentKind.Podcast, SegmentStatus.Ready)],
            summary!.Segments.Select(s => (s.Kind, s.Status)));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith("A second ", StringComparison.Ordinal));
        Assert.Equal(
            itemKeys.Select(key => ("https://feed.example/" + key, GateVerdict.Pass)),
            rig.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Select(r => (r.ItemId, r.Verdict)));
        Assert.Equal([ProgrammeId], rig.Services.GetRequiredService<RunningOrderStore>().ProgrammeIds());
        AsRunIndex asRun = rig.Services.GetRequiredService<AsRunIndex>();
        Assert.Empty(asRun.RecordsOf(ProgrammeId));

        // Playout releases the gate when it has ended the programme.
        await rig.Time.AdvanceTimersUntilAsync(rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken), maxTimers: 1000, ignore: Timeout.InfiniteTimeSpan).ConfigureAwait(false);
        RunningOrder order = Parse(await rig.OrderTextAsync().ConfigureAwait(false));
        Assert.Equal(
            order.Entries.SelectMany(e => new[] { (e.Index, AsRunEvent.Started, (AsRunOutcome?)null), (e.Index, AsRunEvent.Ended, AsRunOutcome.Played) }),
            asRun.RecordsOf(ProgrammeId).Select(r => (r.EntryIndex ?? -1, r.Event, r.Outcome)));
        Assert.Distinct(order.Entries.SelectMany(e => e.RefIds, (e, id) => (e.Kind, id)));
    }

    /// <summary>Checks that every start together requested the audio of each spoken text once.</summary>
    private static void AssertAudioRequestedOnce(ProgrammeRig rig) =>
        Assert.Equal(rig.Speech.Calls.Select(c => c.Text).Distinct(StringComparer.Ordinal).Count(), rig.Speech.AudioRequests);

    private static RunningOrder Parse(string text) => JsonSerializer.Deserialize<RunningOrder>(text, RecordJson.Options)!;

    private static IEnumerable<string> EpisodesOf(RunningOrder order) => order.Entries.Where(e => e.Kind == EntryKind.Episode).SelectMany(e => e.RefIds);

    /// <summary>The entries of every unit but that of the episode, as JSON.</summary>
    private static IEnumerable<string> WithoutThePodcastUnit(RunningOrder order)
    {
        int unit = order.Entries.Single(e => e.Kind == EntryKind.Episode).Unit;
        return order.Entries.Where(e => e.Unit != unit).Select(e => JsonSerializer.Serialize(e, RecordJson.Options));
    }

    /// <summary>
    /// A logger of the select step whose first line on a choice blocks the step until the end of this logger; the lines of a later start pass.
    /// </summary>
    /// <param name="ending">The test's token, which also ends the block and the wait.</param>
    private sealed class HeldSelectLogger(CancellationToken ending) : ILogger<SelectExecutor>, IDisposable
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new();

        /// <summary>Gets a task that completes when the step is blocked.</summary>
        public Task Reached => this._reached.Task.WaitAsync(ending);

        /// <inheritdoc/>
        public void Dispose() => this._released.TrySetResult();

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).StartsWith("Select chose ", StringComparison.Ordinal) && this._reached.TrySetResult())
            {
                this._released.Task.Wait(ending);
            }
        }
    }
}
