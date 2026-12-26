// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Speech.Host.Synthesis;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Speech.Host.Agent;

/// <summary>
/// The speech agent <c>labradio.speech</c>: a code-only <see cref="AIAgent"/> without a model. The request
/// is the envelope JSON in one <see cref="TextContent"/>, with <c>op</c> and <c>version</c> also in the run options'
/// additional properties (A2A message metadata); the reply is the envelope JSON in one <see cref="TextContent"/>.
/// It is stateless per call, so its session is empty.
/// </summary>
/// <param name="speech">The speech service.</param>
internal sealed class SpeechAgent(SpeechService speech) : AIAgent
{
    private static readonly JsonElement s_emptySessionState = JsonElement.Parse("{}");

    /// <inheritdoc/>
    public override string? Name => SpeechEnvelope.AgentName;

    /// <inheritdoc/>
    public override string? Description => "Renders English text to stored speech audio and returns its id.";

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default) =>
        new(new SpeechSession());

    /// <inheritdoc/>
    protected override ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(s_emptySessionState);

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(new SpeechSession());

    /// <inheritdoc/>
    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default)
    {
        string reply = await this.ReplyAsync(messages, options, cancellationToken).ConfigureAwait(false);
        return new AgentResponse(new ChatMessage(ChatRole.Assistant, [new TextContent(reply)]) { MessageId = NewId() })
        {
            AgentId = this.Id,
            ResponseId = NewId(),
        };
    }

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // The A2A handler calls the streaming run for every message and aggregates the updates.
        string reply = await this.ReplyAsync(messages, options, cancellationToken).ConfigureAwait(false);
        yield return new AgentResponseUpdate(ChatRole.Assistant, [new TextContent(reply)])
        {
            AgentId = this.Id,
            ResponseId = NewId(),
            MessageId = NewId(),
        };
    }

    private async Task<string> ReplyAsync(IEnumerable<ChatMessage> messages, AgentRunOptions? options, CancellationToken cancellationToken)
    {
        List<TextContent> texts = [.. messages.SelectMany(m => m.Contents).OfType<TextContent>()];
        SpeechEnvelope reply;
        if (texts.Count != 1)
        {
            reply = SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, SpeechEnvelopeCodec.EnvelopeField);
        }
        else if (!SpeechEnvelopeCodec.TryParseRequest(texts[0].Text, out SpeechEnvelope? request, out SpeechEnvelope? error))
        {
            reply = error;
        }
        else if (!MetadataAgrees(options?.AdditionalProperties, SpeechEnvelope.OpMetadataKey, request.Op)
            || !MetadataAgrees(options?.AdditionalProperties, SpeechEnvelope.VersionMetadataKey, request.Version.ToString(CultureInfo.InvariantCulture)))
        {
            reply = SpeechEnvelope.Failure(request.IdempotencyKey, SpeechErrorCode.InvalidEnvelope, "metadata");
        }
        else
        {
            reply = await speech.SpeakAsync(request.IdempotencyKey!, request.Payload!.Text, cancellationToken).ConfigureAwait(false);
        }

        return SpeechEnvelopeCodec.Serialize(reply);
    }

    /// <summary>A metadata value that is present must equal the envelope value; values arrive as JSON or as CLR values.</summary>
    private static bool MetadataAgrees(AdditionalPropertiesDictionary? metadata, string key, string expected)
    {
        if (metadata is null || !metadata.TryGetValue(key, out object? value) || value is null)
        {
            return true;
        }

        try
        {
            string? actual = value switch
            {
                JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
                JsonElement e => e.GetRawText(),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };
            return string.Equals(actual, expected, StringComparison.Ordinal);
        }
        catch (InvalidOperationException)
        {
            // GetString throws on an escaped lone surrogate, which equals no envelope value.
            return false;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private sealed class SpeechSession : AgentSession;
}
