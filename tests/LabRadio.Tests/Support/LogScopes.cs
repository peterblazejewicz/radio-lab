// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using OpenTelemetry.Logs;

namespace LabRadio.Tests.Support;

/// <summary>Reads the log scopes of an exported log line.</summary>
internal static class LogScopes
{
    /// <summary>Gives the attributes of all scopes around a log line.</summary>
    /// <param name="line">The exported log line.</param>
    /// <returns>The attributes.</returns>
    public static IReadOnlyList<KeyValuePair<string, object?>> AttributesOf(LogRecord line)
    {
        List<KeyValuePair<string, object?>> attributes = [];
        line.ForEachScope(
            (scope, list) =>
            {
                foreach (KeyValuePair<string, object?> item in scope)
                {
                    list.Add(item);
                }
            },
            attributes);
        return attributes;
    }
}
