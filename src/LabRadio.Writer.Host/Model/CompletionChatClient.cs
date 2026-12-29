// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using LabRadio.Shared.Configuration;
using LabRadio.Writer.Host.Configuration;
using Microsoft.Extensions.AI;

namespace LabRadio.Writer.Host.Model;

/// <summary>
/// The client of the first translation model: sends the prompt as token ids to the native <c>/completion</c> route of llama-server,
/// because the chat route of the server would split the text with the vocabulary of the model file. The user message of a call is the
/// title alone. A fault leaves as the exception of the HTTP client or of the parser, for <see cref="ModelFaultChatClient"/>.
/// </summary>
/// <param name="http">The HTTP client of the model server; it has no timeout of its own and follows no redirect.</param>
/// <param name="encoder">The encoder of the model.</param>
/// <param name="template">The prompt template.</param>
/// <param name="settings">The model settings.</param>
internal sealed class CompletionChatClient(HttpClient http, UnigramEncoder encoder, string template, ModelSettings settings) : IChatClient
{
    private const string CompletionPath = "completion";

    /// <summary>The end of a turn, as text: the model can also write it out instead of its end token.</summary>
    private const string StopText = "</s>";

    /// <summary>The default model id gives the span of the call its name; the address stays out, because the spans show it.</summary>
    private readonly ChatClientMetadata _metadata = new(defaultModelId: settings.File);

    /// <inheritdoc/>
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        string title = messages.Last(m => m.Role == ChatRole.User).Text;
        string body = JsonSerializer.Serialize(new
        {
            prompt = encoder.Encode(template, title),
            temperature = options?.Temperature,
            n_predict = options?.MaxOutputTokens,
            cache_prompt = false,
            stop = new[] { StopText },
        });
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(settings.BaseUrl, CompletionPath))
        {
            Content = new StringContent(body, Encoding.UTF8, MediaTypeNames.Application.Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenSetting.BearerScheme, settings.ApiKey);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        JsonElement reply = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
        string text = reply.GetProperty("content").GetString() ?? throw new JsonException("The completion has no text.");
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = FinishReasonOf(reply) };
    }

    /// <inheritdoc/>
    /// <remarks>The writer calls the agent's non-streaming run only.</remarks>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The completion client answers non-streaming calls only.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null) => serviceKey is not null
        ? null
        : serviceType.IsInstanceOfType(this) ? this : serviceType.IsInstanceOfType(this._metadata) ? this._metadata : null;

    /// <inheritdoc/>
    /// <remarks>The HTTP client belongs to the caller.</remarks>
    public void Dispose()
    {
    }

    /// <summary>The finish reason of a completion. One that does not say how it ended is a fault: it can be cut, and nothing else would show it.</summary>
    private static ChatFinishReason FinishReasonOf(JsonElement reply) => reply.GetProperty("stop_type").GetString() switch
    {
        "eos" or "word" => ChatFinishReason.Stop,
        "limit" => ChatFinishReason.Length,
        _ => throw new JsonException("The completion does not say how it ended."),
    };
}
