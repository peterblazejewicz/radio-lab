// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using ModelContextProtocol.Protocol;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The closed list of tool error codes and the error reply: <c>isError</c> true, the structured content
/// <c>{"schema_version":1,"error":"&lt;code&gt;"}</c> and one text block with the same JSON. A reply never holds exception text.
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
    public const string SinkControlFailed = "sink_control_failed";

    /// <summary>A mute change made in memory whose state file could not be written or removed.</summary>
    public const string StateNotSaved = "state_not_saved";

    /// <summary>Any other failure.</summary>
    public const string InternalError = "internal_error";

    /// <summary>Builds the error reply of a code.</summary>
    /// <param name="code">One of the codes of this class.</param>
    /// <returns>The reply.</returns>
    public static CallToolResult Reply(string code) => Result(new ErrorReply(StationTools.SchemaVersion, code), isError: true);

    /// <summary>Builds a reply: the structured content and one text block with the same JSON.</summary>
    /// <typeparam name="T">The type of the structured content.</typeparam>
    /// <param name="content">The structured content.</param>
    /// <param name="isError">Whether the reply is a tool error.</param>
    /// <returns>The reply.</returns>
    public static CallToolResult Result<T>(T content, bool isError)
    {
        JsonElement structured = JsonSerializer.SerializeToElement(content, RecordJson.Options);
        return new CallToolResult
        {
            IsError = isError,
            StructuredContent = structured,
            Content = [new TextContentBlock { Text = structured.GetRawText() }],
        };
    }

    /// <summary>The structured content of an error reply.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Error">The error code.</param>
    private sealed record ErrorReply(int SchemaVersion, string Error);
}
