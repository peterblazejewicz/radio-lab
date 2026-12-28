// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for a question whose session fails: at the send of its response, after it, or while the question is open. A failed question has
/// one error line, which holds the type of the original exception and no text, and it keeps one place in the list of closed questions.
/// </summary>
public sealed class QuestionFailureTests
{
    private const int ClosedKept = 64;
    private const int Places = 8;
    private const string Accepted = "accepted";
    private const string Failed = "failed (InvalidOperationException)";
    private const string QuestionFailed = "question_failed";
    private const string SessionSpan = "workflow.session";
    private const string UnknownQuestion = "unknown_question";
    private const string Yes = "yes";
    private const string No = "no";

    /// <summary>
    /// An answer that the session refuses at the send gives <c>question_failed</c>, and so does each later call, whatever its choice is. With no
    /// step of the clock the session is released and the one error line is written. The other open question stays as it is.
    /// </summary>
    [Fact]
    public async Task Answer_SendThrows_GivesQuestionFailedNowAndLaterAsync()
    {
        // Arrange
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = QuestionWorkflow.Build;
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        await rig.AskAsync();
        string withoutTheFailed = await ListAsync(client);
        next = QuestionTestWorkflows.TakesAnotherResponseType;
        string id = await rig.AskAsync();

        // Act
        McpReply atTheSend = await AnswerAsync(client, id, Yes);
        string listAfterTheSend = await ListAsync(client);
        McpReply sameChoice = await AnswerAsync(client, id, Yes);
        McpReply otherChoice = await AnswerAsync(client, id, No);
        string listAfterLaterCalls = await ListAsync(client);

        // Assert
        Assert.All([atTheSend, sameChoice, otherChoice], reply => AssertError(QuestionFailed, reply));
        Assert.Equal((withoutTheFailed, withoutTheFailed), (listAfterTheSend, listAfterLaterCalls));
        Assert.Equal(Failed, await rig.EndedAsync(id));
        Assert.Single(rig.SpansOf(id), s => s.DisplayName == SessionSpan);
        await rig.Host.StopAsync();
        Assert.Equal([ErrorLine(id)], rig.Errors);
    }

    /// <summary>A question that was answered or has expired becomes failed when its session fails after the response, with one error line and no other line of its end.</summary>
    /// <param name="answered">Whether the question is answered; else it expires.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task End_SessionFailsAfterTheResponse_BecomesFailedAsync(bool answered)
    {
        // Arrange
        WorkflowHold hold = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.FailsAtTheEnd(hold));
        string id = await rig.AskAsync();
        if (answered)
        {
            await rig.AnswerAsync(id, Yes);
        }
        else
        {
            rig.Time.Advance(QuestionRig.SweepInterval);
        }

        await hold.Reached.WaitAsync(TestContext.Current.CancellationToken);
        string before = await rig.AnswerAsync(id, Yes);

        // Act
        hold.Release();
        string end = await rig.EndedAsync(id);
        string after = await rig.AnswerAsync(id, Yes);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal((answered ? Accepted : "expired", QuestionFailed), (before, after));
        Assert.Equal(Failed, end);
        Assert.Equal([Failed], rig.EndsOf(id));
        Assert.Equal([ErrorLine(id)], rig.Errors);
    }

    /// <summary>An answered question becomes failed when the release of its session fails after the output, with one error line.</summary>
    [Fact]
    public async Task End_ReleaseFailsAfterTheOutput_BecomesFailedAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.FailsInTheRelease());
        string id = await rig.AskAsync();

        // Act
        string reply = await rig.AnswerAsync(id, Yes);
        string end = await rig.EndedAsync(id);
        string after = await rig.AnswerAsync(id, Yes);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal((Accepted, Failed, QuestionFailed), (reply, end, after));
        Assert.Equal([ErrorLine(id)], rig.Errors);
    }

    /// <summary>
    /// An answer that comes when the session has failed, but is not released yet, gives <c>question_failed</c>. The one error line has the type of
    /// the failure of the session, not of the send that comes after it.
    /// </summary>
    [Fact]
    public async Task Answer_SessionHasFailedBefore_LogsTheFirstFailureAsync()
    {
        // Arrange
        WorkflowHold failure = new();
        WorkflowHold release = new();
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.FailsAndWaitsInTheRelease(failure, release));
        string id = await rig.AskAsync();
        failure.Release();
        await release.Reached.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        string reply = await rig.AnswerAsync(id, Yes);
        release.Release();
        string end = await rig.EndedAsync(id);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(QuestionFailed, reply);
        Assert.Equal("failed (TimeoutException)", end);
        Assert.Equal([$"Question {id} ended: failed (TimeoutException)"], rig.Errors);
    }

    /// <summary>The caller of a start that fails gets its reply also when the error line of the session cannot be written.</summary>
    [Fact]
    public async Task PostAsk_ErrorLineOfTheStartCannotBeWritten_Gives500Async()
    {
        // Arrange
        using ThrowingLoggerProvider throwing = new("Question session ");
        using QuestionRig rig = await QuestionRig.StartAsync(() => QuestionTestWorkflows.FailsBeforeRequest(), builder => builder.Logging.AddProvider(throwing));

        // Act
        using HttpResponseMessage response = await rig.Host.PostAsync("/control/ask");

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A failure that comes only as a wrapper, from no executor, is logged with the type of the exception inside it.</summary>
    [Fact]
    public async Task End_FailureIsWrapped_LogsTheTypeOfTheOriginalAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync(QuestionTestWorkflows.FailsBetweenExecutors);
        string id = await rig.AskAsync();

        // Act
        string reply = await rig.AnswerAsync(id, Yes);
        string end = await rig.EndedAsync(id);
        await rig.Host.StopAsync();

        // Assert
        Assert.Equal(Accepted, reply);
        Assert.Equal(Failed, end);
        Assert.Equal([ErrorLine(id)], rig.Errors);
    }

    /// <summary>
    /// The change from answered to failed keeps the place of the question in the full list of closed questions: it pushes out no other one, and
    /// the next closed question pushes this one out first.
    /// </summary>
    [Fact]
    public async Task End_AnsweredBecomesFailed_KeepsItsPlaceInTheListAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = () => QuestionTestWorkflows.FailsAtTheEnd(hold);
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        string oldest = await rig.AskAsync();
        await rig.AnswerAsync(oldest, Yes);
        next = QuestionWorkflow.Build;
        string second = await rig.CloseAsync();
        await rig.CloseAsync(ClosedKept - 2);

        // Act
        hold.Release();
        string end = await rig.EndedAsync(oldest);
        (string Oldest, string Second) whenFull = (await rig.AnswerAsync(oldest, Yes), await rig.AnswerAsync(second, Yes));
        await rig.CloseAsync();
        (string Oldest, string Second) oneLater = (await rig.AnswerAsync(oldest, Yes), await rig.AnswerAsync(second, Yes));

        // Assert
        Assert.Equal(Failed, end);
        Assert.Equal((QuestionFailed, Accepted), whenFull);
        Assert.Equal((UnknownQuestion, Accepted), oneLater);
    }

    /// <summary>
    /// A session that fails when the id of its answered question has left the list still gives the error line. The id stays unknown, and
    /// the list gets no new entry, so its oldest question stays known.
    /// </summary>
    [Fact]
    public async Task End_FailsAfterTheIdLeftTheList_AddsNoEntryAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = () => QuestionTestWorkflows.FailsAtTheEnd(hold);
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        string lost = await rig.AskAsync();
        await rig.AnswerAsync(lost, Yes);
        next = QuestionWorkflow.Build;
        string oldestKept = await rig.CloseAsync();
        await rig.CloseAsync(ClosedKept - 1);
        string before = await rig.AnswerAsync(lost, Yes);

        // Act
        hold.Release();
        string end = await rig.EndedAsync(lost);

        // Assert
        Assert.Equal(Failed, end);
        Assert.Equal((UnknownQuestion, UnknownQuestion), (before, await rig.AnswerAsync(lost, Yes)));
        Assert.Equal(Accepted, await rig.AnswerAsync(oldestKept, Yes));
        await rig.Host.StopAsync();
        Assert.Equal([ErrorLine(lost)], rig.Errors);
    }

    /// <summary>
    /// Open questions on all places whose sessions fail end as failed with no step of the clock, each with one error line. An answer to
    /// one of them gives <c>question_failed</c>, none is listed, and their places are free again.
    /// </summary>
    [Fact]
    public async Task End_SessionFailsWhileOpen_FailsTheQuestionAndFreesThePlaceAsync()
    {
        // Arrange
        WorkflowHold hold = new();
        Func<Microsoft.Agents.AI.Workflows.Workflow> next = () => QuestionTestWorkflows.FailsWhileRequestIsOpen(hold);
        using QuestionRig rig = await QuestionRig.StartAsync(() => next());
        List<string> ids = [];
        for (int i = 0; i < Places; i++)
        {
            ids.Add(await rig.AskAsync());
        }

        // Act
        hold.Release();
        foreach (string id in ids)
        {
            await rig.EndedAsync(id);
        }

        IReadOnlyList<OpenQuestion> open = await rig.Questions.ListAsync(TestContext.Current.CancellationToken);
        string reply = await rig.AnswerAsync(ids[0], Yes);
        next = QuestionWorkflow.Build;
        string later = await rig.AskAsync();
        string laterReply = await rig.AnswerAsync(later, Yes);
        await rig.EndedAsync(later);
        await rig.Host.StopAsync();

        // Assert
        Assert.Empty(open);
        Assert.Equal((QuestionFailed, Accepted), (reply, laterReply));
        Assert.Equal(ids.Select(ErrorLine).Order(StringComparer.Ordinal), rig.Errors.Order(StringComparer.Ordinal));
        Assert.All(ids, id => Assert.Single(rig.SpansOf(id), s => s.DisplayName == SessionSpan));
    }

    /// <summary>The whole error line of a failed question.</summary>
    private static string ErrorLine(string id) => $"Question {id} ended: {Failed}";

    private static void AssertError(string code, McpReply reply)
    {
        string expected = $$"""{"schema_version":4,"error":"{{code}}"}""";
        Assert.True(reply.IsError);
        Assert.Equal(expected, reply.Structured?.GetRawText());
        Assert.Equal(expected, reply.Text);
    }

    private static Task<McpReply> AnswerAsync(McpTestClient client, string id, string choice) =>
        client.CallAsync("answer", new Dictionary<string, object?>(StringComparer.Ordinal) { ["question_id"] = id, ["choice"] = choice });

    /// <summary>The whole list as JSON text, so two lists with equal texts are equal in every field.</summary>
    private static async Task<string> ListAsync(McpTestClient client) =>
        (await client.CallAsync("pending_questions").ConfigureAwait(false)).Structured!.Value.GetRawText();
}
