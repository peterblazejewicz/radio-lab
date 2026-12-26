// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using LabRadio.Director.Host.Questions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The two question tools of the MCP route. The SDK builds one instance per call. A failure that no reply form covers answers
/// <c>internal_error</c>, with the failure's type in the log and nothing of it in the reply.
/// </summary>
/// <param name="logger">The logger of the tool log line.</param>
/// <param name="questions">The questions.</param>
[McpServerToolType]
internal sealed class QuestionTools(ILogger<QuestionTools> logger, PendingQuestions questions)
{
    private const string PendingQuestionsTool = "pending_questions";
    private const string AnswerTool = "answer";

    /// <summary>Lists the questions that can be answered now, the oldest first.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = PendingQuestionsTool, ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(PendingQuestionsReply))]
    public async Task<CallToolResult> PendingQuestionsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<OpenQuestion> open;
        try
        {
            open = await questions.ListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return ToolErrors.Failed(logger, PendingQuestionsTool, ex);
        }

        QuestionReply[] listed = [.. open.Select(o => new QuestionReply(o.QuestionId, o.Question.Text, o.Question.Choices, o.Question.Default, o.AskedAt, o.SecondsLeft))];
        ToolLog.Ended(logger, PendingQuestionsTool, StationTools.ReadOutcome, programmeId: null);
        return ToolReply.Of(new PendingQuestionsReply(StationTools.SchemaVersion, listed), isError: false);
    }

    /// <summary>
    /// Answers an open question. The arguments take any JSON value, so that a missing one and one of a wrong type get the error of the
    /// tool and not one of the SDK. They are only compared.
    /// </summary>
    /// <param name="question_id">The question id, a string.</param>
    /// <param name="choice">One of the choices of the question, a string.</param>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = AnswerTool, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Answers an open question. Required: question_id (string), the id from pending_questions; choice (string), one of its choices.")]
    public async Task<CallToolResult> AnswerAsync(JsonElement? question_id = null, JsonElement? choice = null, CancellationToken cancellationToken = default)
    {
        string outcome;
        try
        {
            string? id = Text(question_id);
            outcome = await questions.AnswerAsync(id, Text(choice), cancellationToken).ConfigureAwait(false);
            if (outcome != ToolErrors.UnknownQuestion)
            {
                // The host gave this id, so it can be on the span of the request.
                Activity.Current?.SetTag(QuestionWorkflow.QuestionIdKey, id);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return ToolErrors.Failed(logger, AnswerTool, ex);
        }

        ToolLog.Ended(logger, AnswerTool, outcome, programmeId: null);
        return outcome == PendingQuestions.Accepted
            ? ToolReply.Of(new AnswerReply(StationTools.SchemaVersion, outcome), isError: false)
            : ToolErrors.Reply(outcome);
    }

    /// <summary>The text of an argument; null when it is missing or no JSON string.</summary>
    private static string? Text(JsonElement? argument) =>
        argument is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    /// <summary>The reply of <c>pending_questions</c>.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Questions">The open questions, the oldest first.</param>
    private sealed record PendingQuestionsReply(int SchemaVersion, IReadOnlyList<QuestionReply> Questions);

    /// <summary>One open question.</summary>
    /// <param name="QuestionId">The question id.</param>
    /// <param name="Text">The text.</param>
    /// <param name="Choices">The choices.</param>
    /// <param name="Default">The choice of an expired question.</param>
    /// <param name="AskedAt">The time of asking.</param>
    /// <param name="SecondsLeft">The whole seconds left, rounded up.</param>
    private sealed record QuestionReply(string QuestionId, string Text, IReadOnlyList<string> Choices, string Default, DateTimeOffset AskedAt, int SecondsLeft);

    /// <summary>The reply of <c>answer</c> when the response was handed to the session.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Outcome">The outcome.</param>
    private sealed record AnswerReply(int SchemaVersion, string Outcome);
}
