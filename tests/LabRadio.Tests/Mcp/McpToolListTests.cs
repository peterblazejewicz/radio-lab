// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using ModelContextProtocol.Protocol;

namespace LabRadio.Tests.Mcp;

/// <summary>Tests for the tool list of the MCP route: names and annotations, as literals.</summary>
public sealed class McpToolListTests
{
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");

    /// <summary>The list is exactly the four station tools and the two question tools.</summary>
    [Fact]
    public async Task ListTools_ControlToken_GivesExactlyTheSixToolsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        IReadOnlyList<Tool> tools = await client.ListToolsAsync();

        // Assert
        Assert.Equal(["answer", "history", "mute", "pending_questions", "status", "unmute"], tools.Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>The read tools are read-only; the mute tools and <c>answer</c> change state, are not destructive; all are idempotent and closed-world.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="readOnly">The read-only hint.</param>
    /// <param name="destructive">The destructive hint, or null when not set.</param>
    [Theory]
    [InlineData("status", true, null)]
    [InlineData("history", true, null)]
    [InlineData("mute", false, false)]
    [InlineData("unmute", false, false)]
    [InlineData("pending_questions", true, null)]
    [InlineData("answer", false, false)]
    public async Task ListTools_EachTool_HasItsAnnotationsAsync(string tool, bool readOnly, bool? destructive)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        ToolAnnotations annotations = (await client.ListToolsAsync()).Single(t => t.Name == tool).Annotations!;

        // Assert
        Assert.Equal(readOnly, annotations.ReadOnlyHint);
        Assert.True(annotations.IdempotentHint);
        Assert.False(annotations.OpenWorldHint);
        if (destructive is not null)
        {
            Assert.Equal(destructive, annotations.DestructiveHint);
        }
    }

    /// <summary>
    /// The description of <c>answer</c> names the type of both arguments and says that both are required, because the input schema shows
    /// neither. The schema has exactly these two arguments.
    /// </summary>
    [Fact]
    public async Task ListTools_Answer_DescribesItsArgumentsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        Tool answer = Assert.Single(await client.ListToolsAsync(), t => t.Name == "answer");

        // Assert
        Assert.Equal(
            "Answers an open question. Required: question_id (string), the id from pending_questions; choice (string), one of its choices.",
            answer.Description);
        Assert.Equal(["choice", "question_id"], answer.InputSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }
}
