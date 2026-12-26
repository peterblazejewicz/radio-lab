// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for two ends of one question that come together or one directly after the other: exactly one of them reaches the session. Each
/// session waits between its response and its output until both sides are done, so a second response always ends it as failed. One host
/// takes all runs of a test, one after another, and each run ends before the next one asks.
/// </summary>
public sealed class QuestionRaceTests
{
    private const int ConcurrentRuns = 100;
    private const int OrderedRuns = 10;
    private const string Accepted = "accepted";
    private const string AlreadyAnswered = "already_answered";
    private const string Answered = "answered";
    private const string Expired = "expired";
    private const string Yes = "yes";
    private const string No = "no";

    private static readonly Answer s_yes = new(Yes, Expired: false);
    private static readonly Answer s_no = new(No, Expired: false);
    private static readonly Answer s_default = new("not_sure", Expired: true);
    private static readonly TimeSpan s_tick = TimeSpan.FromTicks(1);

    /// <summary>The time from a sweep to a question whose expiry is the next sweep.</summary>
    private static readonly TimeSpan s_askAfterSweep = QuestionRig.SweepInterval - QuestionRig.Lifetime;

    /// <summary>Holds the session of the present run between its response and its output.</summary>
    private WorkflowHold _hold = new();

    /// <summary>The responses that reached the session of the present run.</summary>
    private ConcurrentQueue<Answer> _responses = new();

    /// <summary>An answer that starts together with the clock step to the expiry and its sweep: either one ends the question, and the reply says which.</summary>
    [Fact]
    public async Task Answer_TogetherWithTheSweep_OneOfThemEndsTheQuestionAsync()
    {
        // Arrange
        using QuestionRig rig = await this.StartAsync();
        List<(string Id, string Reply, Answer[] Responses)> runs = [];

        // Act
        for (int run = 0; run < ConcurrentRuns; run++)
        {
            rig.Time.Advance(s_askAfterSweep);
            string id = await rig.AskAsync();
            string reply = string.Empty;
            await RaceAsync(
                async () => reply = await rig.AnswerAsync(id, Yes).ConfigureAwait(false),
                () => StepAndSweepAsync(rig, QuestionRig.Lifetime));
            await this.EndAsync(rig, id);
            runs.Add((id, reply, [.. this._responses]));
        }

        await rig.Host.StopAsync();

        // Assert
        int answers = runs.Count(r => r.Reply == Accepted);
        TestContext.Current.TestOutputHelper?.WriteLine($"The answer came first in {answers} runs, the sweep in {ConcurrentRuns - answers}.");
        Assert.All(runs, run =>
        {
            Assert.True(run.Reply is Accepted or Expired, $"The reply was \"{run.Reply}\".");
            Assert.Equal([run.Reply == Accepted ? Answered : Expired], rig.EndsOf(run.Id));
            Assert.Equal([run.Reply == Accepted ? s_yes : s_default], run.Responses);
        });
    }

    /// <summary>Two different answers that start together: one is accepted and reaches the session, the other one is refused.</summary>
    [Fact]
    public async Task Answer_TogetherWithAnotherAnswer_OneIsAcceptedAsync()
    {
        // Arrange
        using QuestionRig rig = await this.StartAsync();
        List<(string Id, string YesReply, string NoReply, Answer[] Responses)> runs = [];

        // Act
        for (int run = 0; run < ConcurrentRuns; run++)
        {
            string id = await rig.AskAsync();
            string yesReply = string.Empty;
            string noReply = string.Empty;
            await RaceAsync(
                async () => yesReply = await rig.AnswerAsync(id, Yes).ConfigureAwait(false),
                async () => noReply = await rig.AnswerAsync(id, No).ConfigureAwait(false));
            await this.EndAsync(rig, id);
            runs.Add((id, yesReply, noReply, [.. this._responses]));
        }

        await rig.Host.StopAsync();

        // Assert
        int first = runs.Count(r => r.YesReply == Accepted);
        TestContext.Current.TestOutputHelper?.WriteLine($"The first answer was accepted in {first} runs, the second one in {ConcurrentRuns - first}.");
        Assert.All(runs, run =>
        {
            bool yesFirst = run.YesReply == Accepted;
            Assert.Equal(yesFirst ? (Accepted, AlreadyAnswered) : (AlreadyAnswered, Accepted), (run.YesReply, run.NoReply));
            Assert.Equal([Answered], rig.EndsOf(run.Id));
            Assert.Equal([yesFirst ? s_yes : s_no], run.Responses);
        });
    }

    /// <summary>An answer just before the expiry, then the sweep at the expiry while the session has no output yet: the question ends with the answer.</summary>
    [Fact]
    public async Task Sweep_AfterAnAnswer_LeavesTheAnswerAsync()
    {
        // Arrange
        using QuestionRig rig = await this.StartAsync();
        List<(string Id, string Reply, Answer[] Responses)> runs = [];

        // Act
        for (int run = 0; run < OrderedRuns; run++)
        {
            rig.Time.Advance(s_askAfterSweep);
            string id = await rig.AskAsync();
            rig.Time.Advance(QuestionRig.Lifetime - s_tick);
            string reply = await rig.AnswerAsync(id, Yes);
            await StepAndSweepAsync(rig, s_tick);
            await this.EndAsync(rig, id);
            runs.Add((id, reply, [.. this._responses]));
        }

        await rig.Host.StopAsync();

        // Assert
        Assert.All(runs, run =>
        {
            Assert.Equal(Accepted, run.Reply);
            Assert.Equal([Answered], rig.EndsOf(run.Id));
            Assert.Equal([s_yes], run.Responses);
        });
    }

    /// <summary>The sweep at the expiry, then an answer while the session has no output yet: the answer is refused and the question ends with its default.</summary>
    [Fact]
    public async Task Answer_AfterTheSweep_IsRefusedAsync()
    {
        // Arrange
        using QuestionRig rig = await this.StartAsync();
        List<(string Id, string Reply, Answer[] Responses)> runs = [];

        // Act
        for (int run = 0; run < OrderedRuns; run++)
        {
            rig.Time.Advance(s_askAfterSweep);
            string id = await rig.AskAsync();
            rig.Time.Advance(QuestionRig.Lifetime);
            await this._hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
            string reply = await rig.AnswerAsync(id, Yes);
            await this.EndAsync(rig, id);
            runs.Add((id, reply, [.. this._responses]));
        }

        await rig.Host.StopAsync();

        // Assert
        Assert.All(runs, run =>
        {
            Assert.Equal(Expired, run.Reply);
            Assert.Equal([Expired], rig.EndsOf(run.Id));
            Assert.Equal([s_default], run.Responses);
        });
    }

    /// <summary>Runs both sides on the thread pool; neither starts before both threads are there.</summary>
    private static async Task RaceAsync(Func<Task> one, Func<Task> other)
    {
        CancellationToken ending = TestContext.Current.CancellationToken;
        using Barrier start = new(participantCount: 2);
        await Task.WhenAll(Task.Run(() => RunAsync(one), ending), Task.Run(() => RunAsync(other), ending)).ConfigureAwait(false);

        Task RunAsync(Func<Task> side)
        {
            start.SignalAndWait(ending);
            return side();
        }
    }

    /// <summary>
    /// Steps the clock to the next sweep of the host and sweeps once more at the same time. The host's own sweep gives no sign when it
    /// finds nothing to end; the second one does, so the question has ended when this returns.
    /// </summary>
    private static async Task StepAndSweepAsync(QuestionRig rig, TimeSpan step)
    {
        rig.Time.Advance(step);
        await rig.Questions.SweepAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lets the session of the present run go on to its output, and waits for its end.</summary>
    private async Task EndAsync(QuestionRig rig, string id)
    {
        this._hold.Release();
        await rig.EndedAsync(id).ConfigureAwait(false);
    }

    /// <summary>Starts a rig that gives each session a hold and a list of responses of its own.</summary>
    private Task<QuestionRig> StartAsync() => QuestionRig.StartAsync(() =>
    {
        this._hold = new();
        this._responses = new();
        return QuestionTestWorkflows.WaitsBeforeOutput(this._hold, this._responses);
    });
}
