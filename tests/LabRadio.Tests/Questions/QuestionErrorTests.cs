// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests for the errors whose cause is not the session: an id that the host no longer knows, and a clock that throws. The open
/// questions stay as they are after each of them.
/// </summary>
public sealed class QuestionErrorTests
{
    private const int ClosedKept = 64;
    private const int Places = 8;
    private const string Accepted = "accepted";
    private const string InternalError = "internal_error";
    private const string UnknownQuestion = "unknown_question";
    private const string Yes = "yes";

    /// <summary>
    /// A clock that throws at the instant at which a question opens makes the start fail: status 500 with no body, one error line with the id of
    /// the session, which is released, and no open question. The places are free again, so a start with a good clock opens a question.
    /// </summary>
    [Fact]
    public async Task PostAsk_ClockThrowsWhenTheQuestionOpens_FailsTheStartAsync()
    {
        // Arrange
        const string Prefix = "Question session ";
        const string Suffix = " failed before its request (TimeoutException)";
        FailingClock clock = new();
        using QuestionRig rig = await StartAsync(clock);

        // Act
        clock.Fails = true;
        List<(HttpStatusCode Status, string Body)> replies = [];
        for (int i = 0; i < Places; i++)
        {
            using HttpResponseMessage response = await rig.Host.PostAsync("/control/ask");
            replies.Add((response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
        }

        clock.Fails = false;
        IReadOnlyList<OpenQuestion> open = await rig.Questions.ListAsync(TestContext.Current.CancellationToken);
        string later = await rig.AskAsync();
        string laterReply = await rig.AnswerAsync(later, Yes);
        await rig.EndedAsync(later);
        await rig.Host.StopAsync();

        // Assert
        Assert.All(replies, reply => Assert.Equal((HttpStatusCode.InternalServerError, string.Empty), reply));
        Assert.Empty(open);
        Assert.Equal(Accepted, laterReply);
        Assert.Equal(Places, rig.Errors.Count);
        Assert.All(rig.Errors, line =>
        {
            Assert.StartsWith(Prefix, line, StringComparison.Ordinal);
            Assert.EndsWith(Suffix, line, StringComparison.Ordinal);
            string sessionId = line[Prefix.Length..^Suffix.Length];
            Assert.Single(rig.Spans.Ended, s => s.DisplayName == "workflow.session" && s.GetTagItem("session.id") as string == sessionId);
        });
    }

    /// <summary>The id of an answered question that 64 later ones have pushed out of the list gives <c>unknown_question</c>, and the open question stays as it is.</summary>
    [Fact]
    public async Task Answer_IdLeftTheList_GivesUnknownQuestionAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string lost = await rig.CloseAsync();
        await rig.CloseAsync(ClosedKept);
        string before = await ListAsync(client);

        // Act
        McpReply reply = await AnswerAsync(client, lost);

        // Assert
        AssertError(UnknownQuestion, reply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
        await rig.Host.StopAsync();
        Assert.Equal([$"Question {lost} ended: answered"], rig.Host.Logs.Messages.Where(m => m.Contains(lost, StringComparison.Ordinal)));
        Assert.DoesNotContain(rig.Spans.Ended, s => s.Source.Name == "Microsoft.AspNetCore" && SpanRecorder.Describe(s).Contains(lost, StringComparison.Ordinal));
    }

    /// <summary>After a restart the ids of an answered and of an open question from before it give <c>unknown_question</c>, and the new open question stays as it is.</summary>
    [Fact]
    public async Task Answer_IdFromBeforeARestart_GivesUnknownQuestionAsync()
    {
        // Arrange
        string answeredBefore;
        string openBefore;
        using (QuestionRig stopped = await QuestionRig.StartAsync())
        {
            answeredBefore = await stopped.CloseAsync();
            openBefore = await stopped.AskAsync();
        }

        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string open = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        McpReply answeredReply = await AnswerAsync(client, answeredBefore);
        McpReply openReply = await AnswerAsync(client, openBefore);

        // Assert
        AssertError(UnknownQuestion, answeredReply);
        AssertError(UnknownQuestion, openReply);
        Assert.Contains(open, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
    }

    /// <summary>
    /// An answer on a clock that throws gives <c>internal_error</c> and one error line with the type of the failure. The question stays open and
    /// takes an answer when the clock is good again.
    /// </summary>
    [Fact]
    public async Task Answer_ClockThrows_GivesInternalErrorAndLeavesTheQuestionOpenAsync()
    {
        // Arrange
        FailingClock clock = new();
        using QuestionRig rig = await StartAsync(clock);
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string id = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        clock.Fails = true;
        McpReply reply = await AnswerAsync(client, id);
        clock.Fails = false;
        string after = await ListAsync(client);
        string later = await rig.AnswerAsync(id, Yes);

        // Assert
        AssertError(InternalError, reply);
        Assert.Contains(id, before, StringComparison.Ordinal);
        Assert.Equal(before, after);
        Assert.Equal(Accepted, later);
        Assert.Equal(["MCP tool answer failed (TimeoutException)."], rig.Errors);
    }

    /// <summary>The list on a clock that throws gives <c>internal_error</c> and one error line with the type of the failure, and the next list is complete.</summary>
    [Fact]
    public async Task PendingQuestions_ClockThrows_GivesInternalErrorAsync()
    {
        // Arrange
        FailingClock clock = new();
        using QuestionRig rig = await StartAsync(clock);
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);
        string id = await rig.AskAsync();
        string before = await ListAsync(client);

        // Act
        clock.Fails = true;
        McpReply reply = await client.CallAsync("pending_questions");
        clock.Fails = false;

        // Assert
        AssertError(InternalError, reply);
        Assert.Contains(id, before, StringComparison.Ordinal);
        Assert.Equal(before, await ListAsync(client));
        Assert.Equal(["MCP tool pending_questions failed (TimeoutException)."], rig.Errors);
    }

    private static void AssertError(string code, McpReply reply)
    {
        string expected = $$"""{"schema_version":3,"error":"{{code}}"}""";
        Assert.True(reply.IsError);
        Assert.Equal(expected, reply.Structured?.GetRawText());
        Assert.Equal(expected, reply.Text);
    }

    private static Task<McpReply> AnswerAsync(McpTestClient client, string id) =>
        client.CallAsync("answer", new Dictionary<string, object?>(StringComparer.Ordinal) { ["question_id"] = id, ["choice"] = Yes });

    /// <summary>The whole list as JSON text, so two lists with equal texts are equal in every field.</summary>
    private static async Task<string> ListAsync(McpTestClient client) =>
        (await client.CallAsync("pending_questions").ConfigureAwait(false)).Structured!.Value.GetRawText();

    /// <summary>Starts a rig whose questions, and nothing else in the host, read this clock.</summary>
    private static Task<QuestionRig> StartAsync(FailingClock clock) => QuestionRig.StartAsync(
        configure: builder => builder.Services.AddSingleton(services => ActivatorUtilities.CreateInstance<PendingQuestions>(services, clock)));
}
