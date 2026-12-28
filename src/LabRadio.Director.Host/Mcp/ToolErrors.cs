// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Questions;
using ModelContextProtocol.Protocol;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The closed list of tool error codes and the error reply: <c>isError</c> true, the structured content
/// <c>{"schema_version":4,"error":"&lt;code&gt;"}</c> and one text block with the same JSON. A reply never holds exception text.
/// </summary>
internal static class ToolErrors
{
    /// <summary>A history filter that names a programme together with a time bound.</summary>
    public const string InvalidFilter = "invalid_filter";

    /// <summary>A history range with one bound alone, a bound that does not parse, or an end not after the start.</summary>
    public const string InvalidRange = "invalid_range";

    /// <summary>A history page size outside its configured range.</summary>
    public const string InvalidPageSize = "invalid_page_size";

    /// <summary>A history continuation that does not decode or does not match the request.</summary>
    public const string InvalidContinuation = "invalid_continuation";

    /// <summary>A sink-mute command that exited non-zero, did not start or did not exit within its timeout; nothing changed.</summary>
    public const string SinkControlFailed = MuteControl.SinkControlFailed;

    /// <summary>A mute change made in memory whose state file could not be written or removed.</summary>
    public const string StateNotSaved = "state_not_saved";

    /// <summary>An answer to a question that is not known, or no longer.</summary>
    public const string UnknownQuestion = PendingQuestions.UnknownQuestion;

    /// <summary>Another choice, or none, for a question that has its answer.</summary>
    public const string AlreadyAnswered = PendingQuestions.AlreadyAnswered;

    /// <summary>An answer to a question whose lifetime has passed.</summary>
    public const string Expired = PendingQuestions.AlreadyExpired;

    /// <summary>An answer to an open question that is none of its choices.</summary>
    public const string InvalidAnswer = PendingQuestions.InvalidAnswer;

    /// <summary>An answer to a question whose session failed or did not take the response.</summary>
    public const string QuestionFailed = PendingQuestions.QuestionFailed;

    /// <summary>Any other failure.</summary>
    public const string InternalError = "internal_error";

    /// <summary>Builds the error reply of a code.</summary>
    /// <param name="code">One of the codes of this class.</param>
    /// <returns>The reply.</returns>
    public static CallToolResult Reply(string code) => ToolReply.Of(new ErrorReply(StationTools.SchemaVersion, code), isError: true);

    /// <summary>Logs the failure's type and the end of the call, and builds the <c>internal_error</c> reply.</summary>
    /// <param name="logger">The logger of the tool class.</param>
    /// <param name="tool">The tool name.</param>
    /// <param name="failure">The failure; nothing of it is in the reply.</param>
    /// <returns>The reply.</returns>
    public static CallToolResult Failed(ILogger logger, string tool, Exception failure)
    {
        logger.LogError("MCP tool {Tool} failed ({Failure}).", tool, failure.GetType().Name);
        ToolLog.Ended(logger, tool, InternalError, programmeId: null);
        return Reply(InternalError);
    }

    /// <summary>The structured content of an error reply.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Error">The error code.</param>
    private sealed record ErrorReply(int SchemaVersion, string Error);
}
