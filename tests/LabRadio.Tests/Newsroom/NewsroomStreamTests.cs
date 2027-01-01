// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using AGUI.Abstractions;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>Tests for what the clients of the newsroom stream get beside a programme, and in a time without a change.</summary>
public sealed class NewsroomStreamTests
{
    private const int QuietSeconds = 10;

    /// <summary>
    /// Two clients that are there from the start get every change of a recorded programme, in the same order. A third one that joins in the
    /// middle first gets the states of that moment, and then the same changes as the others.
    /// </summary>
    /// <param name="joinsAt">
    /// The seconds of a time limit in the preparation: the third client joins where the first step with this limit begins, and the director
    /// waits for it. In this order: the news, the first text, its recording, the pairs or the episode, and the running order.
    /// </param>
    [Theory]
    [InlineData(600)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(180)]
    public async Task Programme_ThreeClients_GetTheSameChangesFromTheMomentTheyJoinAsync(int joinsAt)
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        using TimerHold moment = rig.Programme.Time.HoldNextTimer(TimeSpan.FromSeconds(joinsAt));
        int before = rig.Changes.Kept.Count - 1;
        using NewsroomStream first = await NewsroomStream.OpenAsync(rig.Programme.Host);
        using NewsroomStream second = await NewsroomStream.OpenAsync(rig.Programme.Host);
        await first.StatesAsync(1);
        await second.StatesAsync(1);

        // Act
        Task programme = Task.Run(() => rig.RunProgrammeAsync(), TestContext.Current.CancellationToken);
        await moment.WaitForTimerAsync();
        int earliest = rig.Changes.Kept.Count - 1;
        using NewsroomStream third = await NewsroomStream.OpenAsync(rig.Programme.Host);
        string firstOfThird = (await third.StatesAsync(1))[0];
        int latest = rig.Changes.Kept.Count - 1;
        moment.Dispose();
        await programme.ConfigureAwait(true);

        // Assert
        string[] changes = [.. rig.Changes.Kept.Select(NewsroomChanges.Json)];

        // Two steps of the preparation run side by side, so the states can change while the third client joins.
        int joined = Array.IndexOf(changes, firstOfThird, earliest, latest - earliest + 1);
        Assert.InRange(joined, before + 1, changes.Length - 2);
        Assert.Equal(changes[before..], await first.StatesAsync(changes.Length - before));
        Assert.Equal(changes[before..], await second.StatesAsync(changes.Length - before));
        Assert.Equal(changes[joined..], await third.StatesAsync(changes.Length - joined));
    }

    /// <summary>
    /// In a minute without a change a client gets the present states six times, once every ten seconds, also when the wall clock is set
    /// meanwhile.
    /// </summary>
    [Fact]
    public async Task Stream_MinuteWithoutAChange_GivesThePresentStatesSixTimesAsync()
    {
        // Arrange
        using TrackingTimeProvider time = new(PlayoutRig.StartAt - TimeSpan.FromHours(1));
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        NewsroomStatus status = host.Services.GetRequiredService<NewsroomStatus>();
        status.NoBlock.Fail(PersonaId.Playout);
        string present = NewsroomChanges.Json(NewsroomChanges.Present(status));
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host);
        await stream.StatesAsync(1);

        // Each event starts one timer for the next, and the first states had been waiting, so theirs has already ended.
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(QuietSeconds), TestContext.Current.CancellationToken);

        // Act
        List<(int Second, string States)> repeated = [];
        for (int second = QuietSeconds; second <= 60; second += QuietSeconds)
        {
            time.StepWallClock(TimeSpan.FromHours(second % 20 == 0 ? 2 : -2));
            await time.AdvanceTimerAsync(TimeSpan.FromSeconds(QuietSeconds));
            repeated.Add((second, NewsroomStream.StatesOf(await stream.NextAsync()).ToJsonString()));
        }

        // Assert
        Assert.Equal([(10, present), (20, present), (30, present), (40, present), (50, present), (60, present)], repeated);
    }

    /// <summary>
    /// A client that has not read for longer than the quiet time first gets the changes that wait, one by one, and the present states again
    /// only ten seconds after the last of them.
    /// </summary>
    [Fact]
    public async Task RunStreaming_ChangesWaitAtTheEndOfTheQuietTime_ComeBeforeTheRepeatAsync()
    {
        // Arrange
        TimeSpan quietTime = TimeSpan.FromSeconds(QuietSeconds);
        using TrackingTimeProvider time = new(PlayoutRig.StartAt);
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(time);
        NewsroomStatusAgent agent = Agent(status, time);
        await using IAsyncEnumerator<AgentResponseUpdate> run = agent.RunStreamingAsync(cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await run.MoveNextAsync();
        using PersonaWork work = status.NoBlock.Begin(PersonaId.Voice);
        work.Add(1);
        time.Advance(2 * quietTime);

        // Act
        await run.MoveNextAsync();
        string begun = VoiceOf(run.Current);
        await run.MoveNextAsync();
        string counted = VoiceOf(run.Current);
        await time.WaitForTimersAsync(3, TestContext.Current.CancellationToken);

        // The three events had a timer each. The next one starts another, for the whole quiet time.
        Task<bool> next = run.MoveNextAsync().AsTask();
        await time.AdvanceTimerAsync(quietTime);
        await next.ConfigureAwait(true);

        // Assert
        Assert.Equal(["working 0", "working 1", "working 1"], [begun, counted, VoiceOf(run.Current)]);
    }

    /// <summary>
    /// When changes come at the very end of the quiet time, no states follow newer ones: the count of a persona never goes back. Correct
    /// code passes whatever the order of the threads is.
    /// </summary>
    [Fact]
    public async Task RunStreaming_ChangesAtTheEndOfTheQuietTime_NeverGivesOlderStatesAfterNewerOnesAsync()
    {
        // Arrange
        const int Rounds = 2000;
        FakeTimeProvider time = new();
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(time);
        NewsroomStatusAgent agent = Agent(status, time);
        using PersonaWork work = status.NoBlock.Begin(PersonaId.Voice);
        await using IAsyncEnumerator<AgentResponseUpdate> run = agent.RunStreamingAsync(cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await run.MoveNextAsync();
        List<int> counts = [0];

        // Act
        for (int round = 1; round <= Rounds; round++)
        {
            Task<bool> next = run.MoveNextAsync().AsTask();
            Task quiet = Task.Run(() => time.Advance(TimeSpan.FromSeconds(QuietSeconds)), TestContext.Current.CancellationToken);
            work.Add(1);
            work.Add(1);
            await quiet.ConfigureAwait(true);
            await next.ConfigureAwait(true);
            counts.Add(CountOf(run.Current));
            while (counts[^1] < 2 * round)
            {
                await run.MoveNextAsync();
                counts.Add(CountOf(run.Current));
            }
        }

        // Assert
        Assert.Equal(counts.Order(), counts);
        Assert.Equal(Enumerable.Range(0, (2 * Rounds) + 1), counts.Distinct());
    }

    private static NewsroomStatusAgent Agent(NewsroomStatus status, TimeProvider time) =>
        new(status, time, NullLogger<NewsroomStatusAgent>.Instance, cut: () => { }, stopping: CancellationToken.None);

    private static JsonNode Voice(AgentResponseUpdate update)
    {
        StateSnapshotEvent states = Assert.IsType<StateSnapshotEvent>(update.AsChatResponseUpdate().RawRepresentation);
        return JsonNode.Parse(states.Snapshot.GetRawText())!["personas"]!.AsArray().Single(p => (string?)p!["id"] == "voice")!;
    }

    private static string VoiceOf(AgentResponseUpdate update) => $"{Voice(update)["state"]} {Voice(update)["count"]}";

    private static int CountOf(AgentResponseUpdate update) => (int)Voice(update)["count"]!;
}
