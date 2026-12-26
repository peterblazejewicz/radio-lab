// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Mcp;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Questions;

/// <summary>How the start of a question ended.</summary>
internal enum AskOutcome
{
    /// <summary>The question is open.</summary>
    Asked,
}

/// <summary>The result of the start of a question.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="QuestionId">The question id, only with <see cref="AskOutcome.Asked"/>.</param>
internal sealed record AskResult(AskOutcome Outcome, string? QuestionId);

/// <summary>A question that can be answered now.</summary>
/// <param name="QuestionId">The question id.</param>
/// <param name="Question">The question.</param>
/// <param name="AskedAt">The time of asking (UTC), only shown.</param>
/// <param name="SecondsLeft">The whole seconds left, rounded up.</param>
internal sealed record OpenQuestion(string QuestionId, Question Question, DateTimeOffset AskedAt, int SecondsLeft);

/// <summary>
/// The questions to the operator, in memory only: one workflow session per question, and the last closed questions with their ends. Every
/// change is made under one lock, and one method sends every response, so a session gets at most one. Each session has a watch task, which
/// reads its events to its end, releases it and then writes the end of the question to the log.
/// </summary>
/// <param name="workflow">Builds the workflow of one question.</param>
/// <param name="settings">The question settings.</param>
/// <param name="time">The clock.</param>
/// <param name="lifetime">The host lifetime: no session starts once the host stops.</param>
/// <param name="logger">The logger.</param>
internal sealed class PendingQuestions(
    Func<Microsoft.Agents.AI.Workflows.Workflow> workflow,
    IOptions<QuestionSettings> settings,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<PendingQuestions> logger) : IDisposable
{
    /// <summary>The reply to an answer that was handed to the session.</summary>
    public const string Accepted = "accepted";

    private const string Answered = "answered";
    private const string Expired = "expired";
    private const string Failed = "failed";

    /// <summary>The type of a failure without an exception.</summary>
    private const string NoException = "none";

    /// <summary>The number of closed questions that stay known.</summary>
    private const int ClosedKept = 64;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The sessions whose end is not known yet.</summary>
    private readonly List<Session> _sessions = [];

    /// <summary>The last closed questions, the oldest first.</summary>
    private readonly Queue<ClosedQuestion> _closed = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        this._lock.Dispose();
        this._stop.Dispose();
    }

    /// <summary>
    /// Starts a session with the stub question and waits until the question is open. It takes no token: a client that leaves changes nothing.
    /// </summary>
    /// <returns>The result.</returns>
    /// <exception cref="OperationCanceledException">The host stops.</exception>
    public async Task<AskResult> AskAsync()
    {
        Session session;
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            lifetime.ApplicationStopping.ThrowIfCancellationRequested();

            // The start only queues the question. It runs in the caller's activity, so the spans and the log lines of the session are in the caller's trace.
            session = new Session(await InProcessExecution.RunStreamingAsync(workflow(), Question.Stub, cancellationToken: CancellationToken.None).ConfigureAwait(false));
            this._sessions.Add(session);
            session.Watch = this.WatchAsync(session);
        }
        finally
        {
            this._lock.Release();
        }

        return new AskResult(AskOutcome.Asked, await session.Opened.Task.WaitAsync(this._stop.Token).ConfigureAwait(false));
    }

    /// <summary>Answers a question. Both texts are untrusted and only compared.</summary>
    /// <param name="questionId">The question id.</param>
    /// <param name="choice">The choice.</param>
    /// <param name="cancellationToken">Ends only the wait for the lock.</param>
    /// <returns><see cref="Accepted"/> or an error code of <see cref="ToolErrors"/>.</returns>
    public async Task<string> AnswerAsync(string? questionId, string? choice, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._closed.FirstOrDefault(c => c.QuestionId == questionId) is { } closed)
            {
                return closed.End switch
                {
                    Answered => choice == closed.Choice ? Accepted : ToolErrors.AlreadyAnswered,
                    Expired => ToolErrors.Expired,
                    _ => ToolErrors.InternalError,
                };
            }

            if (this._sessions.Find(s => s is { Request: { } request, Closed: null } && request.RequestId == questionId) is not { } session)
            {
                return ToolErrors.UnknownQuestion;
            }

            if (this.TimeLeft(session) <= TimeSpan.Zero)
            {
                return ToolErrors.Expired;
            }

            if (choice is null || !session.Question!.Choices.Contains(choice))
            {
                return ToolErrors.InvalidAnswer;
            }

            await this.SendAsync(session, new Answer(choice, Expired: false)).ConfigureAwait(false);
            return Accepted;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Lists the questions that can be answered now.</summary>
    /// <param name="cancellationToken">Ends only the wait for the lock.</param>
    /// <returns>The questions, the oldest first.</returns>
    public async Task<IReadOnlyList<OpenQuestion>> ListAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<OpenQuestion> open = [];
            foreach (Session session in this._sessions.Where(s => s is { Request: not null, Closed: null }).OrderBy(s => s.Start))
            {
                TimeSpan left = this.TimeLeft(session);
                if (left > TimeSpan.Zero)
                {
                    open.Add(new OpenQuestion(session.Request!.RequestId, session.Question!, session.AskedAt, (int)Math.Ceiling(left.TotalSeconds)));
                }
            }

            return open;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Ends each open question whose lifetime has passed with its default.</summary>
    /// <param name="cancellationToken">Ends only the wait for the lock.</param>
    /// <returns>A task that completes when the responses are sent.</returns>
    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (Session session in this._sessions)
            {
                if (session is { Request: not null, Closed: null } && this.TimeLeft(session) <= TimeSpan.Zero)
                {
                    await this.SendAsync(session, new Answer(session.Question!.Default, Expired: true)).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Forgets and ends every session.</summary>
    /// <returns>A task that completes when every watch task has ended.</returns>
    public async Task StopAsync()
    {
        Task[] watches;
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            watches = [.. this._sessions.Select(s => s.Watch)];
            this._sessions.Clear();
        }
        finally
        {
            // Released before the wait: each watch task takes the lock at its end.
            this._lock.Release();
        }

        await this._stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(watches).ConfigureAwait(false);
    }

    /// <summary>The time left of a seen question on the monotonic clock; zero or less when it has expired.</summary>
    private TimeSpan TimeLeft(Session session) => settings.Value.Lifetime - time.GetElapsedTime(session.Start);

    /// <summary>
    /// The only path of a response into a session: sends it and closes the question. The caller holds the lock and has checked under it that
    /// the question is open. The send only queues the response.
    /// </summary>
    private async Task SendAsync(Session session, Answer answer)
    {
        await session.Run.SendResponseAsync(session.Request!.CreateResponse(answer)).ConfigureAwait(false);
        this.Close(session, answer.Expired ? Expired : Answered, answer.Choice);
    }

    /// <summary>Moves a question to the closed ones; the caller holds the lock.</summary>
    private void Close(Session session, string end, string? choice)
    {
        session.Closed = new ClosedQuestion(session.Request!.RequestId, choice) { End = end };
        this._closed.Enqueue(session.Closed);
        if (this._closed.Count > ClosedKept)
        {
            this._closed.Dequeue();
        }
    }

    /// <summary>Reads the events of a session to its output, its first error, the end of the events or the stop, then releases it and settles its question.</summary>
    private async Task WatchAsync(Session session)
    {
        bool output = false;
        Exception? failure = null;
        await using (session.Run.ConfigureAwait(false))
        {
            await foreach (WorkflowEvent evt in session.Run.WatchStreamAsync(this._stop.Token).ConfigureAwait(false))
            {
                if (evt is RequestInfoEvent seen)
                {
                    await this.OpenAsync(session, seen.Request).ConfigureAwait(false);
                }
                else if (evt is WorkflowOutputEvent)
                {
                    output = true;
                    break;
                }
                else if (evt is ExecutorFailedEvent or WorkflowErrorEvent)
                {
                    // The event of the executor comes first and holds the original exception.
                    failure = evt.Data as Exception;
                    break;
                }
            }
        }

        await this.SettleAsync(session, output, failure).ConfigureAwait(false);
    }

    /// <summary>Opens the question of a session: its lifetime starts.</summary>
    private async Task OpenAsync(Session session, ExternalRequest request)
    {
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            session.Question = request.Data.As<Question>();
            session.AskedAt = time.GetUtcNow();
            session.Start = time.GetTimestamp();

            // Last, because the request makes the question open.
            session.Request = request;
        }
        finally
        {
            this._lock.Release();
        }

        session.Opened.SetResult(request.RequestId);
    }

    /// <summary>Takes an ended session off the list and writes the end of its question. A session that the stop has forgotten gets no line.</summary>
    private async Task SettleAsync(Session session, bool output, Exception? failure)
    {
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (!this._sessions.Remove(session) || session.Request is not { } request)
            {
                return;
            }

            if (output && session.Closed is { } closed)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Question {QuestionId} ended: {End}", request.RequestId, closed.End);
                }

                return;
            }

            if (session.Closed is null)
            {
                this.Close(session, Failed, choice: null);
            }
            else
            {
                session.Closed.End = Failed;
            }

            // Only the type: the text of an exception can hold anything.
            logger.LogError("Question {QuestionId} ended: {End} ({Failure})", request.RequestId, Failed, failure?.GetType().Name ?? NoException);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>A question that takes no answer any more.</summary>
    private sealed class ClosedQuestion(string questionId, string? choice)
    {
        public string QuestionId { get; } = questionId;

        /// <summary>Gets the choice that was sent; null when none was.</summary>
        public string? Choice { get; } = choice;

        /// <summary>Gets or sets how the question ended. An answered or expired one becomes failed when its session fails after the response.</summary>
        public required string End { get; set; }
    }

    /// <summary>The session of one question; every member that can be set is set under the lock.</summary>
    private sealed class Session(StreamingRun run)
    {
        public StreamingRun Run { get; } = run;

        /// <summary>Gets the signal that the question is open; its result is the question id.</summary>
        public TaskCompletionSource<string> Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Watch { get; set; } = Task.CompletedTask;

        /// <summary>Gets or sets the request, whose id is the question id; null until the host sees it, as the next three are unset until then.</summary>
        public ExternalRequest? Request { get; set; }

        public Question? Question { get; set; }

        public DateTimeOffset AskedAt { get; set; }

        /// <summary>Gets or sets the timestamp at which the lifetime starts.</summary>
        public long Start { get; set; }

        /// <summary>Gets or sets the closed question; null while the question is open.</summary>
        public ClosedQuestion? Closed { get; set; }
    }
}
