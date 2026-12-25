// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The four station tools of the MCP route. The SDK builds one instance per call. A failure that no reply form covers answers
/// <c>internal_error</c>, with the failure's type in the log and nothing of it in the reply.
/// </summary>
/// <param name="logger">The logger of the tool log line.</param>
/// <param name="mute">The mute control.</param>
/// <param name="status">The station status.</param>
/// <param name="reader">The as-run reader.</param>
/// <param name="settings">The MCP settings.</param>
[McpServerToolType]
internal sealed class StationTools(
    ILogger<StationTools> logger,
    MuteControl mute,
    StationStatus status,
    AsRunReader reader,
    IOptions<McpSettings> settings)
{
    /// <summary>The route of the MCP endpoint.</summary>
    public const string Route = "/mcp";

    /// <summary>The schema version of every reply.</summary>
    public const int SchemaVersion = 2;

    private const string StatusTool = "status";
    private const string HistoryTool = "history";
    private const string MuteTool = "mute";
    private const string UnmuteTool = "unmute";

    /// <summary>The log outcome of a read tool that replied.</summary>
    private const string ReadOutcome = "ok";

    /// <summary>Reports the station status.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = StatusTool, ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(StatusReply))]
    public async Task<CallToolResult> StatusAsync(CancellationToken cancellationToken)
    {
        StatusReply reply;
        try
        {
            reply = await status.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return this.Failed(StatusTool, ex);
        }

        ToolLog.Ended(logger, StatusTool, ReadOutcome, reply.Programme?.ProgrammeId);
        return ToolReply.Of(reply, isError: false);
    }

    /// <summary>Reports the as-run history, one page at a time.</summary>
    /// <param name="programme_id">Only the records of this programme.</param>
    /// <param name="from">Only the records from this time on, ISO 8601 with an offset; needs <c>to</c>.</param>
    /// <param name="to">Only the records before this time, ISO 8601 with an offset; needs <c>from</c>.</param>
    /// <param name="page_size">The records per page, a whole number; the largest page when absent.</param>
    /// <param name="continuation">The continuation of the previous page.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = HistoryTool, ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(HistoryPage))]
    public CallToolResult History(
        string? programme_id = null,
        string? from = null,
        string? to = null,
        JsonElement? page_size = null,
        string? continuation = null)
    {
        (HistoryPage? Page, string? Error) result;
        try
        {
            result = HistoryPage.Read(reader.Records(), programme_id, from, to, page_size, continuation, settings.Value.HistoryMaxPageSize);
        }
        catch (Exception ex)
        {
            return this.Failed(HistoryTool, ex);
        }

        // The argument enters the log scope only in the form of a programme id.
        string? logged = programme_id is not null && ProgrammeIds.IsProgrammeId(programme_id) ? programme_id : null;
        if (result.Page is not { } page)
        {
            ToolLog.Ended(logger, HistoryTool, result.Error!, logged);
            return ToolErrors.Reply(result.Error!);
        }

        ToolLog.Ended(logger, HistoryTool, ReadOutcome, logged);
        return ToolReply.Of(page, isError: false);
    }

    /// <summary>Mutes the room speaker for the programme in progress; the programme plays on.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = MuteTool, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    public Task<CallToolResult> MuteAsync(CancellationToken cancellationToken) => this.ChangeAsync(MuteTool, mute.MuteAsync, cancellationToken);

    /// <summary>Unmutes the room speaker at once, also in the middle of an entry.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = UnmuteTool, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    public Task<CallToolResult> UnmuteAsync(CancellationToken cancellationToken) => this.ChangeAsync(UnmuteTool, mute.UnmuteAsync, cancellationToken);

    /// <summary>
    /// Runs a mute change and gives its reply: the outcome and the state; <c>sink_control_failed</c> when the command failed;
    /// <c>state_not_saved</c> with the outcome and the state when the file could not be written or removed. One log line per call.
    /// </summary>
    private async Task<CallToolResult> ChangeAsync(string tool, Func<CancellationToken, Task<MuteChange>> change, CancellationToken cancellationToken)
    {
        string? before = mute.State.ProgrammeId;
        MuteChange result;
        try
        {
            result = await change(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return this.Failed(tool, ex);
        }

        string? programmeId = result.State.ProgrammeId ?? before;
        string outcome = result.Outcome;
        if (outcome == MuteControl.SinkControlFailed)
        {
            ToolLog.Ended(logger, tool, ToolErrors.SinkControlFailed, programmeId);
            return ToolErrors.Reply(ToolErrors.SinkControlFailed);
        }

        if (!result.Saved)
        {
            ToolLog.Ended(logger, tool, ToolErrors.StateNotSaved, programmeId);
            return ToolReply.Of(new MuteErrorReply(SchemaVersion, ToolErrors.StateNotSaved, outcome, result.State), isError: true);
        }

        ToolLog.Ended(logger, tool, outcome, programmeId);
        return ToolReply.Of(new MuteReply(SchemaVersion, outcome, result.State), isError: false);
    }

    /// <summary>Logs the failure's type and the end of the call, and gives the <c>internal_error</c> reply.</summary>
    private CallToolResult Failed(string tool, Exception failure)
    {
        logger.LogError("MCP tool {Tool} failed ({Failure}).", tool, failure.GetType().Name);
        ToolLog.Ended(logger, tool, ToolErrors.InternalError, programmeId: null);
        return ToolErrors.Reply(ToolErrors.InternalError);
    }

    /// <summary>The reply of <c>mute</c> and <c>unmute</c>.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="Mute">The mute state after the call.</param>
    private sealed record MuteReply(int SchemaVersion, string Outcome, MuteState Mute);

    /// <summary>The error reply of a mute change whose file was not saved, with the fields of the reply.</summary>
    /// <param name="SchemaVersion">The reply schema version.</param>
    /// <param name="Error">The error code.</param>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="Mute">The mute state after the call.</param>
    private sealed record MuteErrorReply(int SchemaVersion, string Error, string Outcome, MuteState Mute);
}
