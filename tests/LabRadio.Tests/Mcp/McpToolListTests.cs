// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Tests.Fakes;
using LabRadio.Tests.Licensing;
using LabRadio.Tests.Support;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace LabRadio.Tests.Mcp;

/// <summary>Tests for the tool list of the MCP route: names and annotations, as literals, and no trace of the removed question stub.</summary>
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

    /// <summary>A call of a removed tool with the control token gets the error of an unknown tool.</summary>
    /// <param name="tool">The removed tool.</param>
    [Theory]
    [InlineData("pending_questions")]
    [InlineData("answer")]
    public async Task CallTool_RemovedTool_GivesTheUnknownToolErrorAsync(string tool)
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(s_speech, new FakeAudioPlayer());
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpProtocolException error = await Assert.ThrowsAsync<McpProtocolException>(() => client.CallAsync(tool));

        // Assert
        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
        Assert.Contains($"Unknown tool: '{tool}'", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// No file under <c>src/</c>, neither the sample environment file nor the read-me, names a tool, the route, a setting or a type of the
    /// removed question stub.
    /// </summary>
    [Fact]
    public void Repository_ProductSampleAndReadme_HaveNoUseOfTheQuestionStub()
    {
        // Arrange
        string[] traces =
        [
            "pending_questions", "/control/ask", "LabRadio:Question", "LabRadio__Question", "QuestionSettings", "QuestionTools",
            "PendingQuestions", "QuestionSweeper", "QuestionTrigger", "QuestionWorkflow", "QuestionEndExecutor", "OpenQuestion", "AskOutcome",
            "AskResult", "Director.Host.Questions", "unknown_question", "already_answered", "invalid_answer", "question_failed",
        ];
        string root = GplIsolationTests.FindRepositoryRoot();
        string[] files =
        [
            .. Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")),
            Path.Combine(root, "deploy", "labradio.env.example"),
            Path.Combine(root, "README.md"),
        ];

        // Act
        List<string> uses = [];
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            uses.AddRange(traces.Where(t => text.Contains(t, StringComparison.Ordinal)).Select(t => $"{Path.GetRelativePath(root, file)}: {t}"));
        }

        // Assert
        Assert.True(uses.Count == 0, $"{uses.Count} use(s) of the question stub:{Environment.NewLine}{string.Join(Environment.NewLine, uses)}");
    }
}
