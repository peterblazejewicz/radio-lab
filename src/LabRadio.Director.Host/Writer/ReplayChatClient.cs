// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host.Writer;

/// <summary>A writer call in <c>replay</c> mode whose key has no record in the corpus (US5 scenario 3); the news executor maps it to a writer error.</summary>
/// <param name="key">The replay key.</param>
internal sealed class ReplayMissException(string key) : Exception($"The replay corpus has no record for key {key}.")
{
    /// <summary>Gets the replay key.</summary>
    public string Key { get; } = key;
}

/// <summary>
/// The <c>replay</c> writer client (FR-038, research.md R12): answers each call only from <c>replay/writer.jsonl</c>, by the key of the call's
/// writer input text. It has no inner client and builds no adapter, so no request leaves the host; a key with no record throws
/// <see cref="ReplayMissException"/>.
/// </summary>
/// <param name="corpus">The replay corpus.</param>
/// <param name="promptSha256">The frozen prompt hash.</param>
/// <param name="modelFile">The model file name.</param>
internal sealed class ReplayChatClient(ReplayCorpus corpus, string promptSha256, string modelFile) : IChatClient
{
    /// <inheritdoc/>
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        string key = ReplayCorpus.Key(promptSha256, messages.Last(m => m.Role == ChatRole.User).Text, modelFile);
        if (!corpus.Load().TryGetValue(key, out ReplayRecord? record))
        {
            throw new ReplayMissException(key);
        }

        List<AIContent> contents = record.Reasoning is null ? [] : [new TextReasoningContent(record.Reasoning)];
        contents.Add(new TextContent(record.Response));
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            FinishReason = record.FinishReason is null ? null : new ChatFinishReason(record.FinishReason),
        });
    }

    /// <inheritdoc/>
    /// <remarks>The writer calls the agent's non-streaming run only.</remarks>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The replay client answers non-streaming calls only.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
