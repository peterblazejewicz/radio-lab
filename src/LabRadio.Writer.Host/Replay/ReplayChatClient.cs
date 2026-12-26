// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using Microsoft.Extensions.AI;

namespace LabRadio.Writer.Host.Replay;

/// <summary>A writer call in <c>replay</c> mode whose key has no record in the corpus.</summary>
/// <param name="key">The replay key.</param>
internal sealed class ReplayMissException(string key) : Exception($"The replay corpus has no record for key {key}.")
{
    /// <summary>Gets the replay key.</summary>
    public string Key { get; } = key;
}

/// <summary>
/// The writer client that answers from <c>replay/writer.jsonl</c>, by the key of the call's writer input text. With no inner client
/// (<c>replay</c> mode) no request leaves the host and a key with no record throws <see cref="ReplayMissException"/>; with one, a
/// call whose key has no record goes to it.
/// </summary>
/// <param name="corpus">The replay corpus.</param>
/// <param name="promptSha256">The frozen prompt hash.</param>
/// <param name="modelFile">The model file name.</param>
/// <param name="inner">The client of the calls with no record, or null for none.</param>
internal sealed class ReplayChatClient(ReplayCorpus corpus, string promptSha256, string modelFile, IChatClient? inner = null) : IChatClient
{
    /// <inheritdoc/>
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        string key = ReplayCorpus.Key(promptSha256, messages.Last(m => m.Role == ChatRole.User).Text, modelFile);
        if (!corpus.Load().TryGetValue(key, out ReplayRecord? record))
        {
            return inner is null
                ? throw new ReplayMissException(key)
                : inner.GetResponseAsync(messages, options, cancellationToken);
        }

        List<AIContent> contents = record.Reasoning is null ? [] : [new TextReasoningContent(record.Reasoning)];
        contents.Add(new TextContent(record.Response));
        ChatResponse response = new(new ChatMessage(ChatRole.Assistant, contents))
        {
            FinishReason = record.FinishReason is null ? null : new ChatFinishReason(record.FinishReason),
        };
        ReplyMarks.Set(response, WriteSource.Corpus, recorded: true);
        return Task.FromResult(response);
    }

    /// <inheritdoc/>
    /// <remarks>The writer calls the agent's non-streaming run only.</remarks>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The replay client answers non-streaming calls only.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : inner?.GetService(serviceType, serviceKey);
    }

    /// <inheritdoc/>
    public void Dispose() => inner?.Dispose();
}
