// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LabRadio.Director.Host.Mcp;

/// <summary>
/// The four station tools of the MCP route. The SDK builds one instance per call. Until a tool's reply is built, the tool answers
/// <c>internal_error</c>.
/// </summary>
/// <param name="logger">The logger of the tool log line.</param>
[McpServerToolType]
internal sealed class StationTools(ILogger<StationTools> logger)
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

    /// <summary>Mutes the station.</summary>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = MuteTool, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    public CallToolResult Mute() => this.Failed(MuteTool);

    /// <summary>Unmutes the station.</summary>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = UnmuteTool, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    public CallToolResult Unmute() => this.Failed(UnmuteTool);

    /// <summary>Logs the end of a call and gives the <c>internal_error</c> reply.</summary>
    private CallToolResult Failed(string tool)
    {
        ToolLog.Ended(logger, tool, ToolErrors.InternalError, programmeId: null);
        return ToolErrors.Reply(ToolErrors.InternalError);
    }
}
