// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Director.Host.Configuration;

/// <summary>The settings of the MCP tools. Failures name the key, never the value.</summary>
internal sealed class McpSettings
{
    /// <summary>Configuration key of the largest page of the history tool.</summary>
    public const string HistoryMaxPageSizeKey = "LabRadio:Mcp:HistoryMaxPageSize";

    private const int MinPageSize = 1;
    private const int MaxPageSize = 1000;

    /// <summary>Gets the largest page, and the default page, of the history tool (1 to 1000).</summary>
    public int HistoryMaxPageSize { get; private set; }

    /// <summary>Reads the settings from configuration and returns the keys that are missing or invalid.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The failure messages; empty when every setting is valid.</returns>
    internal List<string> Populate(IConfiguration configuration)
    {
        List<string> failures = [];
        if (int.TryParse(configuration[HistoryMaxPageSizeKey], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int size)
            && size is >= MinPageSize and <= MaxPageSize)
        {
            this.HistoryMaxPageSize = size;
        }
        else
        {
            failures.Add($"{HistoryMaxPageSizeKey} is missing or not a whole number from {MinPageSize} to {MaxPageSize}.");
        }

        return failures;
    }
}
