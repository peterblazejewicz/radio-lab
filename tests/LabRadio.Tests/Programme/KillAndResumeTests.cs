// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Gate;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using static LabRadio.Tests.Support.DayChecks;

namespace LabRadio.Tests.Programme;

/// <summary>
/// A kill of the director while one block is on air and the next one, or the next two, are in preparation, and the next start on the
/// state root as it was on disk at the kill. The scheduler starts each preparation when the clock reaches it. The block on air plays a
/// long episode at every kill and has one more episode after it. The next blocks find news items of their own, sentence pairs for all,
/// and more episodes that are not stored yet than they may download. The killed host stays blocked, in its step and in the play of the
/// episode, on its own root and with its own clock until the test has ended. After the last start every block airs, and the day ends.
/// </summary>
public sealed class KillAndResumeTests
{
    private const string OnAirId = "2026-12-15T0700";

    /// <summary>The block after the one on air, when one preparation runs.</summary>
    private const string NextId = "2026-12-15T0730";

    /// <summary>The two blocks after the one on air, when two preparations run.</summary>
    private const string EarlierId = "2026-12-15T0720";
    private const string LaterId = "2026-12-15T0728";

    private const string OpeningBrief = "The library opens.";
    private const string FirstBrief = "The hall opens.";
    private const string SecondBrief = "The bridge gets lights.";
    private const string ThirdBrief = "The docks are open.";
    private const string FourthBrief = "The parks are open.";

    /// <summary>The episode that is on air at the kill, and the one after it in the same block.</summary>
    private const int LongEpisode = 1;
    private const int RestOfTheBlockEpisode = 2;

    /// <summary>The first of the episodes that are not stored, the newest one first.</summary>
    private const int NewestEpisode = 3;
    private const int LastEpisode = 8;

    /// <summary>The calls of the news step: the date line, the attribution and the two items.</summary>
    private const int NewsSpeakCalls = 4;

    private static readonly string[] s_oneNext = ["07:00", "07:30"];
    private static readonly string[] s_twoNext = ["07:00", "07:20", "07:28"];

    /// <summary>The planned start of each preparation, a quarter of an hour before that of its block.</summary>
    private static readonly DateTimeOffset s_nextDue = At(7, 15);
    private static readonly DateTimeOffset s_earlierDue = At(7, 5);
    private static readonly DateTimeOffset s_laterDue = At(7, 13);

    /// <summary>Budgets that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_newsBudget = TimeSpan.FromSeconds(590);
    private static readonly TimeSpan s_pairsBudget = TimeSpan.FromSeconds(70);
    private static readonly TimeSpan s_podcastBudget = TimeSpan.FromSeconds(81);
    private static readonly TimeSpan s_runningOrderBudget = TimeSpan.FromSeconds(170);

    /// <summary>The title of each news item by the last segment of its id: that of the block on air, then those of the next blocks.</summary>
    private static readonly Dictionary<char, string> s_titles = new()
    {
        ['o'] = "Library opens",
        ['a'] = "Hall opens",
        ['b'] = "Bridge gets lights",
        ['c'] = "Docks open",
        ['d'] = "Parks open",
    };

    /// <summary>
    /// Killed in the select step, at the line on its choice, after which it has no more work: no checkpoint has its result, so the next
    /// start runs every step, the select step too.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheSelectStep_RunsEveryStepAsync()
    {
        // Arrange
        HeldSelectLogger select = new(TestContext.Current.CancellationToken);
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", b => b.Services.AddSingleton<ILogger<SelectExecutor>>(select), ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        using IDisposable release = select;
        select.HoldNext();
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => select.IsHeld);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 not resumed: no_checkpoint."], day.ResumeLinesOf(NextId));
        Assert.Equal(["news", "pairs", "podcast", "running-order", "running-order", "running-order", "select"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(3, day.Model.Requests.Count);
    }

    /// <summary>
    /// Killed while the writer waits for the second item of the block: the news step runs again, with the first item answered from the
    /// corpus, and the select step does not.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheNewsStep_ResumesAfterTheSelectStepAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief));
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Model.Requests.Count == 3);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 0."], day.ResumeLinesOf(NextId));
        Assert.Equal(["news", "pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(4, day.Model.Requests.Count);
    }

    /// <summary>
    /// Killed while the writer waits for the fourth item of the block, and the writer host restarts before the resume, with a last line of
    /// its corpus that a power loss cut: the records of its state root still answer the first three items, the cut line is skipped and
    /// counted, and the next record gets a line of its own.
    /// </summary>
    [Fact]
    public async Task Restart_WriterHostRestartedWithACutLastLine_SendsNoRecordedRequestAgainAsync()
    {
        // Arrange
        const string CutLine = "{\"key\":\"0f";
        ModelStep[] recorded = [ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief), ModelStep.Reply(ThirdBrief)];
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "abcd", null, [.. recorded, ModelStep.Hang, ModelStep.Reply(FourthBrief)]);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Model.Requests.Count == 5);
        WriterHostRig writer = day.Host.WriterHost;
        string[] records = await File.ReadAllLinesAsync(writer.CorpusPath, TestContext.Current.CancellationToken);
        await File.AppendAllTextAsync(writer.CorpusPath, CutLine, TestContext.Current.CancellationToken);
        await writer.RestartAsync();

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "abcd");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 0."], day.ResumeLinesOf(NextId));
        Assert.Equal(["news", "pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync("abcd", [.. recorded, ModelStep.Reply(FourthBrief)]), day.OrderTextOf(NextId));
        Assert.Equal(["Library opens", "Hall opens", "Bridge gets lights", "Docks open", "Parks open", "Parks open"], day.Model.Requests.Select(TitleOf));
        Assert.Equal(4, records.Length);
        string[] corpus = await File.ReadAllLinesAsync(writer.CorpusPath, TestContext.Current.CancellationToken);
        Assert.Equal([.. records, CutLine], corpus[..^1]);
        Assert.Equal(FourthBrief, JsonElement.Parse(corpus[^1]).GetProperty("response").GetString());
        Assert.Contains("writer.jsonl: skipped 1 line(s) that do not parse.", writer.Logs.Messages);

        static string? TitleOf(ModelRequest request) =>
            JsonElement.Parse(request.Body).GetProperty("messages")[1].GetProperty("content").GetString()?.Replace("Title: ", string.Empty, StringComparison.Ordinal);
    }

    /// <summary>Killed after the checkpoint of the news step, before a branch has done any work: both branches run and the news does not.</summary>
    [Fact]
    public async Task Restart_KilledAfterTheNewsCheckpoint_ResumesWithTheBranchesAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        int callsBefore = day.Speech.Calls.Count;
        TimerHold pairs = day.HoldAt(s_pairsBudget);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, pairs);
        (int SpeakCalls, int EnclosureRequests) work = (day.Speech.Calls.Count - callsBefore, day.RequestedEpisodes.Count);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        Assert.Equal((NewsSpeakCalls, 0), work);
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 1."], day.ResumeLinesOf(NextId));
        Assert.Equal(["pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(3, day.Model.Requests.Count);
    }

    /// <summary>
    /// Killed while the pairs step waits for its first English line, with the two episodes of the other branch stored: both branches run
    /// again, and no episode is requested again.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInThePairsStep_ResumesWithTheBranchesAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        int callsBefore = day.Speech.Calls.Count;
        day.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, NewsSpeakCalls), SpeechStep.Hang]);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Speech.Calls.Count == callsBefore + NewsSpeakCalls + 1 && day.LinesOf("Podcast segment Ready (none).") == 2);
        string[] requestedBefore = [.. day.RequestedEpisodes];

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 1."], day.ResumeLinesOf(NextId));
        Assert.Equal(["pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), requestedBefore);
        Assert.Equal(requestedBefore, day.RequestedEpisodes);
    }

    /// <summary>
    /// Killed in the choice of the episodes, while the body of the first one arrives: its URL counts as requested and is not asked again,
    /// and it counts for the limit of the preparation, so the block has the next eligible episode alone; every entry before the episodes is
    /// that of an uninterrupted run.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInThePodcastDownload_ResumesWithTheNextEpisodeAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        day.HoldTheBodyOf(NewestEpisode);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.RequestedEpisodes.Count == 1 && day.LinesOf("Pairs segment Ready (none).") == 2);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 1."], day.ResumeLinesOf(NextId));
        Assert.Equal(["pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        RunningOrder uninterrupted = Parse(await UninterruptedOrderAsync());
        RunningOrder resumed = Parse(day.OrderTextOf(NextId));
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), EpisodesOf(uninterrupted));
        Assert.Equal(EpisodeIds(NewestEpisode + 1), EpisodesOf(resumed));
        Assert.Equal(BeforeTheEpisodes(uninterrupted), BeforeTheEpisodes(resumed));
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), day.RequestedEpisodes);
    }

    /// <summary>Killed at the start of the running-order build, after the checkpoint of the branches: only the build runs.</summary>
    [Fact]
    public async Task Restart_KilledInTheRunningOrderBuild_ResumesWithTheBuildAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief));
        TimerHold build = day.HoldAt(s_runningOrderBudget);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, build);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 2."], day.ResumeLinesOf(NextId));
        Assert.Equal(["running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), day.RequestedEpisodes);
    }

    /// <summary>
    /// Killed in the news step, started again so late that the preparation still runs when its block should start, and killed after that
    /// planned start: the third start resumes it, and the late block airs whole from then on.
    /// </summary>
    [Fact]
    public async Task Restart_KilledAfterThePlannedStartOfTheLateBlock_AirsItLateAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief));
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Model.Requests.Count == 3);
        TimerHold? podcast = null;

        // The late block has chosen its pairs before the fill of the late start can take them. The running order on air lasts until 15.7 s before
        // its end, when no fill fits.
        await day.RestartAsync(
            async () =>
            {
                await day.ReachAsync(NextId, podcast!).ConfigureAwait(false);
                await day.ReachAsync(NextId, () => day.LinesOf("Pairs segment Ready (none).") == 1).ConfigureAwait(false);
            },
            now: At(7, 24).AddSeconds(7.9),
            configure: b => podcast ??= day.HoldAt(s_podcastBudget, ClockOf(b)));
        TimerHold waitForTheLateBlock = day.HoldAt(TimeSpan.FromMilliseconds(15_700));
        day.Player.Release();
        await waitForTheLateBlock.WaitForTimerAsync();
        day.MoveTo(At(7, 31));

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));

        // A minute later a playout that looks for the late running order from time to time has looked again.
        day.MoveTo(At(7, 32));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 1."], day.ResumeLinesOf(NextId));
        Assert.Equal(["pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));

        // Built after the end of the block before it, the running order can have fill that the uninterrupted one could not.
        Assert.Equal(PlannedOf(await UninterruptedOrderAsync()), PlannedOf(day.OrderTextOf(NextId)));
        AsRunEntry ident = day.RecordsOf(NextId)[0];
        Assert.Equal((EntryKind.Ident, AsRunEvent.Started, At(7, 30)), (ident.Kind, ident.Event, ident.ScheduledAt));
        Assert.InRange(ident.At, At(7, 31), At(7, 33));
        Assert.Equal(3, await day.StartsOfAsync(NextId));
    }

    /// <summary>
    /// Killed twice while the writer waits for the second item: each start goes on with the news step, asks the model server for the
    /// second item only, and the third one ends the preparation. The block on air goes on after the second kill.
    /// </summary>
    [Fact]
    public async Task Restart_KilledTwiceInTheNewsStep_ResumesTwiceAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Hang, ModelStep.Reply(SecondBrief));
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Model.Requests.Count == 3);
        IReadOnlyList<string> executorsOfTheSecond = await day.RestartAsync(() => day.ReachAsync(NextId, () => day.Model.Requests.Count == 4));
        string[] linesOfTheSecond = [.. day.ResumeLinesOf(NextId)];

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 0."], linesOfTheSecond);
        Assert.Empty(executorsOfTheSecond);
        Assert.Equal(linesOfTheSecond, day.ResumeLinesOf(NextId));
        Assert.Equal(["news", "pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        Assert.Equal(await UninterruptedOrderAsync(), day.OrderTextOf(NextId));
        Assert.Equal(3, await day.StartsOfAsync(NextId));
        Assert.Equal(5, day.Model.Requests.Count);
    }

    /// <summary>
    /// Killed in the news step and, after the resume, in the download of the first episode: the second start runs the news step and not the
    /// select step, the third one the branches and not the news step. The block has the next eligible episode alone; every entry before the
    /// episodes is that of an uninterrupted run.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheNewsStepAndInTheDownload_ResumesTwiceAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(s_oneNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief));
        day.HoldTheBodyOf(NewestEpisode);
        day.MoveTo(s_nextDue);
        await day.ReachAsync(NextId, () => day.Model.Requests.Count == 3);
        IReadOnlyList<string> executorsOfTheSecond = await day.RestartAsync(
            () => day.ReachAsync(NextId, () => day.RequestedEpisodes.Count == 1 && day.LinesOf("Pairs segment Ready (none).") == 1));
        string[] linesOfTheSecond = [.. day.ResumeLinesOf(NextId)];

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(NextId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "ab");
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 0."], linesOfTheSecond);
        Assert.Equal(["news"], executorsOfTheSecond.Where(e => e is "select" or "news"));
        Assert.Equal(["Preparation of 2026-12-15T0730 resumed after step 1."], day.ResumeLinesOf(NextId));
        Assert.Equal(["pairs", "podcast", "running-order", "running-order", "running-order"], executors.Order(StringComparer.Ordinal));
        RunningOrder resumed = Parse(day.OrderTextOf(NextId));
        Assert.Equal(EpisodeIds(NewestEpisode + 1), EpisodesOf(resumed));
        Assert.Equal(BeforeTheEpisodes(Parse(await UninterruptedOrderAsync())), BeforeTheEpisodes(resumed));
        Assert.Equal(3, await day.StartsOfAsync(NextId));
        Assert.Equal(4, day.Model.Requests.Count);
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), day.RequestedEpisodes);
    }

    /// <summary>
    /// Two preparations at once, killed while the writer waits for the second item of the earlier block and in the select step of the later
    /// one: the later one starts anew and leaves the two items to the earlier one, which goes on with its news step.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheNewsStepAndInTheSelectStepOfTheNextBlock_ResumesBothAsync()
    {
        // Arrange
        HeldSelectLogger select = new(TestContext.Current.CancellationToken);
        using BroadcastDay day = await BroadcastDay.StartAsync(
            s_twoNext,
            "ab",
            b => b.Services.AddSingleton<ILogger<SelectExecutor>>(select),
            ModelStep.Reply(FirstBrief), ModelStep.Hang, ModelStep.Reply(SecondBrief), ModelStep.Reply(ThirdBrief), ModelStep.Reply(FourthBrief));
        using IDisposable release = select;
        TimerHold earlier = await HoldTheEarlierPreparationAsync(day);
        select.HoldNext();
        day.MoveTo(s_laterDue);
        await day.ReachAsync(LaterId, () => select.IsHeld);
        earlier.Dispose();
        await day.ReachAsync(EarlierId, () => day.Model.Requests.Count == 3);

        // Act
        IReadOnlyList<string> executors = await RestartWithPairsForBothAsync(day, pairSteps: 2);
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "abcd");
        Assert.Equal(["Preparation of 2026-12-15T0720 resumed after step 0."], day.ResumeLinesOf(EarlierId));
        Assert.Equal(["Preparation of 2026-12-15T0728 not resumed: no_checkpoint."], day.ResumeLinesOf(LaterId));
        Assert.Equal(
            ["news", "news", "pairs", "pairs", "podcast", "podcast", "running-order", "running-order", "running-order", "running-order", "running-order", "running-order", "select"],
            executors.Order(StringComparer.Ordinal));
        AssertItemsOf(day, EarlierId, "ab");
        AssertItemsOf(day, LaterId, "cd");
        Assert.Equal(6, day.Model.Requests.Count);
    }

    /// <summary>
    /// Two preparations at once, killed while the first episode of the earlier block arrives and while the later one waits for its first
    /// English line and, with an episode chosen, for its turn to download: both go on with their branches, the earlier one with an episode
    /// that no block has chosen, the later one with the one that it had chosen.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheDownloadAndInThePairsStepOfTheNextBlock_ResumesBothAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(
            s_twoNext, "ab", null, ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief), ModelStep.Reply(ThirdBrief), ModelStep.Reply(FourthBrief));
        day.HoldTheBodyOf(NewestEpisode);
        TimerHold earlier = await HoldTheEarlierPreparationAsync(day);
        TimerHold later = day.HoldAt(s_newsBudget);
        day.MoveTo(s_laterDue);
        await day.ReachAsync(LaterId, later);
        earlier.Dispose();
        await day.ReachAsync(EarlierId, () => day.RequestedEpisodes.Count == 1 && day.LinesOf("Pairs segment Ready (none).") == 2);
        int callsBefore = day.Speech.Calls.Count;
        day.Speech.Script([.. Enumerable.Repeat(SpeechStep.Success, NewsSpeakCalls), SpeechStep.Hang]);
        TimerHold turn = day.HoldAt(day.Host.Services.GetRequiredService<EnclosureDownload>().TimeLimit);
        later.Dispose();
        await day.ReachAsync(LaterId, turn);
        await day.ReachAsync(LaterId, () => day.Speech.Calls.Count == callsBefore + NewsSpeakCalls + 1);

        // Act
        IReadOnlyList<string> executors = await day.RestartAsync(() => day.SettleAsync(EarlierId, LaterId));
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "abcd");
        Assert.Equal(["Preparation of 2026-12-15T0720 resumed after step 1."], day.ResumeLinesOf(EarlierId));
        Assert.Equal(["Preparation of 2026-12-15T0728 resumed after step 1."], day.ResumeLinesOf(LaterId));
        Assert.Equal(
            ["pairs", "pairs", "podcast", "podcast", "running-order", "running-order", "running-order", "running-order", "running-order", "running-order"],
            executors.Order(StringComparer.Ordinal));
        AssertItemsOf(day, EarlierId, "ab");
        AssertItemsOf(day, LaterId, "cd");
        Assert.Equal(EpisodeIds(NewestEpisode + 2), EpisodesOf(Parse(day.OrderTextOf(EarlierId))));
        Assert.Equal(EpisodeIds(NewestEpisode + 1), EpisodesOf(Parse(day.OrderTextOf(LaterId))));
    }

    /// <summary>
    /// Two preparations at once, killed in the running-order build of the earlier block, with all its content chosen, and while the writer
    /// waits for the second item of the later one: only the build of the earlier one runs, and the later one takes other pairs and episodes.
    /// </summary>
    [Fact]
    public async Task Restart_KilledInTheBuildAndInTheNewsStepOfTheNextBlock_ResumesBothAsync()
    {
        // Arrange
        using BroadcastDay day = await BroadcastDay.StartAsync(
            s_twoNext,
            "ab",
            null,
            ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief), ModelStep.Reply(ThirdBrief), ModelStep.Hang, ModelStep.Reply(FourthBrief));
        TimerHold earlier = await HoldTheEarlierPreparationAsync(day);
        TimerHold later = day.HoldAt(s_newsBudget);
        TimerHold build = day.HoldAt(s_runningOrderBudget);
        day.MoveTo(s_laterDue);
        await day.ReachAsync(LaterId, later);
        earlier.Dispose();
        await day.ReachAsync(EarlierId, build);
        later.Dispose();
        await day.ReachAsync(LaterId, () => day.Model.Requests.Count == 5);

        // Act
        IReadOnlyList<string> executors = await RestartWithPairsForBothAsync(day, pairSteps: 1);
        await day.AirToTheEndAsync();

        // Assert
        AssertOneRunOfEachBlock(day, "abcd");
        Assert.Equal(["Preparation of 2026-12-15T0720 resumed after step 2."], day.ResumeLinesOf(EarlierId));
        Assert.Equal(["Preparation of 2026-12-15T0728 resumed after step 0."], day.ResumeLinesOf(LaterId));
        Assert.Equal(
            ["news", "pairs", "podcast", "running-order", "running-order", "running-order", "running-order", "running-order"],
            executors.Order(StringComparer.Ordinal));
        AssertItemsOf(day, EarlierId, "ab");
        AssertItemsOf(day, LaterId, "cd");
        Assert.Equal(EpisodeIds(NewestEpisode, NewestEpisode + 1), EpisodesOf(Parse(day.OrderTextOf(EarlierId))));
        Assert.Equal(EpisodeIds(NewestEpisode + 2, NewestEpisode + 3), EpisodesOf(Parse(day.OrderTextOf(LaterId))));
        Assert.Equal(6, day.Model.Requests.Count);
    }

    /// <summary>
    /// The checks of a day find each wrong state that a restart could leave, in a day of two blocks that is right but for it, and find
    /// nothing in the day that is right.
    /// </summary>
    /// <param name="wrong">What is wrong.</param>
    /// <param name="faults">The faults that the checks report.</param>
    [Theory]
    [InlineData("nothing")]
    [InlineData("a second running order", "2026-12-15T0730 has a second running order.")]
    [InlineData("a missing running order", "2026-12-15T0730 has no running order.", "The running order of 2026-12-15T0730 is not the one that was written first.", "https://podcast.example/episodes/4 was requested for no block.")]
    [InlineData("a running order written again", "The running order of 2026-12-15T0730 is not the one that was written first.")]
    [InlineData("a running order of no block", "2026-12-15T0731 is no block and has a running order.")]
    [InlineData("a repeated start", "2026-12-15T0730 has 2 records Started of entry 0.")]
    [InlineData("a repeated end", "2026-12-15T0730 has 2 records Ended of entry 0.")]
    [InlineData("a record of the block beside those of its entries", "2026-12-15T0730 has a record of its own beside those of its entries.")]
    [InlineData("a record of another entry", "2026-12-15T0730 has a record of entry 1 that is not that of its running order.")]
    [InlineData("a record that cannot be read", "The as-run log has 1 line(s) that cannot be read.")]
    [InlineData("content started again in the next block", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730.", "https://podcast.example/episodes/1 started 2 times.", "https://podcast.example/episodes/1 played 2 times.")]
    [InlineData("content played again without a record", "https://podcast.example/episodes/1 played 2 times.")]
    [InlineData("a lost claim of an item", "https://feed.example/o is in 2026-12-15T0700 and 2026-12-15T0730.")]
    [InlineData("a lost claim of a pair", "9000001 is in 2026-12-15T0700 and 2026-12-15T0730.")]
    [InlineData("a lost claim of an episode", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730.")]
    [InlineData("fill that repeats an episode which the ended block has aired")]
    [InlineData("fill that repeats a pair which the ended block has aired")]
    [InlineData("fill that repeats an episode which was cut in the ended block")]
    [InlineData("fill that the other block still held", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730.", "https://podcast.example/episodes/1 started 2 times.", "https://podcast.example/episodes/1 played 2 times.")]
    [InlineData("fill that is twice in one block", "https://podcast.example/episodes/4 is in 2026-12-15T0730 and 2026-12-15T0730.", "https://podcast.example/episodes/4 started 2 times.", "https://podcast.example/episodes/4 played 2 times.")]
    [InlineData("fill that repeats an aired episode twice in one block", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730 and 2026-12-15T0730.", "https://podcast.example/episodes/1 started 3 times.", "https://podcast.example/episodes/1 played 3 times.")]
    [InlineData("fill of an episode which the ended block did not air", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730.")]
    [InlineData("an episode of the block that is repeated")]
    [InlineData("a bulletin of the block that is repeated", "https://podcast.example/episodes/1 is in 2026-12-15T0700 and 2026-12-15T0730.", "https://podcast.example/episodes/1 started 2 times.", "https://podcast.example/episodes/1 played 2 times.")]
    [InlineData("a lost count of the downloads", "The preparation of 2026-12-15T0730 sent 3 enclosure requests.")]
    [InlineData("an episode requested again", "https://podcast.example/episodes/3 was requested 2 times.")]
    [InlineData("a request for no block", "https://podcast.example/episodes/8 was requested for no block.")]
    public void FaultsOf_OneWrongState_NamesIt(string wrong, params string[] faults)
    {
        // Arrange
        RunningOrder first = Order(OnAirId, At(7, 0), At(7, 30), 'o', pairId: 9000001, LongEpisode);
        RunningOrder second = Order(NextId, At(7, 30), At(8, 10), 'a', pairId: 9000002, NewestEpisode + 1);
        DayLeft right = new(
            [OnAirId, NextId],
            [TextOf(first), TextOf(second)],
            [],
            [(TextOf(first), At(6, 45)), (TextOf(second), At(7, 15))],
            [.. RecordsOf(first), .. RecordsOf(second)],
            UnreadableRecords: 0,
            [(NextId, EpisodeStoreSeed.EpisodeId(NewestEpisode))],
            [.. EpisodeIds(NewestEpisode, NewestEpisode + 1)],
            [.. first.Entries.Concat(second.Entries).Select(e => e.AudioKey)]);
        DayLeft repeated = WithSecond(With(second, 4, first.Entries[4] with { Fill = true }), hasAired: true);
        DayLeft planned = WithSecond(With(second, 4, first.Entries[4]), hasAired: true) with { Repeats = new Dictionary<string, string> { [NextId] = OnAirId } };
        DayLeft left = wrong switch
        {
            "nothing" => right,
            "a second running order" => right with { Orders = [.. right.Orders, TextOf(second with { StartAt = At(7, 31) })] },
            "a missing running order" => right with { Orders = [TextOf(first)] },
            "a running order written again" => right with { Orders = [TextOf(first), TextOf(second with { StartAt = At(7, 31) })] },
            "a running order of no block" => right with { Orders = [.. right.Orders, TextOf(second with { ProgrammeId = "2026-12-15T0731" })] },
            "a repeated start" => right with { Records = [.. right.Records, Record(second, 0, AsRunEvent.Started)] },
            "a repeated end" => right with { Records = [.. right.Records, Record(second, 0, AsRunEvent.Ended)] },
            "a record of the block beside those of its entries" => right with
            {
                Records = [.. right.Records, Record(second, 0, AsRunEvent.Ended) with { EntryIndex = null, Kind = EntryKind.Programme, Reason = AsRunReason.MissedSlot }],
            },
            "a record of another entry" => right with
            {
                Records = [.. right.Records.Select(r => r is { ProgrammeId: NextId, EntryIndex: 1, Event: AsRunEvent.Ended } ? r with { RefIds = ["https://feed.example/b"] } : r)],
            },
            "a record that cannot be read" => right with { UnreadableRecords = 1 },
            "content started again in the next block" => WithSecond(With(second, 4, first.Entries[4]), hasAired: true),
            "content played again without a record" => right with { Played = [.. right.Played, first.Entries[4].AudioKey] },
            "a lost claim of an item" => WithSecond(With(second, 1, first.Entries[1]), hasAired: false),
            "a lost claim of a pair" => WithSecond(With(With(second, 2, first.Entries[2]), 3, first.Entries[3]), hasAired: false),
            "a lost claim of an episode" => WithSecond(With(second, 4, first.Entries[4]), hasAired: false),
            "fill that repeats an episode which the ended block has aired" => repeated,
            "fill that repeats a pair which the ended block has aired" =>
                WithSecond(With(With(second, 2, first.Entries[2] with { Fill = true }), 3, first.Entries[3] with { Fill = true }), hasAired: true),
            "fill that repeats an episode which was cut in the ended block" => repeated with
            {
                Records = [.. repeated.Records.Select(r => r is { ProgrammeId: OnAirId, EntryIndex: 4, Event: AsRunEvent.Ended } ? r with { Outcome = AsRunOutcome.Interrupted } : r)],
            },
            "fill that the other block still held" => repeated with { Written = [repeated.Written[0], (repeated.Written[1].Text, At(6, 50))] },
            "fill that is twice in one block" =>
                WithSecond(second with { Entries = [.. second.Entries, second.Entries[4] with { Index = 5, Unit = 4, Fill = true }] }, hasAired: true),
            "fill that repeats an aired episode twice in one block" =>
                WithSecond(second with { Entries = [.. second.Entries.SkipLast(1), first.Entries[4] with { Fill = true }, first.Entries[4] with { Index = 5, Unit = 4, Fill = true }] }, hasAired: true),
            "fill of an episode which the ended block did not air" => repeated with
            {
                Records = [.. repeated.Records.Where(r => r is not { ProgrammeId: OnAirId, EntryIndex: 4, Event: AsRunEvent.Started })],
                Played = [.. repeated.Played.Except([first.Entries[4].AudioKey]), first.Entries[4].AudioKey],
            },
            "an episode of the block that is repeated" => planned,
            "a bulletin of the block that is repeated" => planned with
            {
                Orders = [.. planned.Orders.Select(AsBulletin)],
                Written = [.. planned.Written.Select(w => (AsBulletin(w.Text), w.At))],
            },
            "a lost count of the downloads" => right with
            {
                Chosen = [.. right.Chosen, (NextId, EpisodeStoreSeed.EpisodeId(LastEpisode))],
                Requested = [.. right.Requested, EpisodeStoreSeed.EpisodeId(LastEpisode)],
            },
            "an episode requested again" => right with { Requested = [.. EpisodeIds(NewestEpisode, NewestEpisode)] },
            "a request for no block" => right with { Requested = [.. right.Requested, EpisodeStoreSeed.EpisodeId(LastEpisode)] },
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "No such state."),
        };

        // Act
        List<string> found = FaultsOf(left);

        // Assert
        Assert.Equal(faults, found);

        // The day with another running order of the second block, on disk as it was written first.
        DayLeft WithSecond(RunningOrder order, bool hasAired) => right with
        {
            Orders = [TextOf(first), TextOf(order)],
            Written = [(TextOf(first), At(6, 45)), (TextOf(order), At(7, 15))],
            Records = [.. RecordsOf(first), .. hasAired ? RecordsOf(order) : []],
            Chosen = [.. right.Chosen, (NextId, EpisodeStoreSeed.EpisodeId(NewestEpisode + 1))],
            Played = [.. first.Entries.Concat(hasAired ? order.Entries : []).Select(e => e.AudioKey)],
        };

        static RunningOrder With(RunningOrder order, int index, RunningOrderEntry entry) =>
            order with { Entries = [.. order.Entries.Select(e => e.Index == index ? entry : e)] };

        // The episode of each running order is one of the dated show.
        static string AsBulletin(string text) => TextOf(With(Parse(text), 4, Parse(text).Entries[4] with { FeedId = BroadcastContent.BulletinShow.Id }));

        static string TextOf(RunningOrder order) => JsonSerializer.Serialize(order, RecordJson.Options);

        static IEnumerable<AsRunEntry> RecordsOf(RunningOrder order) =>
            order.Entries.SelectMany(e => new[] { Record(order, e.Index, AsRunEvent.Started), Record(order, e.Index, AsRunEvent.Ended) });

        static AsRunEntry Record(RunningOrder order, int index, AsRunEvent recordEvent)
        {
            RunningOrderEntry entry = order.Entries[index];
            return new AsRunEntry(order.ProgrammeId, index, recordEvent, entry.Kind, entry.RefIds, order.StartAt, order.StartAt, recordEvent == AsRunEvent.Ended ? AsRunOutcome.Played : null, null, entry.FeedId);
        }

        static RunningOrder Order(string id, DateTimeOffset startAt, DateTimeOffset hardOutAt, char item, long pairId, int episode)
        {
            string pair = pairId.ToString(CultureInfo.InvariantCulture);
            return new RunningOrder(
                id,
                startAt,
                hardOutAt,
                [
                    Entry(0, 0, EntryKind.Ident, "ident", []),
                    Entry(1, 1, EntryKind.NewsItem, "item " + item, [ItemId(item)]),
                    Entry(2, 2, EntryKind.PairJapanese, "Japanese " + pair, [pair]),
                    Entry(3, 2, EntryKind.PairEnglish, "English " + pair, [pair]),
                    Entry(4, 3, EntryKind.Episode, "episode " + episode, [EpisodeStoreSeed.EpisodeId(episode)]),
                ]);

            static RunningOrderEntry Entry(int index, int unit, EntryKind kind, string audioKey, string[] refIds) =>
                new(index, unit, kind, audioKey, Seconds: 1, GapAfter: 0, GainDb: 0, "Entry " + index + ".", Credit: null, refIds);
        }
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 15, hour, minute, 0, TimeSpan.Zero);

    private static string ItemId(char key) => "https://feed.example/" + key;

    private static IEnumerable<string> EpisodeIds(params int[] numbers) => numbers.Select(EpisodeStoreSeed.EpisodeId);

    /// <summary>The entries before the unit of the first episode, as JSON.</summary>
    private static IEnumerable<string> BeforeTheEpisodes(RunningOrder order)
    {
        int unit = order.Entries.First(e => e.Kind == EntryKind.Episode).Unit;
        return order.Entries.Where(e => e.Unit < unit).Select(e => JsonSerializer.Serialize(e, RecordJson.Options));
    }

    /// <summary>The entries of a running order that are no fill, as JSON, without their numbers: the fill before the sign-off moves those.</summary>
    private static IEnumerable<string> PlannedOf(string order) => Parse(order).Entries.Where(e => !e.Fill).Select(e => JsonSerializer.Serialize(e with { Index = 0, Unit = 0 }, RecordJson.Options));

    /// <summary>The clock that a host gets from its builder.</summary>
    private static TrackingTimeProvider ClockOf(WebApplicationBuilder builder) =>
        (TrackingTimeProvider)builder.Services.Last(s => s.ServiceType == typeof(TimeProvider)).ImplementationInstance!;

    /// <summary>The running order of the next block when nothing interrupts its preparation, on a day of its own.</summary>
    private static async Task<string> UninterruptedOrderAsync(string itemKeys = "ab", params ModelStep[] replies)
    {
        using BroadcastDay day = await BroadcastDay.StartAsync(
            s_oneNext, itemKeys, null, replies.Length == 0 ? [ModelStep.Reply(FirstBrief), ModelStep.Reply(SecondBrief)] : replies).ConfigureAwait(false);
        day.MoveTo(s_nextDue);
        await day.SettleAsync(NextId).ConfigureAwait(false);
        return day.OrderTextOf(NextId);
    }

    /// <summary>
    /// Starts the preparation of the earlier of the two next blocks and holds it at the start of its news step, with its two items chosen;
    /// then two more items come, for the later block. The hold outlasts the clock's move to the start of the later preparation.
    /// </summary>
    private static async Task<TimerHold> HoldTheEarlierPreparationAsync(BroadcastDay day)
    {
        TimerHold news = day.HoldAt(s_newsBudget);
        day.MoveTo(s_earlierDue);
        await day.ReachAsync(EarlierId, news).ConfigureAwait(false);
        await day.StoreItemsAsync("cd").ConfigureAwait(false);
        return news;
    }

    /// <summary>
    /// Restarts the director and lets both next blocks end their preparation. The first build of a running order waits until every pairs
    /// step has chosen: its fill would else take the last pairs of the small pool when it is the quicker one.
    /// </summary>
    /// <param name="day">The day.</param>
    /// <param name="pairSteps">The pairs steps that the new host runs.</param>
    private static Task<IReadOnlyList<string>> RestartWithPairsForBothAsync(BroadcastDay day, int pairSteps)
    {
        TimerHold? build = null;
        return day.RestartAsync(
            async () =>
            {
                await day.ReachAsync(LaterId, () => day.LinesOf("Pairs segment Ready (none).") == pairSteps).ConfigureAwait(false);
                build!.Dispose();
                await day.SettleAsync(EarlierId, LaterId).ConfigureAwait(false);
            },
            configure: b => build = day.HoldAt(s_runningOrderBudget, ClockOf(b)));
    }

    private static void AssertItemsOf(BroadcastDay day, string blockId, string itemKeys) =>
        Assert.Equal(itemKeys.Select(ItemId), Parse(day.OrderTextOf(blockId)).Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds).Order(StringComparer.Ordinal));

    /// <summary>
    /// What holds at the end of the day after every kill: the checks of <see cref="FaultsOf"/> find nothing; no file of a killed host has
    /// changed since its kill; each entry has one record of its start and one of its end, and all have played but the episode that the
    /// first kill cut; each segment of the next blocks is ready; each item has one gate result; and the audio of each spoken text was
    /// requested once.
    /// </summary>
    /// <param name="day">The day, after its last block.</param>
    /// <param name="itemKeys">The keys of the news items of the next blocks, one character each.</param>
    private static void AssertOneRunOfEachBlock(BroadcastDay day, string itemKeys)
    {
        Assert.Empty(FaultsOf(day.Left()));
        Assert.All(day.Kills, kill => Assert.Equal(kill.Files, BroadcastDay.FilesOf(kill.StateRoot)));
        Assert.All(day.BlockIds, id => Assert.Equal(
            Parse(day.OrderTextOf(id)).Entries.SelectMany(e => new[]
            {
                (e.Index, AsRunEvent.Started, (AsRunOutcome?)null),
                (e.Index, AsRunEvent.Ended, id == OnAirId && e.RefIds.Contains(EpisodeStoreSeed.EpisodeId(LongEpisode)) ? AsRunOutcome.Interrupted : AsRunOutcome.Played),
            }),
            day.RecordsOf(id).Where(r => !IsOfFillOrder(r.EntryIndex) && r.Event != AsRunEvent.Silence).Select(r => (r.EntryIndex ?? -1, r.Event, r.Outcome))));
        Assert.All(day.Left().Fills.Select(Parse), fill => Assert.Equal(
            fill.Entries.Select(e => (int?)e.Index),
            day.RecordsOf(fill.ProgrammeId).Where(r => IsOfFillOrder(r.EntryIndex) && r.Event == AsRunEvent.Ended).Select(r => r.EntryIndex).Order()));
        Assert.All(day.BlockIds.Skip(1), id => Assert.Equal(
            [(SegmentKind.News, SegmentStatus.Ready), (SegmentKind.Pairs, SegmentStatus.Ready), (SegmentKind.Podcast, SegmentStatus.Ready)],
            day.SegmentsOf(id)));
        Assert.Equal(0, day.LinesOf("A second "));
        Assert.Equal(
            ("o" + itemKeys).Select(key => (ItemId(key), GateVerdict.Pass)).Order(),
            day.Host.Services.GetRequiredService<GateResultIndex>().Recent().Rows.Select(r => (r.ItemId, r.Verdict)).Order());
        Assert.Equal(day.Speech.Calls.Select(c => c.Text).Distinct(StringComparer.Ordinal).Count(), day.Speech.AudioRequests);
    }

    /// <summary>
    /// A broadcast day of the blocks of a timetable, over every start of the director. There is no pause between two entries, and a play
    /// moves the clock by its length, so playout waits on the clock only for the start of a block.
    /// </summary>
    private sealed class BroadcastDay : IDisposable
    {
        private readonly Stack<ProgrammeRig> _hosts = new();
        private readonly List<TimerHold> _holds = [];
        private readonly List<HoldingPlayer> _players = [];
        private readonly List<(string Text, DateTimeOffset At)> _written = [];
        private readonly List<(string BlockId, string EpisodeId)> _chosen = [];
        private readonly List<(string StateRoot, IReadOnlyList<(string Path, string Content)> Files)> _kills = [];
        private readonly IReadOnlyList<Block> _blocks;

        private BroadcastDay(ProgrammeRig host, HoldingPlayer player)
        {
            this._hosts.Push(host);
            this._players.Add(player);
            this._blocks = host.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15));
        }

        /// <summary>Gets the host of the last start.</summary>
        public ProgrammeRig Host => this._hosts.Peek();

        /// <summary>Gets the player of the last start.</summary>
        public HoldingPlayer Player => this._players[^1];

        public FakeModelServer Model => this.Host.WriterHost.Model;

        public FakeSpeechServer Speech => this.Host.Speech;

        public IEnumerable<string> BlockIds => this._blocks.Select(b => b.Id);

        /// <summary>Gets the state root of each killed host, with its files as they were at the kill.</summary>
        public IReadOnlyList<(string StateRoot, IReadOnlyList<(string Path, string Content)> Files)> Kills => this._kills;

        /// <summary>Gets the episode of each enclosure request that has reached the server.</summary>
        public IReadOnlyList<string> RequestedEpisodes =>
            [.. this.Host.Enclosures.Requests.Where(r => r.Path.StartsWith(ProgrammeRig.EnclosurePathPrefix, StringComparison.Ordinal)).Select(r => EpisodeStoreSeed.EpisodeIdOrigin + Path.GetFileNameWithoutExtension(r.Path))];

        /// <summary>
        /// Starts the first host, lets it prepare the first block, stores the news items of the next one and goes on to the long episode,
        /// which then stays on air until the kill.
        /// </summary>
        /// <param name="starts">The start of each block.</param>
        /// <param name="itemKeys">The keys of the news items that the block after the first one finds.</param>
        /// <param name="configure">More changes to the builder of every host.</param>
        /// <param name="replies">The answers of the model server after that for the item of the first block.</param>
        /// <returns>The day.</returns>
        public static async Task<BroadcastDay> StartAsync(string[] starts, string itemKeys, Action<WebApplicationBuilder>? configure, params ModelStep[] replies)
        {
            HoldingPlayer? player = null;
            ProgrammeRig rig = await ProgrammeRig.StartAsync(
                adjust: values =>
                {
                    values[ProgrammeSettings.OnAirStartKey] = starts[0];
                    values[ProgrammeSettings.OnAirEndKey] = "08:10";
                    values[ProgrammeSettings.NewsBudgetKey] = s_newsBudget.ToString();
                    values[ProgrammeSettings.PairsBudgetKey] = s_pairsBudget.ToString();
                    values[ProgrammeSettings.PodcastBudgetKey] = s_podcastBudget.ToString();
                    values[ProgrammeSettings.RunningOrderBudgetKey] = s_runningOrderBudget.ToString();
                    values[ProgrammeSettings.EntryGapKey] = "00:00:00";
                    values[PodcastSettings.FitAllowanceKey] = "00:00:30";
                    values[ProgrammeSettings.PairPauseKey] = "00:00:00";
                    DirectorTestHost.MakePodcastShowLasting(values);
                    for (int index = 0; index < starts.Length; index++)
                    {
                        DirectorTestHost.AddBlock(values, index, new TimetableEntry(TimeOnly.Parse(starts[index], CultureInfo.InvariantCulture), News: true, Pairs: true, [EpisodeStoreSeed.FeedId], Repeats: null));
                    }
                },
                configure: builder =>
                {
                    player = new HoldingPlayer(ClockOf(builder));
                    builder.Services.AddSingleton<IAudioPlayer>(player);
                    builder.Services.AddPreparationScheduler();
                    configure?.Invoke(builder);
                },
                now: At(6, 44),
                writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
            BroadcastDay day = new(rig, player!);
            await day.StoreItemsAsync("o").ConfigureAwait(false);
            await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, 20).Select(n => (9000000L + n, n))]).ConfigureAwait(false);
            string longEpisode = await day.SeedEpisodesAsync().ConfigureAwait(false);
            rig.WriterHost.Model.Script([ModelStep.Reply(OpeningBrief), .. replies]);

            day.MoveTo(At(6, 45));
            await day.SettleAsync(OnAirId).ConfigureAwait(false);
            await day.StoreItemsAsync(itemKeys).ConfigureAwait(false);
            player!.HoldAt(longEpisode);
            day.MoveTo(At(7, 0));
            await Eventually.HoldsAsync(() => player.IsHeld || day.HasAired(OnAirId)).ConfigureAwait(false);
            Assert.True(player.IsHeld, "The first block ended before its long episode.");
            return day;
        }

        /// <summary>Stores news items of the first feed, for the next choice.</summary>
        public Task StoreItemsAsync(string itemKeys) =>
            this.Host.StoreAsync([.. itemKeys.Select(key => ProgrammeRig.Item(key.ToString(), s_titles[key]))]);

        /// <summary>
        /// Lets the enclosure server answer the next request for an episode with the start of the file alone. The server takes an answer for
        /// the host and the path before one for the path alone, which every episode has.
        /// </summary>
        public void HoldTheBodyOf(int episode) =>
            this.Host.Enclosures.Script(ProgrammeRig.EnclosureHost + EnclosurePath(episode), new ClipAnswer(Body: GeneratedMp3.Build(40), HoldBody: new TaskCompletionSource().Task, BodyBeforeHold: 100));

        /// <summary>Holds the code of a host at its next timer with a due time that no other timer has, until the end of the day.</summary>
        public TimerHold HoldAt(TimeSpan dueTime, TrackingTimeProvider? clock = null)
        {
            TimerHold hold = (clock ?? this.Host.Time).HoldNextTimer(dueTime);
            this._holds.Add(hold);
            return hold;
        }

        /// <summary>Moves the clock of the last start on to a time; a time that has passed changes nothing.</summary>
        public void MoveTo(DateTimeOffset time)
        {
            TimeSpan left = time - this.Host.Time.GetUtcNow();
            if (left > TimeSpan.Zero)
            {
                this.Host.Time.Advance(left);
            }
        }

        /// <summary>Waits until the preparation of a block is blocked at a timer.</summary>
        public Task ReachAsync(string blockId, TimerHold hold)
        {
            Task blocked = hold.WaitForTimerAsync();
            return this.ReachAsync(blockId, () => blocked.IsCompleted);
        }

        /// <summary>Waits until the preparation of a block is where the test kills it; one that ends before that fails the test.</summary>
        public async Task ReachAsync(string blockId, Func<bool> isReached)
        {
            await Eventually.HoldsAsync(() => isReached() || this.HasSettled(blockId)).ConfigureAwait(false);
            Assert.True(isReached(), $"The preparation of {blockId} ended before the step of the kill.");
        }

        /// <summary>Waits until the preparations of blocks have ended, whatever their result, and keeps the running orders that they wrote.</summary>
        public async Task SettleAsync(params string[] blockIds)
        {
            await Eventually.HoldsAsync(() => blockIds.All(this.HasSettled)).ConfigureAwait(false);
            this._written.AddRange(blockIds.Where(id => File.Exists(this.OrderPathOf(id))).Select(id => (this.OrderTextOf(id), this.Host.Time.GetUtcNow())));
        }

        /// <summary>
        /// Kills the director where it is, blocked in its step and in its play, and starts the next one on a copy of its state root. The new
        /// one plays nothing until its player is released. A killed host writes nothing more, so its playout must have come to that play.
        /// </summary>
        /// <param name="until">Waits for the new host to be where the test needs it.</param>
        /// <param name="now">The time of the start; null for that of the kill.</param>
        /// <param name="configure">Changes to the builder of this start.</param>
        /// <returns>The executors that handled a message in the new host during that wait.</returns>
        public async Task<IReadOnlyList<string>> RestartAsync(Func<Task> until, DateTimeOffset? now = null, Action<WebApplicationBuilder>? configure = null)
        {
            ProgrammeRig killed = this.Host;
            await Eventually.HoldsAsync(() => this.Player.IsHeld).ConfigureAwait(false);
            this._kills.Add((killed.Host.StateRoot, FilesOf(killed.Host.StateRoot)));
            foreach (string id in this.BlockIds.Where(id => File.Exists(ChoicesOf(id))))
            {
                JsonElement choices = JsonElement.Parse(File.ReadAllText(ChoicesOf(id)));
                this._chosen.AddRange(choices.GetProperty("episodes").EnumerateArray().Select(e => (id, e.GetProperty("episode_id").GetString()!)));
            }

            return await ProgrammeRig.ExecutorsOfAsync(async () =>
            {
                this._hosts.Push(await killed.RestartOnCopyAsync(now, StartHeld).ConfigureAwait(false));
                await until().ConfigureAwait(false);
            }).ConfigureAwait(false);

            string ChoicesOf(string blockId) => Path.Combine(killed.Host.StateRoot, "checkpoints", blockId, "choices.json");

            void StartHeld(WebApplicationBuilder builder)
            {
                HoldingPlayer player = new(ClockOf(builder));
                player.HoldAt(file: null);
                this._players.Add(player);
                builder.Services.AddSingleton<IAudioPlayer>(player);
                configure?.Invoke(builder);
            }
        }

        /// <summary>Waits until a block has ended on air.</summary>
        public Task AiredAsync(string blockId) => Eventually.HoldsAsync(() => this.HasAired(blockId));

        /// <summary>Releases the player, goes on with the clock from block to block and to the end of the day, and stops the host.</summary>
        public async Task AirToTheEndAsync()
        {
            this.Player.Release();
            foreach (Block block in this._blocks)
            {
                // A wait for an instant counts whole milliseconds, rounded up, so it can end up to one after it.
                this.MoveTo(block.PlannedStart + TimeSpan.FromMilliseconds(1));

                // The fill after the running order lasts until nothing more fits; then playout waits for the last minute, in which the day signs off.
                await Eventually.HoldsAsync(() => this.Host.Time.HasTimer(this.Host.Time.UntilTheLastMinute(block.End))
                    || (this.HasAired(block.Id) && this.Host.Time.GetUtcNow() >= block.End.AddSeconds(-60))).ConfigureAwait(false);
                if (block.Last)
                {
                    this.MoveTo(block.End.AddSeconds(-60) + TimeSpan.FromMilliseconds(1));
                }

                await this.AiredAsync(block.Id).ConfigureAwait(false);
            }

            // The end of a block gives a record to what it left out.
            await Eventually.HoldsAsync(() => this.Host.Services.GetRequiredService<BlockPlayer>().Current is null).ConfigureAwait(false);
            this.MoveTo(this._blocks[^1].End);
            await this.Host.Host.StopAsync().ConfigureAwait(false);
        }

        public DayLeft Left()
        {
            (IReadOnlyList<AsRunEntry> records, int unreadable) = JsonLines.ReadCounted<AsRunEntry>(Path.Combine(this.Host.Host.StateRoot, "as-run", "as-run.jsonl"), NullLogger.Instance);
            ILookup<bool, string> isFill = Directory.GetFiles(Path.Combine(this.Host.Host.StateRoot, "running-orders"))
                .ToLookup(f => f.EndsWith(".fill.json", StringComparison.Ordinal), File.ReadAllText);
            return new DayLeft(
                [.. this.BlockIds],
                [.. isFill[false]],
                [.. isFill[true]],
                this._written,
                records,
                unreadable,
                this._chosen,
                this.RequestedEpisodes,
                [.. this._players.SelectMany(p => p.Started)]);
        }

        public string OrderTextOf(string blockId) => File.ReadAllText(this.OrderPathOf(blockId));

        public IReadOnlyList<AsRunEntry> RecordsOf(string blockId) => this.Host.Services.GetRequiredService<AsRunIndex>().RecordsOf(blockId);

        public Task<int> StartsOfAsync(string blockId) =>
            this.Host.Services.GetRequiredService<PreparationCounter>().ReadAsync(blockId, TestContext.Current.CancellationToken);

        public IEnumerable<(SegmentKind Kind, SegmentStatus Status)> SegmentsOf(string blockId) =>
            JsonElement.Parse(File.ReadAllText(Path.Combine(this.Host.Host.StateRoot, "programmes", blockId + ".segments.json")))
                .Deserialize<SegmentSummary>(RecordJson.Options)!.Segments.Select(s => (s.Kind, s.Status));

        /// <summary>Counts the log lines of the last start that begin with a text.</summary>
        public int LinesOf(string start) => this.Host.Host.Logs.Messages.Count(m => m.StartsWith(start, StringComparison.Ordinal));

        /// <summary>The log lines of the last start on whether it resumed the preparation of a block.</summary>
        public IEnumerable<string> ResumeLinesOf(string blockId) =>
            this.Host.Host.Logs.Messages.Where(m => m.StartsWith($"Preparation of {blockId} ", StringComparison.Ordinal) && m.Contains("resumed", StringComparison.Ordinal));

        /// <summary>
        /// The files of a state root, each with the SHA-256 of its content; of the file of a download, which its host keeps open for itself,
        /// the length.
        /// </summary>
        public static IReadOnlyList<(string Path, string Content)> FilesOf(string stateRoot) =>
        [
            .. Directory.EnumerateFiles(stateRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(path => (
                path,
                path.EndsWith(".part.mp3", StringComparison.Ordinal)
                    ? new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture)
                    : Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))))),
        ];

        /// <inheritdoc/>
        public void Dispose()
        {
            // A blocked step goes on when it is released; the end of its host then waits for its preparation.
            this._holds.ForEach(hold => hold.Dispose());
            while (this._hosts.TryPop(out ProgrammeRig? host))
            {
                host.Dispose();
            }
        }

        private static string EnclosurePath(int episode) => ProgrammeRig.EnclosurePathPrefix + episode + ".mp3";

        private string OrderPathOf(string blockId) => Path.Combine(this.Host.Host.StateRoot, "running-orders", blockId + ".json");

        /// <summary>
        /// Stores the episodes, the newest one first: the long one and a short one, which leave the first block no time for a third, then
        /// those that have to be downloaded, two minutes each by the feed.
        /// </summary>
        /// <returns>The file name of the long one.</returns>
        private async Task<string> SeedEpisodesAsync()
        {
            ProgrammeRig rig = this.Host;
            Block first = this._blocks[0];
            double longSeconds = (first.End - first.PlannedStart - TimeSpan.FromMinutes(6)).TotalSeconds;
            EpisodeRecord onAir = rig.Episode(LongEpisode, storedFrames: 25, tag: "long") with { Seconds = longSeconds };
            EpisodeRecord[] episodes =
            [
                onAir,
                rig.Episode(RestOfTheBlockEpisode, storedFrames: 25, tag: "short") with { Seconds = 329 },
                .. Enumerable.Range(NewestEpisode, LastEpisode - NewestEpisode + 1).Select(n => rig.Episode(n, feedSeconds: 120)),
            ];
            await rig.SeedEpisodesAsync([.. episodes.Select((e, index) => e with { PublishedAt = e.PublishedAt?.AddMinutes(-index) })]).ConfigureAwait(false);
            for (int number = NewestEpisode; number <= LastEpisode; number++)
            {
                rig.Enclosures.Script(EnclosurePath(number), ClipAnswer.Bytes(GeneratedMp3.Build(25, "episode " + number)));
            }

            return onAir.Sha256 + ".mp3";
        }

        /// <summary>
        /// Whether the preparation of a block has ended: it has a running order or a record of its own, and its checkpoints are gone, which is
        /// the last thing that a preparation does on disk; or the scheduler has reported its failure.
        /// </summary>
        private bool HasSettled(string blockId) =>
            (!Directory.Exists(Path.Combine(this.Host.Host.StateRoot, "checkpoints", blockId))
                && (File.Exists(this.OrderPathOf(blockId)) || this.RecordsOf(blockId).Any(r => r.IsProgrammeLevel)))
            || this.LinesOf($"Scheduled preparation of {blockId} failed.") > 0;

        /// <summary>
        /// Whether a block has ended on air by its records. A playout that has failed or stopped counts too, so the wait for it ends and the
        /// checks tell what is missing.
        /// </summary>
        private bool HasAired(string blockId) =>
            this.Host.Services.GetRequiredService<AsRunIndex>().HasEnded(blockId, File.Exists(this.OrderPathOf(blockId)) ? Parse(this.OrderTextOf(blockId)) : null)
            || this.LinesOf($"Playout of programme {blockId} failed.") > 0
            || this.Host.Services.GetRequiredService<PlayoutService>().ExecuteTask is { IsCompleted: true };
    }

    /// <summary>
    /// A player on the fake clock that notes the start of each play. A play moves the clock by its lead-in and its length and succeeds; the
    /// one that is to be held waits for the release first, and a stop of the host ends it.
    /// </summary>
    /// <param name="time">The clock.</param>
    private sealed class HoldingPlayer(TrackingTimeProvider time) : IAudioPlayer
    {
        private readonly ConcurrentQueue<string> _started = new();
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile Func<string, bool> _isHeld = _ => false;
        private volatile bool _held;

        /// <summary>Gets the audio key of each play that has begun.</summary>
        public IReadOnlyCollection<string> Started => this._started;

        /// <summary>Gets a value indicating whether a play waits for the release.</summary>
        public bool IsHeld => this._held;

        /// <summary>Holds the play of a file.</summary>
        /// <param name="file">The file name; null for the next play, whatever it is.</param>
        public void HoldAt(string? file) => this._isHeld = file is null ? _ => true : name => name == file;

        /// <summary>Lets every play go on from now on.</summary>
        public void Release() => this._released.TrySetResult();

        /// <inheritdoc/>
        public async Task<bool> PlayAsync(string audioPath, double seconds, double volume, TimeSpan leadIn, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            this._started.Enqueue(Path.GetFileNameWithoutExtension(audioPath));
            if (this._isHeld(Path.GetFileName(audioPath)))
            {
                this._held = true;
                await this._released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            time.Advance(leadIn + TimeSpan.FromSeconds(seconds));
            return true;
        }

        /// <inheritdoc/>
        public Task<bool> SetSinkMuteAsync(bool muted, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    /// <summary>
    /// A logger of the select step whose next line on a choice, once asked for, blocks the step until the end of this logger; every other
    /// line passes, also in a later start.
    /// </summary>
    /// <param name="ending">The test's token, which also ends the block.</param>
    private sealed class HeldSelectLogger(CancellationToken ending) : ILogger<SelectExecutor>, IDisposable
    {
        private readonly TaskCompletionSource _released = new();
        private int _holdsNext;
        private volatile bool _held;

        /// <summary>Gets a value indicating whether the step is blocked, or was.</summary>
        public bool IsHeld => this._held;

        /// <summary>Blocks the next choice.</summary>
        public void HoldNext() => Volatile.Write(ref this._holdsNext, 1);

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
            if (formatter(state, exception).StartsWith("Select chose ", StringComparison.Ordinal) && Interlocked.Exchange(ref this._holdsNext, 0) == 1)
            {
                this._held = true;
                this._released.Task.Wait(ending);
            }
        }
    }
}
