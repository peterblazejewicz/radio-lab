// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Programme;

namespace LabRadio.Director.Host.Mcp;

/// <summary>The one log line of each tool call. It holds the tool and the outcome only, never an argument or a header.</summary>
internal static class ToolLog
{
    /// <summary>The log outcome of a read tool that replied.</summary>
    public const string ReadOutcome = "ok";

    /// <summary>Writes the end of a tool call, with the programme id in the log scope when the call concerns one.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="tool">The tool name.</param>
    /// <param name="outcome">The reply's outcome or error code.</param>
    /// <param name="programmeId">The programme the call concerns, or null.</param>
    public static void Ended(ILogger logger, string tool, string outcome, string? programmeId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        using IDisposable? scope = programmeId is null
            ? null
            : logger.BeginScope(new Dictionary<string, object> { [PreparationRunner.ProgrammeIdKey] = programmeId });
        logger.LogInformation("MCP tool {Tool} ended: {Outcome}", tool, outcome);
    }
}
