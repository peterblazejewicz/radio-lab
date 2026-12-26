// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for what happens between the start of the host stop and the end of the sessions. A lifetime that the test controls tells the
/// questions that the stop has begun, while the host, and with it the end of the sessions, waits for the test.
/// </summary>
public sealed class QuestionStopRaceTests
{
    private const string Route = "/control/ask";
    private const string Accepted = "accepted";
    private const string Failed = "failed (InvalidOperationException)";
    private const string Yes = "yes";
    private const string Expired = "expired";
    private const string StopLinePrefix = "Host stop ended ";

    /// <summary>
    /// A request after the stop has begun gets 503 with no body and no error line, and starts no session. This comes before the limit: the
    /// reply is the same when all eight places are taken.
    /// </summary>
    /// <param name="open">The number of open questions, which the stop then ends.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public async Task PostAsk_AfterTheStopHasBegun_Gives503AndStartsNoSessionAsync(int open)
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        int sessions = 0;
        using TestLifetime lifetime = new();
        using QuestionRig rig = await StartAsync(lifetime, () =>
        {
            Interlocked.Increment(ref sessions);
            return QuestionWorkflow.Build();
        });
        for (int i = 0; i < open; i++)
        {
            await rig.AskAsync();
        }

        // Act
        lifetime.StopApplication();
        Task<HttpResponseMessage> request = rig.Host.PostAsync(Route);
        await Task.WhenAny(request, lifetime.ReadAfterTheStop).WaitAsync(ending);
        await rig.Host.StopAsync();

        // Assert
        using HttpResponseMessage response = await request.WaitAsync(ending);
        await AssertUnavailableAsync(response);
        Assert.Equal(open, sessions);
        Assert.Empty(rig.Errors);
        AssertStopLine(open, rig);
    }

    /// <summary>
    /// A session whose request appears after the stop has begun opens no question: the caller gets 503 with no body and no error line, and
    /// the stop counts the session once.
    /// </summary>
    [Fact]
    public async Task PostAsk_RequestAppearsAfterTheStopHasBegun_Gives503AndIsCountedOnceAsync()
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        WorkflowHold hold = new();
        using TestLifetime lifetime = new();
        using QuestionRig rig = await StartAsync(lifetime, () => QuestionTestWorkflows.WaitsBeforeRequest(hold));
        Task<HttpResponseMessage> request = rig.Host.PostAsync(Route);
        await hold.Reached.WaitAsync(ending);

        // Act
        lifetime.StopApplication();
        hold.Release();
        await Task.WhenAny(request, lifetime.ReadAfterTheStop).WaitAsync(ending);
        IReadOnlyList<OpenQuestion> listed = await rig.Questions.ListAsync(ending);
        await rig.Host.StopAsync();

        // Assert
        using HttpResponseMessage response = await request.WaitAsync(ending);
        await AssertUnavailableAsync(response);
        Assert.Empty(listed);
        Assert.Empty(rig.Errors);
        AssertStopLine(1, rig);
    }

    /// <summary>A session that fails before its request, after the stop has begun, gives its caller 503 with no body and no error line, and is not counted.</summary>
    [Fact]
    public async Task PostAsk_SessionFailsAfterTheStopHasBegun_Gives503WithoutAnErrorLineAsync()
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        WorkflowHold hold = new();
        using TestLifetime lifetime = new();
        using QuestionRig rig = await StartAsync(lifetime, () => QuestionTestWorkflows.FailsBeforeRequest(hold));
        Task<HttpResponseMessage> request = rig.Host.PostAsync(Route);
        await hold.Reached.WaitAsync(ending);

        // Act
        lifetime.StopApplication();
        hold.Release();
        await Task.WhenAny(request, lifetime.ReadAfterTheStop).WaitAsync(ending);
        await rig.Host.StopAsync();

        // Assert
        using HttpResponseMessage response = await request.WaitAsync(ending);
        await AssertUnavailableAsync(response);
        Assert.Empty(rig.Errors);
        AssertStopLine(0, rig);
    }

    /// <summary>
    /// An open question whose session fails after the stop has begun, before the stop ends the sessions, has ended by itself: it has its one
    /// error line, and the stop neither counts it nor writes a second line.
    /// </summary>
    [Fact]
    public async Task Stop_SessionFailsAfterTheStopHasBegun_KeepsItsOneLineAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        using TestLifetime lifetime = new();
        using QuestionRig rig = await StartAsync(lifetime, () => QuestionTestWorkflows.FailsWhileRequestIsOpen(hold));
        string id = await rig.AskAsync();

        // Act
        lifetime.StopApplication();
        hold.Release();
        await rig.EndedAsync(id);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal([Failed], rig.EndsOf(id));
        Assert.Single(rig.Errors);
        AssertStopLine(0, rig);
    }

    /// <summary>
    /// A closed question whose session still works when the host stops gets its line from the stop, while the session works on. When the session
    /// then ends, no second line comes and the stop completes. Only the open question beside it is counted.
    /// </summary>
    /// <param name="end">The end of the question, as its line names it.</param>
    [Theory]
    [InlineData("answered")]
    [InlineData(Expired)]
    [InlineData(Failed)]
    public async Task Stop_ClosedQuestionWhoseSessionStillWorks_WritesItsLineOnceAsync(string end)
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        WorkflowHold hold = new();
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = () => end == Failed ? WorksOnAfterTheStop<string>(hold) : WorksOnAfterTheStop<Answer>(hold);
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        string id = await rig.AskAsync();
        await hold.Reached.WaitAsync(ending);
        if (end == Expired)
        {
            rig.Time.Advance(QuestionRig.Lifetime);
            await rig.Questions.SweepAsync(ending);
        }
        else
        {
            Assert.Equal(end == Failed ? "question_failed" : Accepted, await rig.AnswerAsync(id, Yes));
        }

        next = QuestionWorkflow.Build;
        string open = await rig.AskAsync();
        IReadOnlyList<string> before = rig.EndsOf(id);

        // Act
        Task stop = rig.Host.StopAsync();
        while ((await rig.Questions.ListAsync(ending)).Count > 0)
        {
            await Task.Yield();
        }

        // The stop has forgotten the open question under the lock, and under the same lock it writes the line of the closed one.
        IReadOnlyList<string> whileItWorks = rig.EndsOf(id);
        bool stoppedTooEarly = stop.IsCompleted;
        hold.Release();
        await stop.WaitAsync(ending);

        // Assert
        Assert.Empty(before);
        Assert.Equal([end], whileItWorks);
        Assert.False(stoppedTooEarly, "The stop did not wait for the session.");
        Assert.Equal([end], rig.EndsOf(id));
        Assert.Empty(rig.EndsOf(open));
        Assert.Equal(end == Failed ? [$"Question {id} ended: {Failed}"] : [], rig.Errors);
        AssertStopLine(1, rig);
    }

    /// <summary>
    /// A first executor that sends the question to the port and to a second executor, which does not look at the cancellation of its session.
    /// The release of the session waits for it. With another response type than <see cref="Answer"/> the send of an answer throws.
    /// </summary>
    private static Microsoft.Agents.AI.Workflows.Workflow WorksOnAfterTheStop<TResponse>(WorkflowHold hold)
    {
        CancellationToken ending = TestContext.Current.CancellationToken;
        Func<Question, Question> pass = question => question;
        Func<Question, CancellationToken, ValueTask> work = async (_, _) => await hold.WaitAsync(ending).ConfigureAwait(false);
        ExecutorBinding start = pass.BindAsExecutor("start");
        return new WorkflowBuilder(start)
            .AddEdge(start, RequestPort.Create<Question, TResponse>(QuestionWorkflow.PortId))
            .AddEdge(start, work.BindAsExecutor("step"))
            .Build();
    }

    private static async Task AssertUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
    }

    private static void AssertStopLine(int count, QuestionRig rig) => Assert.Equal(
        [$"{StopLinePrefix}{count} question sessions without a response"],
        rig.Host.Logs.Messages.Where(m => m.StartsWith(StopLinePrefix, StringComparison.Ordinal)));

    /// <summary>Starts a rig whose questions, and nothing else in the host, see this lifetime.</summary>
    private static Task<QuestionRig> StartAsync(TestLifetime lifetime, Func<Microsoft.Agents.AI.Workflows.Workflow> workflow) => QuestionRig.StartAsync(
        workflow,
        builder => builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<PendingQuestions>(services, lifetime)));

    /// <summary>A host lifetime whose stop begins when the test says so, and that reports the first read of its stopping token after that.</summary>
    private sealed class TestLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stopping = new();
        private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping
        {
            get
            {
                if (this._stopping.IsCancellationRequested)
                {
                    this._read.TrySetResult();
                }

                return this._stopping.Token;
            }
        }

        public CancellationToken ApplicationStopped => CancellationToken.None;

        /// <summary>Gets a task that completes when the questions have looked for the stop after it has begun.</summary>
        public Task ReadAfterTheStop => this._read.Task;

        public void StopApplication() => this._stopping.Cancel();

        public void Dispose() => this._stopping.Dispose();
    }
}
