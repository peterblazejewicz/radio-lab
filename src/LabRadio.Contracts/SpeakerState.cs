// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The state of the room speaker, the reply of each tool of the audio output agent.</summary>
/// <param name="Level">The level in per cent (0 to 100); null when the device has not been read yet.</param>
/// <param name="Muted">Whether the speaker is muted.</param>
/// <param name="Connected">Whether the device is there; when it is not, the level and the mute are the last known ones.</param>
public sealed record SpeakerState(int? Level, bool Muted, bool Connected)
{
    /// <summary>The route of the MCP endpoint of the audio output agent.</summary>
    public const string Route = "/mcp";

    /// <summary>The tool that reads the state.</summary>
    public const string StateTool = "state";

    /// <summary>The tool that mutes the speaker.</summary>
    public const string MuteTool = "mute";

    /// <summary>The tool that unmutes the speaker.</summary>
    public const string UnmuteTool = "unmute";
}
