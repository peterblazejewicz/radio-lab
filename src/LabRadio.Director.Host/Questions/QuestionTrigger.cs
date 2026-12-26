// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Text.Json.Serialization;
using LabRadio.Contracts;

namespace LabRadio.Director.Host.Questions;

/// <summary>
/// The question trigger <c>POST /control/ask</c>: behind the control token and from a loopback remote address only, it asks the stub
/// question, at any time of the day.
/// </summary>
internal static class QuestionTrigger
{
    /// <summary>The route.</summary>
    public const string Route = "/control/ask";

    /// <summary>The outcome of an open question.</summary>
    public const string AskedOutcome = "asked";

    /// <summary>The outcome when no place for a question is free.</summary>
    public const string TooManyOpenOutcome = "too_many_open";

    /// <summary>Maps the route; it needs the control token through the authorization policy.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The route builder.</returns>
    public static IEndpointConventionBuilder MapQuestionTrigger(this WebApplication app) =>
        app.MapPost(Route, HandleAsync).RequireAuthorization();

    private static async Task<IResult> HandleAsync(HttpContext context, PendingQuestions questions, ILoggerFactory loggers)
    {
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            AskResult result = await questions.AskAsync().ConfigureAwait(false);
            if (result.Outcome == AskOutcome.Stopping)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            if (result.Outcome == AskOutcome.TooManyOpen)
            {
                return Reply(StatusCodes.Status409Conflict, TooManyOpenOutcome);
            }

            if (result.Outcome == AskOutcome.Failed)
            {
                // The error line of the session is already in the log.
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }

            Activity.Current?.SetTag(QuestionWorkflow.QuestionIdKey, result.QuestionId);
            return Reply(StatusCodes.Status202Accepted, AskedOutcome, result.QuestionId);
        }
        catch (Exception ex)
        {
            loggers.CreateLogger(typeof(QuestionTrigger)).LogError("Question trigger failed ({Failure})", ex.GetType().Name);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult Reply(int status, string outcome, string? questionId = null) =>
        Results.Json(new AskReply(outcome, questionId), RecordJson.Options, statusCode: status);

    /// <summary>The reply body.</summary>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="QuestionId">The id of the open question.</param>
    private sealed record AskReply(
        string Outcome,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuestionId);
}
