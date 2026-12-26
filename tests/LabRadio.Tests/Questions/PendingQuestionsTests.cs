// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the state behind the questions: an answer whose caller leaves changes all of it or nothing, the list of closed questions has
/// a fixed length, and the host stop ends a session that nobody answered.
/// </summary>
public sealed class PendingQuestionsTests
{
    private const int ClosedKept = 64;
    private const string Accepted = "accepted";
    private const string AlreadyAnswered = "already_answered";
    private const string Answered = "answered";
    private const string UnknownQuestion = "unknown_question";
    private const string Yes = "yes";
    private const string No = "no";

    /// <summary>An answer that is cancelled while another one holds the lock changes nothing: its question stays open and takes another choice.</summary>
    [Fact]
    public async Task Answer_CancelledInTheWaitForTheLock_LeavesTheQuestionOpenAsync()
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        ReadHookClock clock = new();
        WorkflowHold hold = new();
        using CancellationTokenSource leaving = new();
        using QuestionRig rig = await StartAsync(clock);
        string other = await rig.AskAsync();
        string id = await rig.AskAsync();

        // The other answer reads the clock under the lock, and keeps the lock until the release.
        clock.OnNextRead(() => hold.WaitAsync(ending).GetAwaiter().GetResult());
        Task<string> otherAnswer = Task.Run(() => rig.AnswerAsync(other, Yes), ending);
        await hold.Reached.WaitAsync(ending);

        // Act
        Task<string> cancelled = rig.Questions.AnswerAsync(id, Yes, leaving.Token);
        bool waited = !cancelled.IsCompleted;
        await leaving.CancelAsync();
        await ((Task)cancelled).WaitAsync(ending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        hold.Release();
        string otherReply = await otherAnswer.WaitAsync(ending);
        IReadOnlyList<OpenQuestion> open = await rig.Questions.ListAsync(ending);
        string reply = await rig.AnswerAsync(id, No);

        // Assert
        Assert.True(waited, "The answer did not wait for the lock.");
        Assert.True(cancelled.IsCanceled, "The wait for the lock did not end by the cancellation.");
        Assert.Equal(Accepted, otherReply);
        Assert.Equal(id, Assert.Single(open).QuestionId);
        Assert.Equal(Accepted, reply);
        Assert.Equal(Answered, await rig.EndedAsync(id));
    }

    /// <summary>An answer that is cancelled after it has taken the lock is still sent, and its question is closed.</summary>
    [Fact]
    public async Task Answer_CancelledUnderTheLock_ClosesTheQuestionAsync()
    {
        // Arrange
        ReadHookClock clock = new();
        using CancellationTokenSource leaving = new();
        using QuestionRig rig = await StartAsync(clock);
        string id = await rig.AskAsync();

        // The answer reads the clock under the lock, after its wait and before the send.
        clock.OnNextRead(leaving.Cancel);

        // Act
        string reply = await rig.Questions.AnswerAsync(id, Yes, leaving.Token).WaitAsync(TestContext.Current.CancellationToken);
        string otherChoice = await rig.AnswerAsync(id, No);

        // Assert
        Assert.True(leaving.IsCancellationRequested);
        Assert.Equal(Accepted, reply);
        Assert.Equal(AlreadyAnswered, otherChoice);
        Assert.Equal(Answered, await rig.EndedAsync(id));
    }

    /// <summary>The list is in the order in which the questions opened, also when an older session made its request later.</summary>
    [Fact]
    public async Task List_OlderSessionOpensLater_IsInTheOrderOfOpeningAsync()
    {
        // Arrange
        WorkflowHold slow = new();
        WorkflowHold quick = new();
        quick.Release();
        Queue<WorkflowHold> holds = new([slow, quick]);
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeRequest(holds.Dequeue()));
        Task<AskResult> asking = rig.Questions.AskAsync();
        await slow.Reached.WaitAsync(TestContext.Current.CancellationToken);
        string first = await rig.AskAsync();
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        slow.Release();
        AskResult second = await asking.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        IReadOnlyList<OpenQuestion> open = await rig.Questions.ListAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([first, second.QuestionId], open.Select(q => q.QuestionId));
    }

    /// <summary>The last 64 closed questions stay known. The next one pushes out the oldest, and only that one.</summary>
    [Fact]
    public async Task Answer_OneClosedQuestionTooMany_ForgetsOnlyTheOldestAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        List<string> closed = [];
        for (int i = 0; i < ClosedKept; i++)
        {
            closed.Add(await CloseAsync(rig));
        }

        string firstWhenFull = await rig.AnswerAsync(closed[0], Yes);

        // Act
        await CloseAsync(rig);

        // Assert
        Assert.Equal(Accepted, firstWhenFull);
        Assert.Equal(UnknownQuestion, await rig.AnswerAsync(closed[0], Yes));
        Assert.Equal(Accepted, await rig.AnswerAsync(closed[1], Yes));
    }

    /// <summary>The host stop ends the session of an open question while the clock stands still: its span has ended, and the question is forgotten without an end of its own.</summary>
    [Fact]
    public async Task Stop_OneOpenQuestion_EndsItsSessionAsync()
    {
        // Arrange
        const string SessionSpan = "workflow.session";
        using QuestionRig rig = await QuestionRig.StartAsync();
        string id = await rig.AskAsync();
        bool endedBefore = rig.SpansOf(id).Any(s => s.DisplayName == SessionSpan);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.False(endedBefore);
        Assert.Single(rig.SpansOf(id), s => s.DisplayName == SessionSpan);
        Assert.Empty(rig.EndsOf(id));
        Assert.Equal(UnknownQuestion, await rig.AnswerAsync(id, Yes));
    }

    /// <summary>Asks a question, answers it with yes and waits for its end.</summary>
    private static async Task<string> CloseAsync(QuestionRig rig)
    {
        string id = await rig.AskAsync().ConfigureAwait(false);
        Assert.Equal(Accepted, await rig.AnswerAsync(id, Yes).ConfigureAwait(false));
        await rig.EndedAsync(id).ConfigureAwait(false);
        return id;
    }

    /// <summary>Starts a rig whose questions, and nothing else in the host, read this clock.</summary>
    private static Task<QuestionRig> StartAsync(ReadHookClock clock) => QuestionRig.StartAsync(
        configure: builder => builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<PendingQuestions>(services, clock)));

    /// <summary>A clock that stands still and can run an action inside the next read of its timestamp, on the thread of the reader.</summary>
    private sealed class ReadHookClock : TimeProvider
    {
        private Action? _onNextRead;

        public void OnNextRead(Action action) => Interlocked.Exchange(ref this._onNextRead, action);

        public override DateTimeOffset GetUtcNow() => QuestionRig.StartAt;

        public override long GetTimestamp()
        {
            Interlocked.Exchange(ref this._onNextRead, null)?.Invoke();
            return 0;
        }
    }
}
