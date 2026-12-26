// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.Telemetry;

/// <summary>
/// Tests for <see cref="AgentTelemetryExtensions"/>: no span of an agent holds the instructions, the message or the reply, also when the
/// environment asks for them. The library reads that variable once per process, so the check runs in a process of its own.
/// </summary>
public sealed class AgentTelemetryTests
{
    private const string CaptureVariable = "OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT";
    private const string AgentSourceName = "Experimental.Microsoft.Agents.AI";
    private const string Instructions = "instructions-of-the-probe";
    private const string Message = "message-of-the-probe";
    private const string Reply = "reply-of-the-probe";

    /// <summary>This test program, started again with the variable set and the explicit test only, passes that one test.</summary>
    [Fact]
    public async Task UseLabRadioTelemetry_ProcessWithCaptureVariable_CapturesNoTextAsync()
    {
        // Arrange & Act
        (int exitCode, string output) = await ChildTestProcess.RunAsync(
            typeof(AgentTelemetryTests),
            nameof(this.UseLabRadioTelemetry_EnvironmentAsksForText_CapturesNoTextAsync),
            CaptureVariable,
            "true");

        // Assert
        Assert.True(exitCode == 0, output);
        Assert.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0", output);
    }

    /// <summary>
    /// With the variable set to <c>true</c>, an agent with the library's own registration writes the text into its spans, and the same
    /// agent with the shared extension writes the same two spans, of the agent and of the chat call, without it.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task UseLabRadioTelemetry_EnvironmentAsksForText_CapturesNoTextAsync()
    {
        // Arrange
        Assert.Equal("true", Environment.GetEnvironmentVariable(CaptureVariable));

        // Act
        string[] unguarded = await SpansOfRunAsync(builder => builder.UseOpenTelemetry());
        string[] guarded = await SpansOfRunAsync(builder => builder.UseLabRadioTelemetry());

        // Assert
        Assert.Equal(2, unguarded.Length);
        Assert.All(unguarded, span => Assert.All([Message, Reply], text => Assert.Contains(text, span)));
        Assert.Contains(unguarded, span => span.Contains(Instructions, StringComparison.Ordinal));
        Assert.Equal(2, guarded.Length);
        Assert.All(guarded, span => Assert.All([Instructions, Message, Reply], text => Assert.DoesNotContain(text, span)));
    }

    /// <summary>Runs an agent once and gives each span as one text: its name, its status, its tags and the tags of its events.</summary>
    private static async Task<string[]> SpansOfRunAsync(Func<AIAgentBuilder, AIAgentBuilder> addTelemetry)
    {
        List<Activity> exported = [];
        using TracerProvider provider = Sdk.CreateTracerProviderBuilder().AddSource(AgentSourceName).AddInMemoryExporter(exported).Build();
        using AnsweringChatClient chat = new();
        AIAgent agent = addTelemetry(new ChatClientAgent(chat, instructions: Instructions, name: "probe").AsBuilder()).Build();

        AgentResponse response = await agent.RunAsync(Message, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(false);

        Assert.Equal(Reply, response.Text);
        provider.ForceFlush();
        return [.. exported.Select(Describe)];
    }

    private static string Describe(Activity span) => string.Join(
        '\n',
        [span.DisplayName, span.StatusDescription, .. span.TagObjects.Concat(span.Events.SelectMany(e => e.Tags)).Select(tag => $"{tag.Key}={tag.Value}")]);

    /// <summary>A chat client that answers every request with the reply of the probe.</summary>
    private sealed class AnsweringChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
