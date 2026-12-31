// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using LabRadio.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LabRadio.AudioOutput.Host;

/// <summary>The error reply of a tool.</summary>
/// <param name="Error">The error code.</param>
internal sealed record SpeakerError(string Error);

/// <summary>The four tools of the audio output agent. Each replies with the state of the speaker or with an error code.</summary>
/// <param name="speaker">The speaker.</param>
[McpServerToolType]
internal sealed class SpeakerTools(Speaker speaker)
{
    /// <summary>The tool that sets the level.</summary>
    public const string SetLevelTool = "set_level";

    private const string InvalidLevel = "invalid_level";

    /// <summary>Mutes the speaker.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = SpeakerState.MuteTool, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(SpeakerState))]
    [Description("Mutes the room speaker until the next unmute or the set time of the day.")]
    public async Task<CallToolResult> MuteAsync(CancellationToken cancellationToken) =>
        Reply(await speaker.MuteAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Unmutes the speaker.</summary>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = SpeakerState.UnmuteTool, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(SpeakerState))]
    [Description("Unmutes the room speaker.")]
    public async Task<CallToolResult> UnmuteAsync(CancellationToken cancellationToken) =>
        Reply(await speaker.UnmuteAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Sets the level. The argument is raw JSON: a number type would also read a text such as <c>"50"</c>.</summary>
    /// <param name="level">The level.</param>
    /// <param name="cancellationToken">The request token.</param>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = SetLevelTool, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(SpeakerState))]
    [Description("Sets the level of the room speaker; the mute does not change.")]
    public async Task<CallToolResult> SetLevelAsync(
        [Description("The level in per cent, a whole number from 0 to 100.")] JsonElement? level = null,
        CancellationToken cancellationToken = default) =>
        level is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out int value) && value is >= 0 and <= Speaker.MaxLevel
            ? Reply(await speaker.SetLevelAsync(value, cancellationToken).ConfigureAwait(false))
            : Reply((null, InvalidLevel));

    /// <summary>
    /// Reads the state; it runs no command and waits for no other call. The display asks for it twice a second, so the span of an
    /// answered request is not exported; that of a refused or failed one is.
    /// </summary>
    /// <returns>The reply.</returns>
    [McpServerTool(Name = SpeakerState.StateTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(SpeakerState))]
    [Description("Reads the level and the mute of the room speaker and whether it is connected.")]
    public CallToolResult State()
    {
        CallToolResult reply = Reply((speaker.State, null));
        Activity.Current?.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        return reply;
    }

    /// <summary>Builds the reply: the structured content and one text block with the same JSON.</summary>
    private static CallToolResult Reply((SpeakerState? State, string? Error) result)
    {
        JsonElement content = result.Error is { } error
            ? JsonSerializer.SerializeToElement(new SpeakerError(error), RecordJson.Options)
            : JsonSerializer.SerializeToElement(result.State, RecordJson.Options);
        return new CallToolResult
        {
            IsError = result.Error is not null,
            StructuredContent = content,
            Content = [new TextContentBlock { Text = content.GetRawText() }],
        };
    }
}
