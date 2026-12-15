// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.AI;

namespace LabRadio.Director.Host.Writer;

/// <summary>
/// The <c>live</c> writer client (FR-038, research.md R12): passes each call to the model server adapter and appends one
/// <see cref="ReplayRecord"/> per answered call to <c>replay/writer.jsonl</c>, of which it is the only writer. A failed write propagates
/// (FR-038). The writer calls the agent's non-streaming run, which calls <see cref="GetResponseAsync"/> only; a streaming call is refused,
/// so no call goes unrecorded.
/// </summary>
/// <param name="inner">The model server adapter.</param>
/// <param name="corpus">The replay corpus.</param>
/// <param name="promptSha256">The frozen prompt hash.</param>
/// <param name="modelFile">The model file name.</param>
/// <param name="time">The clock of the record time.</param>
internal sealed class RecordingChatClient(IChatClient inner, ReplayCorpus corpus, string promptSha256, string modelFile, TimeProvider time) : DelegatingChatClient(inner)
{
    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ChatResponse response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        string input = messages.Last(m => m.Role == ChatRole.User).Text;
        TextReasoningContent[] reasoning = [.. response.Messages.SelectMany(m => m.Contents).OfType<TextReasoningContent>()];
        ReplayRecord record = new(
            ReplayCorpus.Key(promptSha256, input, modelFile),
            promptSha256,
            input,
            response.Text,
            reasoning.Length == 0 ? null : string.Concat(reasoning.Select(c => c.Text)),
            response.FinishReason?.Value,
            modelFile,
            time.GetUtcNow());
        await corpus.AppendAsync(record, cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <inheritdoc/>
    /// <remarks>The writer calls the agent's non-streaming run only.</remarks>
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The recording client records non-streaming calls only.");
}
