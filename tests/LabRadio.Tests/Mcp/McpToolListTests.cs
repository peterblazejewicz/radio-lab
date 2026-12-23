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

    /// <summary>The list is exactly the four station tools.</summary>
    [Fact]
    public async Task ListTools_ControlToken_GivesExactlyTheFourToolsAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        IReadOnlyList<Tool> tools = await client.ListToolsAsync();

        // Assert
        Assert.Equal(["history", "mute", "status", "unmute"], tools.Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>The read tools are read-only; the mute tools change state, are not destructive; all are idempotent and closed-world.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="readOnly">The read-only hint.</param>
    /// <param name="destructive">The destructive hint, or null when not set.</param>
    [Theory]
    [InlineData("status", true, null)]
    [InlineData("history", true, null)]
    [InlineData("mute", false, false)]
    [InlineData("unmute", false, false)]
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
}
