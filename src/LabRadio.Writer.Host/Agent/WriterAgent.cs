// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LabRadio.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace LabRadio.Writer.Host.Agent;

/// <summary>
/// The writer agent: reads the request envelope from the one text part of a message and answers with the reply envelope as text.
/// Every failure is a typed error in that reply; only the caller's cancellation leaves the agent, because the A2A server turns an
/// exception into HTTP 500. It keeps no state, so its sessions are empty.
/// </summary>
/// <param name="service">The service that writes the texts and the translations.</param>
/// <param name="logger">The logger of a refused request and of the scope that holds the key of a request.</param>
internal sealed class WriterAgent(WriterService service, ILogger<WriterAgent> logger) : AIAgent
{
    /// <summary>The detail of a request whose metadata does not repeat the operation and the version of its envelope.</summary>
    private const string MetadataDetail = "metadata";

    /// <inheritdoc/>
    public override string? Name => WriteEnvelope.AgentName;

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default) => new(new EmptySession());

    /// <inheritdoc/>
    protected override ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(JsonElement.Parse("{}"));

    /// <inheritdoc/>
    protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
        new(new EmptySession());

    /// <inheritdoc/>
    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default)
    {
        WriteEnvelope reply = await this.AnswerAsync(messages, options, cancellationToken).ConfigureAwait(false);
        return new AgentResponse(new ChatMessage(ChatRole.Assistant, WriteEnvelopeCodec.Serialize(reply))) { AgentId = this.Id };
    }

    /// <inheritdoc/>
    /// <remarks>The A2A server calls this method for every request; the reply is one update.</remarks>
    protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        AgentResponse response = await this.RunCoreAsync(messages, session, options, cancellationToken).ConfigureAwait(false);
        foreach (AgentResponseUpdate update in response.ToAgentResponseUpdates())
        {
            yield return update;
        }
    }

    /// <summary>Whether the metadata holds the operation and the version with the values of the envelope, in the JSON form that the A2A server passes on.</summary>
    private static bool MetadataMatches(AgentRunOptions? options, WriteEnvelope request)
    {
        try
        {
            return options?.AdditionalProperties is { } metadata
                && metadata.TryGetValue(SpeechEnvelope.OpMetadataKey, out object? op)
                && op is JsonElement { ValueKind: JsonValueKind.String } opElement
                && opElement.ValueEquals(request.Op)
                && metadata.TryGetValue(SpeechEnvelope.VersionMetadataKey, out object? version)
                && version is JsonElement { ValueKind: JsonValueKind.Number } versionElement
                && versionElement.TryGetInt32(out int number)
                && number == request.Version;
        }
        catch (InvalidOperationException)
        {
            // An escape of half a surrogate pair is valid JSON syntax that no string can hold, so its comparison throws.
            return false;
        }
    }

    private async Task<WriteEnvelope> AnswerAsync(IEnumerable<ChatMessage> messages, AgentRunOptions? options, CancellationToken cancellationToken)
    {
        // Any other content than one text part is no envelope, as an empty text is none.
        string json = messages.SelectMany(m => m.Contents).ToList() is [TextContent text] ? text.Text : string.Empty;
        _ = WriteEnvelopeCodec.TryParseRequest(json, service.Ops, out WriteEnvelope? request, out WriteEnvelope? errorReply);
        using IDisposable? scope = this.CarryKey((request ?? errorReply)!.IdempotencyKey);
        if (request is null)
        {
            return this.Refused(errorReply!);
        }

        return MetadataMatches(options, request)
            ? await service.WriteAsync(request.Op, request.IdempotencyKey!, request.Payload!, cancellationToken).ConfigureAwait(false)
            : this.Refused(WriteEnvelope.Failure(request.Op, request.IdempotencyKey, WriteErrorCode.InvalidEnvelope, MetadataDetail));
    }

    /// <summary>Puts the key of a request on the span of the agent and, until the scope ends, on every log line; a request without a valid key has none.</summary>
    private IDisposable? CarryKey(string? key)
    {
        if (key is null)
        {
            return null;
        }

        Activity.Current?.SetTag(SpeechEnvelopeCodec.IdempotencyKeyField, key);
        return logger.BeginScope(new Dictionary<string, object> { [SpeechEnvelopeCodec.IdempotencyKeyField] = key });
    }

    /// <summary>Logs a refused request without the detail of its error, which can repeat text that the caller sent.</summary>
    private WriteEnvelope Refused(WriteEnvelope errorReply)
    {
        logger.LogWarning("Write request {IdempotencyKey} refused: {Code}.", errorReply.IdempotencyKey, RecordJson.NameOf(errorReply.Error!.Code));
        return errorReply;
    }

    private sealed class EmptySession : AgentSession;
}
