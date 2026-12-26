// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using LabRadio.Director.Host.Configuration;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Questions;

/// <summary>How the start of a question ended.</summary>
internal enum AskOutcome
{
    /// <summary>The question is open.</summary>
    Asked,

    /// <summary>No place is free, so no session was started.</summary>
    TooManyOpen,

    /// <summary>The session failed or ended before its question was open; its error line is written.</summary>
    Failed,

    /// <summary>The host stops, so no session was started, or the one that was still starting is ended.</summary>
    Stopping,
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
/// <param name="lifetime">The host lifetime: no session starts and no question opens once the host stops.</param>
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

    /// <summary>The error code of an answer to a question that is not known, or no longer.</summary>
    public const string UnknownQuestion = "unknown_question";

    /// <summary>The error code of another choice, or none, for a question that has its answer.</summary>
    public const string AlreadyAnswered = "already_answered";

    /// <summary>The error code of an answer to a question whose lifetime has passed.</summary>
    public const string AlreadyExpired = "expired";

    /// <summary>The error code of an answer to an open question that is none of its choices.</summary>
    public const string InvalidAnswer = "invalid_answer";

    /// <summary>The error code of an answer to a question whose session failed or did not take the response.</summary>
    public const string QuestionFailed = "question_failed";

    private const string Answered = "answered";
    private const string Expired = "expired";
    private const string Failed = "failed";

    /// <summary>The type of a failure without an exception.</summary>
    private const string NoException = "none";

    /// <summary>The number of questions that can start or be open at the same time.</summary>
    private const int Places = 8;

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
    /// Starts a session with the stub question, when a place is free, and waits until the question is open, its session has ended without
    /// it or the host stops. It takes no token: a client that leaves changes nothing.
    /// </summary>
    /// <returns>The result.</returns>
    public async Task<AskResult> AskAsync()
    {
        Session session;
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return new AskResult(AskOutcome.Stopping, null);
            }

            if (this._sessions.Count(s => s.Closed is null) >= Places)
            {
                return new AskResult(AskOutcome.TooManyOpen, null);
            }

            // The start only queues the question. It runs in the caller's activity, so the spans and the log lines of the session are in the caller's trace.
            StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow(), Question.Stub, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            session = new Session(run, CancellationTokenSource.CreateLinkedTokenSource(this._stop.Token));
            this._sessions.Add(session);
            session.Watch = this.WatchAsync(session);
        }
        finally
        {
            this._lock.Release();
        }

        return await session.Started.Task.ConfigureAwait(false);
    }

    /// <summary>Answers a question. Both texts are untrusted and only compared.</summary>
    /// <param name="questionId">The question id.</param>
    /// <param name="choice">The choice.</param>
    /// <param name="cancellationToken">Ends only the wait for the lock.</param>
    /// <returns><see cref="Accepted"/> or one of the error codes of this class.</returns>
    public async Task<string> AnswerAsync(string? questionId, string? choice, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._closed.FirstOrDefault(c => c.QuestionId == questionId) is { } closed)
            {
                return closed.End switch
                {
                    Answered => choice == closed.Choice ? Accepted : AlreadyAnswered,
                    Expired => AlreadyExpired,
                    _ => QuestionFailed,
                };
            }

            if (this._sessions.Find(s => s is { Request: { } request, Closed: null } && request.RequestId == questionId) is not { } session)
            {
                return UnknownQuestion;
            }

            if (this.TimeLeft(session) <= TimeSpan.Zero)
            {
                return AlreadyExpired;
            }

            if (choice is null || !session.Question!.Choices.Contains(choice))
            {
                return InvalidAnswer;
            }

            return await this.SendAsync(session, new Answer(choice, Expired: false)).ConfigureAwait(false) ? Accepted : QuestionFailed;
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

    /// <summary>
    /// Ends each open question whose lifetime has passed with its default. A failure for one question gives an error line and leaves it open
    /// for the next sweep; the others end.
    /// </summary>
    /// <param name="cancellationToken">Ends only the wait for the lock.</param>
    /// <returns>A task that completes when each open question was looked at.</returns>
    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (Session session in this._sessions.Where(s => s is { Request: not null, Closed: null }))
            {
                try
                {
                    if (this.TimeLeft(session) <= TimeSpan.Zero)
                    {
                        // A send that fails has closed its question too, and its watch task writes the line.
                        await this.SendAsync(session, new Answer(session.Question!.Default, Expired: true)).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError("Sweep of question {QuestionId} failed ({Failure})", session.Request!.RequestId, TypeOf(ex));
                }
            }
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Forgets and ends every session. One without a response is counted, and its caller gets the reply when it still waits for the start; a
    /// closed question whose session still works gets its line here, and its watch task then writes none.
    /// </summary>
    /// <returns>A task that completes when every watch task has ended.</returns>
    public async Task StopAsync()
    {
        Session[] sessions = [];
        try
        {
            await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                sessions = [.. this._sessions];
                this._sessions.Clear();

                // Before any line, because a log provider can throw and the web server waits for these callers. An open question has replied.
                foreach (Session session in sessions)
                {
                    session.Started.TrySetResult(new AskResult(AskOutcome.Stopping, null));
                }

                foreach (Session session in sessions.Where(s => s.Closed is not null))
                {
                    this.LogEnd(session.Closed!, session.SendFailure);
                }
            }
            finally
            {
                // Released before the wait: each watch task takes the lock at its end.
                this._lock.Release();
            }

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Host stop ended {Count} question sessions without a response", sessions.Count(s => s.Closed is null));
            }
        }
        finally
        {
            // Also after a line that could not be written: no session outlives the stop.
            await this._stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(sessions.Select(s => s.Watch)).ConfigureAwait(false);
        }
    }

    /// <summary>The time left of a seen question on the monotonic clock; zero or less when it has expired.</summary>
    private TimeSpan TimeLeft(Session session) => settings.Value.Lifetime - time.GetElapsedTime(session.Start);

    /// <summary>
    /// The only path of a response into a session: sends it and closes the question. The caller holds the lock and has checked under it that
    /// the question is open. The send only queues the response. When it throws, the question is closed as failed and its session ends.
    /// </summary>
    /// <returns>Whether the session took the response.</returns>
    private async Task<bool> SendAsync(Session session, Answer answer)
    {
        try
        {
            await session.Run.SendResponseAsync(session.Request!.CreateResponse(answer)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            session.SendFailure = ex;
            this.Close(session, Failed, choice: null);

            // The watch task releases the session outside the lock. It disposes the source only after it has taken the session off the list.
            await session.Ending.CancelAsync().ConfigureAwait(false);
            return false;
        }

        this.Close(session, answer.Expired ? Expired : Answered, answer.Choice);
        return true;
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

    /// <summary>
    /// Reads the events of a session to its output, its first error, the end of the events, a failed send or the stop, then releases it and
    /// settles its question. An exception on the way makes the session a failed one, so the session is always settled.
    /// </summary>
    private async Task WatchAsync(Session session)
    {
        using CancellationTokenSource ending = session.Ending;
        bool output = false;
        Exception? failure = null;
        try
        {
            await using (session.Run.ConfigureAwait(false))
            {
                await foreach (WorkflowEvent evt in session.Run.WatchStreamAsync(ending.Token).ConfigureAwait(false))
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
        }
        catch (Exception ex)
        {
            // A failure of the release does not hide the one that ended the session.
            failure ??= ex;
        }

        await this.SettleAsync(session, output, failure).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the question of a session: its lifetime starts. Once the host stops it opens none: the stop ends the session as one that still
    /// starts.
    /// </summary>
    private async Task OpenAsync(Session session, ExternalRequest request)
    {
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return;
            }

            session.Question = request.Data.As<Question>();
            session.AskedAt = time.GetUtcNow();
            session.Start = time.GetTimestamp();

            // Last, because the request makes the question open.
            session.Request = request;
            session.Started.SetResult(new AskResult(AskOutcome.Asked, request.RequestId));
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Takes an ended session off the list and writes the end of its question, or that it never had one, which the caller of the start waits
    /// for. A session that the stop has forgotten gets no line.
    /// </summary>
    private async Task SettleAsync(Session session, bool output, Exception? failure)
    {
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (!this._sessions.Remove(session))
            {
                return;
            }

            if (session.Request is null)
            {
                this.SettleStart(session, failure);
                return;
            }

            if (session.Closed is null)
            {
                this.Close(session, Failed, choice: null);
            }
            else if (!output || failure is not null)
            {
                session.Closed.End = Failed;
            }

            // A session that failed first also refuses the send that comes later, so its own failure counts.
            this.LogEnd(session.Closed!, failure ?? session.SendFailure);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Replies to the caller of a session that ended before its question was open; the caller holds the lock. It is a failed start with an
    /// error line, but not once the host stops.
    /// </summary>
    private void SettleStart(Session session, Exception? failure)
    {
        AskOutcome outcome = lifetime.ApplicationStopping.IsCancellationRequested ? AskOutcome.Stopping : AskOutcome.Failed;
        try
        {
            if (outcome == AskOutcome.Failed)
            {
                logger.LogError("Question session {SessionId} failed before its request ({Failure})", session.Run.SessionId, TypeOf(failure));
            }
        }
        finally
        {
            // Also after a line that could not be written: the session is off the list, so nothing else replies to the caller.
            session.Started.SetResult(new AskResult(outcome, null));
        }
    }

    /// <summary>Writes how a closed question ended; the caller holds the lock and has taken the session off the list, so no line comes twice.</summary>
    private void LogEnd(ClosedQuestion closed, Exception? failure)
    {
        if (closed.End == Failed)
        {
            logger.LogError("Question {QuestionId} ended: {End} ({Failure})", closed.QuestionId, closed.End, TypeOf(failure));
        }
        else if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Question {QuestionId} ended: {End}", closed.QuestionId, closed.End);
        }
    }

    /// <summary>
    /// The type of a failure for a log line, that of the original exception when it comes in the wrapper of a reflection call. Only the
    /// type, because the text of an exception can hold anything.
    /// </summary>
    private static string TypeOf(Exception? failure) =>
        ((failure as TargetInvocationException)?.InnerException ?? failure)?.GetType().Name ?? NoException;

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
    private sealed class Session(StreamingRun run, CancellationTokenSource ending)
    {
        public StreamingRun Run { get; } = run;

        /// <summary>Gets the source that ends the reading of the events: at the stop, or after a failed send. The watch task disposes it.</summary>
        public CancellationTokenSource Ending { get; } = ending;

        /// <summary>Gets the result for the caller of the start: the question is open, or the session ended before that. It is set under the lock.</summary>
        public TaskCompletionSource<AskResult> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Watch { get; set; } = Task.CompletedTask;

        /// <summary>Gets or sets the request, whose id is the question id; null until the host sees it, as the next three are unset until then.</summary>
        public ExternalRequest? Request { get; set; }

        public Question? Question { get; set; }

        public DateTimeOffset AskedAt { get; set; }

        /// <summary>Gets or sets the timestamp at which the lifetime starts.</summary>
        public long Start { get; set; }

        /// <summary>Gets or sets the exception of the send; null when none was thrown.</summary>
        public Exception? SendFailure { get; set; }

        /// <summary>Gets or sets the closed question; null while the question is open.</summary>
        public ClosedQuestion? Closed { get; set; }
    }
}
