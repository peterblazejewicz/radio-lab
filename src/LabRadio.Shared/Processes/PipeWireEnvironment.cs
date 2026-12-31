// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Shared.Processes;

/// <summary>The environment of a child process that talks to the sound system of the session.</summary>
public static class PipeWireEnvironment
{
    private const string RuntimeDirKey = "XDG_RUNTIME_DIR";
    private const string PipeWireRuntimeDirKey = "PIPEWIRE_RUNTIME_DIR";

    /// <summary>Reads the variables with which PipeWire clients find the sound system, as far as this process has them.</summary>
    /// <returns>The complete environment of the child.</returns>
    public static IReadOnlyDictionary<string, string> Read()
    {
        Dictionary<string, string> environment = [];
        foreach (string key in new[] { RuntimeDirKey, PipeWireRuntimeDirKey })
        {
            if (Environment.GetEnvironmentVariable(key) is { Length: > 0 } value)
            {
                environment[key] = value;
            }
        }

        return environment;
    }
}
