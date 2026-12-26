// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.WriterHost;

/// <summary>
/// Tests that what a chat client writes into the additional properties of its response reaches the caller of the agent that is built
/// over it, through the shared telemetry: the origin of a reply and whether it is recorded travel this way.
/// </summary>
public sealed class ReplyMarksTests
{
    private const string AgentSourceName = "Experimental.Microsoft.Agents.AI";
    private const string AgentName = "marks-probe";
    private const string OriginMark = "origin";
    private const string RecordedMark = "recorded";

    /// <summary>Both marks reach the response of the built agent with their values, while its telemetry records spans.</summary>
    /// <param name="source">The origin that the chat client sets.</param>
    /// <param name="recorded">The "recorded" value that the chat client sets.</param>
    [Theory]
    [InlineData(WriteSource.Model, true)]
    [InlineData(WriteSource.Model, false)]
    [InlineData(WriteSource.Corpus, true)]
    public async Task RunAsync_MarksSetByTheChatClient_ReachTheAgentResponseAsync(WriteSource source, bool recorded)
    {
        // Arrange
        List<System.Diagnostics.Activity> exported = [];
        using TracerProvider provider = Sdk.CreateTracerProviderBuilder().AddSource(AgentSourceName).AddInMemoryExporter(exported).Build();
        using MarkingChatClient chat = new(source, recorded);
        AIAgent agent = new ChatClientAgent(chat, instructions: "Write.", name: AgentName).AsBuilder().UseLabRadioTelemetry().Build();

        // Act
        AgentResponse response = await agent.RunAsync("Title: Hall opens", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(response.AdditionalProperties);
        Assert.Equal(source, response.AdditionalProperties[OriginMark]);
        Assert.Equal(recorded, response.AdditionalProperties[RecordedMark]);
        provider.ForceFlush();
        Assert.Contains(exported, span => span.DisplayName.Contains(AgentName, StringComparison.Ordinal));
    }

    /// <summary>A chat client that answers every request with a response that carries both marks.</summary>
    private sealed class MarkingChatClient(WriteSource source, bool recorded) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A reply."))
            {
                AdditionalProperties = new AdditionalPropertiesDictionary { [OriginMark] = source, [RecordedMark] = recorded },
            });

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
