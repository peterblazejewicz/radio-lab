// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Telemetry;

/// <summary>
/// Tests for the log lines and the spans of a question that the control route asks and the <c>answer</c> tool answers. Each request brings
/// a trace of its own, so its spans are told from those of the other request and of the tests that run at the same time.
/// </summary>
public sealed class QuestionTraceTests
{
    private const string AspNetCoreSource = "Microsoft.AspNetCore";
    private const string WorkflowsSource = "Microsoft.Agents.AI.Workflows";
    private const string SessionSpan = "workflow.session";
    private const string QuestionIdTag = "question_id";
    private const string Accepted = "\"structuredContent\":{\"schema_version\":3,\"outcome\":\"accepted\"}";
    private const string UnknownQuestion = "\"structuredContent\":{\"schema_version\":3,\"error\":\"unknown_question\"}";

    /// <summary>The choice that the tests send, also the default: a text that no other part of a log line or a span holds.</summary>
    private const string Choice = "not_sure";

    /// <summary>
    /// An answered and an expired question give one log line each, with the id and the end, at information level, and no line holds the choice.
    /// No line comes after the host stop.
    /// </summary>
    [Fact]
    public async Task End_AnsweredAndExpired_WritesOneLineWithIdAndEndAsync()
    {
        // Arrange
        using ListLoggerProvider warnings = new(LogLevel.Warning);
        using QuestionRig rig = await QuestionRig.StartAsync(configure: builder => builder.Logging.AddProvider(warnings));
        (string answered, _) = await AskAsync(rig);
        (string expired, _) = await AskAsync(rig);

        // Act
        (string reply, _) = await AnswerAsync(rig, answered);
        await rig.EndedAsync(answered);
        rig.Time.Advance(QuestionRig.SweepInterval);
        await rig.EndedAsync(expired);
        await rig.Host.StopAsync();

        // Assert
        Assert.Contains(Accepted, reply, StringComparison.Ordinal);
        Assert.Equal(["answered"], rig.EndsOf(answered));
        Assert.Equal(["expired"], rig.EndsOf(expired));
        Assert.DoesNotContain(warnings.Messages, m => m.StartsWith("Question ", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains(Choice, StringComparison.Ordinal));
    }

    /// <summary>
    /// Each call of a question tool writes one line at information level with only the tool and the outcome: <c>ok</c> for a list,
    /// <c>accepted</c> or the error code for an answer.
    /// </summary>
    [Fact]
    public async Task CallTool_QuestionTools_WriteOneLineWithToolAndOutcomeAsync()
    {
        // Arrange
        const string ToolLogPrefix = "MCP tool ";
        using ListLoggerProvider warnings = new(LogLevel.Warning);
        using QuestionRig rig = await QuestionRig.StartAsync(configure: builder => builder.Logging.AddProvider(warnings));
        (string id, _) = await AskAsync(rig);

        // Act
        await CallAsync(rig, "pending_questions", "{}");
        await AnswerAsync(rig, id);
        await AnswerAsync(rig, "marked-unknown-id-3b90");

        // Assert
        Assert.Equal(
            ["MCP tool pending_questions ended: ok", "MCP tool answer ended: accepted", "MCP tool answer ended: unknown_question"],
            rig.Host.Logs.Messages.Where(m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal)));
        Assert.DoesNotContain(warnings.Messages, m => m.StartsWith(ToolLogPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The question id is on the span of the request that asks, on the span of the end executor, which is in the trace of that request, and
    /// on the span of the request that answers, whose trace holds no span of the session. No span of the two traces holds the choice.
    /// </summary>
    [Fact]
    public async Task Answer_OverTheTool_TagsTheThreeSpansWithTheQuestionIdAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        (string id, ActivityTraceId askTrace) = await AskAsync(rig);

        // Act
        (string reply, ActivityTraceId answerTrace) = await AnswerAsync(rig, id);
        await rig.EndedAsync(id);

        // Assert
        Assert.Contains(Accepted, reply, StringComparison.Ordinal);
        Assert.Equal(id, (await RequestSpanAsync(rig, askTrace)).GetTagItem(QuestionIdTag));
        Assert.Equal(id, (await RequestSpanAsync(rig, answerTrace)).GetTagItem(QuestionIdTag));
        Activity end = Assert.Single(SpansOf(rig, askTrace), s => s.Source.Name == WorkflowsSource && s.GetTagItem(QuestionIdTag) is not null);
        Assert.Equal(("executor.process question-end", id), (end.DisplayName, end.GetTagItem(QuestionIdTag)));
        Assert.DoesNotContain(SpansOf(rig, answerTrace), s => s.Source.Name == WorkflowsSource);
        Assert.All(
            [.. SpansOf(rig, askTrace), .. SpansOf(rig, answerTrace)],
            s => Assert.DoesNotContain(Choice, SpanRecorder.Describe(s), StringComparison.Ordinal));
    }

    /// <summary>
    /// The span of the session, in the trace of the request that asks, is open while the question is open, and has ended when the log has
    /// the end of the question, answered or expired.
    /// </summary>
    [Fact]
    public async Task End_AnsweredAndExpired_HasEndedTheSessionSpanAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        (string answered, ActivityTraceId answeredTrace) = await AskAsync(rig);
        (string expired, ActivityTraceId expiredTrace) = await AskAsync(rig);

        // Act
        await AnswerAsync(rig, answered);
        await rig.EndedAsync(answered);
        int answeredSessions = SessionsOf(rig, answeredTrace);
        int openSessions = SessionsOf(rig, expiredTrace);
        rig.Time.Advance(QuestionRig.SweepInterval);
        await rig.EndedAsync(expired);
        int expiredSessions = SessionsOf(rig, expiredTrace);

        // Assert
        Assert.Equal((1, 0, 1), (answeredSessions, openSessions, expiredSessions));
    }

    /// <summary>An id that the host does not know is on no span of the request that sends it, and that span has no question id.</summary>
    [Fact]
    public async Task Answer_UnknownId_LeavesNoTagAsync()
    {
        // Arrange
        const string Unknown = "marked-unknown-id-7d21";
        using QuestionRig rig = await QuestionRig.StartAsync();

        // Act
        (string reply, ActivityTraceId trace) = await AnswerAsync(rig, Unknown);

        // Assert
        Assert.Contains(UnknownQuestion, reply, StringComparison.Ordinal);
        Assert.Null((await RequestSpanAsync(rig, trace)).GetTagItem(QuestionIdTag));
        Assert.All(SpansOf(rig, trace), s => Assert.DoesNotContain(Unknown, SpanRecorder.Describe(s), StringComparison.Ordinal));
    }

    /// <summary>The id of a question that 64 later ones have pushed out of the list is on no span of the request that sends it.</summary>
    [Fact]
    public async Task Answer_IdLeftTheList_LeavesNoTagAsync()
    {
        // Arrange
        const int ClosedKept = 64;
        using QuestionRig rig = await QuestionRig.StartAsync();
        string lost = await rig.CloseAsync();
        await rig.CloseAsync(ClosedKept);

        // Act
        (string reply, ActivityTraceId trace) = await AnswerAsync(rig, lost);

        // Assert
        Assert.Contains(UnknownQuestion, reply, StringComparison.Ordinal);
        Assert.Null((await RequestSpanAsync(rig, trace)).GetTagItem(QuestionIdTag));
        Assert.All(SpansOf(rig, trace), s => Assert.DoesNotContain(lost, SpanRecorder.Describe(s), StringComparison.Ordinal));
    }

    /// <summary>Asks a question over the control route and gives its id and the trace of the request.</summary>
    private static async Task<(string Id, ActivityTraceId Trace)> AskAsync(QuestionRig rig)
    {
        (string body, ActivityTraceId trace) = await SendAsync(rig, "/control/ask", content: null).ConfigureAwait(false);
        using JsonDocument reply = JsonDocument.Parse(body);
        return (reply.RootElement.GetProperty("question_id").GetString()!, trace);
    }

    /// <summary>Calls the <c>answer</c> tool with an id and the choice.</summary>
    private static Task<(string Body, ActivityTraceId Trace)> AnswerAsync(QuestionRig rig, string questionId) =>
        CallAsync(rig, "answer", $$"""{"question_id":"{{questionId}}","choice":"{{Choice}}"}""");

    /// <summary>Calls a tool in one request and gives the body of the reply and the trace of the request.</summary>
    private static Task<(string Body, ActivityTraceId Trace)> CallAsync(QuestionRig rig, string tool, string arguments)
    {
        string call = $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""";
        return SendAsync(rig, "/mcp", new StringContent(call, Encoding.UTF8, "application/json"));
    }

    /// <summary>Sends a POST with the control token and the header of a new trace, and checks that it succeeds.</summary>
    private static async Task<(string Body, ActivityTraceId Trace)> SendAsync(QuestionRig rig, string route, HttpContent? content)
    {
        ActivityTraceId trace = ActivityTraceId.CreateRandom();
        using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = content };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HostTestConfig.ControlToken);
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        using HttpResponseMessage response = await rig.Host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false), trace);
    }

    /// <summary>The span of the one request of a trace; it can end after the client has the reply.</summary>
    private static async Task<Activity> RequestSpanAsync(QuestionRig rig, ActivityTraceId trace)
    {
        await Eventually.HoldsAsync(() => SpansOf(rig, trace).Any(s => s.Source.Name == AspNetCoreSource)).ConfigureAwait(false);
        return Assert.Single(SpansOf(rig, trace), s => s.Source.Name == AspNetCoreSource);
    }

    private static int SessionsOf(QuestionRig rig, ActivityTraceId trace) =>
        SpansOf(rig, trace).Count(s => s.Source.Name == WorkflowsSource && s.DisplayName == SessionSpan);

    private static Activity[] SpansOf(QuestionRig rig, ActivityTraceId trace) => [.. rig.Spans.Ended.Where(s => s.TraceId == trace)];
}
