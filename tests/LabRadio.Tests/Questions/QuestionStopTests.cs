// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the questions at the host stop: which sessions it ends and counts, what it replies to a request whose session still starts,
/// what it forgets, and a stop that fails. No test moves the clock, so the stop never waits for an answer or an expiry.
/// </summary>
public sealed class QuestionStopTests
{
    private const string Route = "/control/ask";
    private const string StopLinePrefix = "Host stop ended ";
    private const string Accepted = "accepted";
    private const string Answered = "answered";
    private const string InvalidAnswer = "invalid_answer";
    private const string UnknownQuestion = "unknown_question";
    private const string Yes = "yes";

    /// <summary>
    /// The host stop ends the open and the starting sessions and writes their number in one line, also when it is 0. A question that ended
    /// before is not in the number: its session was released before the stop, and it keeps its one line. A request whose session still
    /// starts gets 503 with no body, early enough for a web server that waits for its requests before the other services stop.
    /// </summary>
    /// <param name="open">The number of open questions.</param>
    /// <param name="endedBefore">Whether one more question is answered and has ended before the stop.</param>
    /// <param name="starting">Whether the session of one more request still starts.</param>
    /// <param name="count">The number in the line of the stop.</param>
    [Theory]
    [InlineData(0, false, false, 0)]
    [InlineData(2, false, false, 2)]
    [InlineData(0, true, false, 0)]
    [InlineData(0, false, true, 1)]
    [InlineData(1, true, true, 2)]
    public async Task Stop_SessionsInEachState_EndsAndCountsTheOnesWithoutAResponseAsync(int open, bool endedBefore, bool starting, int count)
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = QuestionWorkflow.Build;
        RequestDrain drain = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => next(), builder => builder.Services.AddHostedService(_ => drain));
        List<string> ended = [];
        if (endedBefore)
        {
            string id = await rig.AskAsync();
            Assert.Equal(Accepted, await rig.AnswerAsync(id, Yes));
            await rig.EndedAsync(id);
            ended.Add(id);
        }

        int releasedBefore = ended.Sum(id => rig.SpansOf(id).Count(s => s.DisplayName == "workflow.session"));
        List<string> opened = [];
        for (int i = 0; i < open; i++)
        {
            opened.Add(await rig.AskAsync());
        }

        Task<HttpResponseMessage>? request = null;
        if (starting)
        {
            WorkflowHold hold = new();
            next = () => QuestionTestWorkflows.WaitsBeforeRequest(hold);
            request = rig.Host.PostAsync(Route);
            drain.Requests = request;
            await hold.Reached.WaitAsync(ending);
        }

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal([StopLine(count)], StopLines(rig));
        Assert.Equal(ended.Count, releasedBefore);
        Assert.All(ended, id => Assert.Equal([Answered], rig.EndsOf(id)));
        Assert.All(opened, id => Assert.Empty(rig.EndsOf(id)));
        Assert.Empty(rig.Errors);
        if (request is not null)
        {
            using HttpResponseMessage response = await request.WaitAsync(ending);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsStringAsync(ending));
        }
    }

    /// <summary>The host stop forgets an open question: its id was known before, and is unknown and not listed after the stop.</summary>
    [Fact]
    public async Task Answer_IdThatTheStopEnded_GivesUnknownQuestionAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        string id = await rig.AskAsync();
        string before = await rig.AnswerAsync(id, "none of the choices");

        // Act
        await rig.Host.StopAsync();
        string after = await rig.AnswerAsync(id, Yes);

        // Assert
        Assert.Equal((InvalidAnswer, UnknownQuestion), (before, after));
        Assert.Empty(await rig.Questions.ListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([StopLine(1)], StopLines(rig));
    }

    /// <summary>
    /// A log provider that throws at the line of the stop makes the stop fail: the logger passes the failure on to its caller. One error
    /// line gives its type and no text, the request whose session still starts is answered, and the host stops.
    /// </summary>
    [Fact]
    public async Task Stop_LineOfTheStopCannotBeWritten_LogsTheTypeAndTheHostStopsAsync()
    {
        // Arrange
        CancellationToken ending = TestContext.Current.CancellationToken;
        WorkflowHold hold = new();
        RequestDrain drain = new();
        using ThrowingLoggerProvider throwing = new(StopLinePrefix);
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.WaitsBeforeRequest(hold), builder =>
        {
            builder.Logging.AddProvider(throwing);
            builder.Services.AddHostedService(_ => drain);
        });
        Task<HttpResponseMessage> request = rig.Host.PostAsync(Route);
        drain.Requests = request;
        await hold.Reached.WaitAsync(ending);

        // Act
        await rig.Host.StopAsync();

        // Assert
        Assert.True(hold.Cancelled);
        Assert.Equal(["Stop of the questions failed (AggregateException)"], rig.Errors);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains(ThrowingLoggerProvider.FailureText, StringComparison.Ordinal));
        using HttpResponseMessage response = await request.WaitAsync(ending);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private static string StopLine(int count) => $"{StopLinePrefix}{count} question sessions without a response";

    private static IEnumerable<string> StopLines(QuestionRig rig) =>
        rig.Host.Logs.Messages.Where(m => m.StartsWith(StopLinePrefix, StringComparison.Ordinal));

    /// <summary>
    /// Stands in for the web server at the stop, because the test server does not wait: it stops before the services of the host, and only when
    /// its requests have their replies.
    /// </summary>
    private sealed class RequestDrain : IHostedService
    {
        public Task Requests { get; set; } = Task.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => this.Requests.WaitAsync(TestContext.Current.CancellationToken);
    }
}
