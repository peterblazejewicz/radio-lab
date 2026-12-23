// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Playout;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The four station tools of the MCP route. The SDK builds one instance per call. Until a tool's reply is built, the tool answers
/// <c>internal_error</c>.
/// </summary>
/// <param name="logger">The logger of the tool log line.</param>
/// <param name="mute">The mute control.</param>
[McpServerToolType]
internal sealed class StationTools(ILogger<StationTools> logger, MuteControl mute)
{
    /// <summary>The route of the MCP endpoint.</summary>
    public const string Route = "/mcp";

    /// <summary>The schema version of every reply.</summary>
    public const int SchemaVersion = 1;

    private const string StatusTool = "status";
    private const string HistoryTool = "history";
    private const string MuteTool = "mute";
    private const string UnmuteTool = "unmute";

    /// <summary>Reports the station status.</summary>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = StatusTool, ReadOnly = true, Idempotent = true, OpenWorld = false)]
    public CallToolResult Status() => this.Failed(StatusTool);

    /// <summary>Reports the as-run history.</summary>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = HistoryTool, ReadOnly = true, Idempotent = true, OpenWorld = false)]
    public CallToolResult History() => this.Failed(HistoryTool);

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
            logger.LogError("MCP tool {Tool} failed ({Failure}).", tool, ex.GetType().Name);
            return this.Failed(tool);
        }

        string? programmeId = result.State.ProgrammeId ?? before;
        if (result.Outcome is not { } outcome)
        {
            ToolLog.Ended(logger, tool, ToolErrors.SinkControlFailed, programmeId);
            return ToolErrors.Reply(ToolErrors.SinkControlFailed);
        }

        if (!result.Saved)
        {
            ToolLog.Ended(logger, tool, ToolErrors.StateNotSaved, programmeId);
            return ToolErrors.Result(new MuteErrorReply(SchemaVersion, ToolErrors.StateNotSaved, outcome, result.State), isError: true);
        }

        ToolLog.Ended(logger, tool, outcome, programmeId);
        return ToolErrors.Result(new MuteReply(SchemaVersion, outcome, result.State), isError: false);
    }

    /// <summary>Logs the end of a call and gives the <c>internal_error</c> reply.</summary>
    private CallToolResult Failed(string tool)
    {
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
