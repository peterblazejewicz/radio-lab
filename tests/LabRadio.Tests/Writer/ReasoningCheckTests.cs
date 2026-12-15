// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Writer;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the reply checks: reasoning content and thinking markers are writer errors (FR-011, FR-044, SC-011).</summary>
public sealed class ReasoningCheckTests : IDisposable
{
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-reasoning-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A fixture reply with <c>reasoning_content</c> through the real adapter gives a writer error (SC-011: 1 of 1).</summary>
    [Fact]
    public async Task WriteAsync_ReplyWithReasoningContent_GivesReasoningErrorAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "The user wants a flash. I should restate the title."));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(new WriterInput("item-1", "Hall opens", "Title: Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterReply(WriterReplyStatus.WriterError, null, WriterError.Reasoning, "stop"), reply);
    }

    /// <summary>A blank reasoning content is not a reasoning reply.</summary>
    [Fact]
    public async Task WriteAsync_BlankReasoningContent_IsAcceptedAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "  "));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(new WriterInput("item-1", "Hall opens", "Title: Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriterReplyStatus.Ok, reply.Status);
    }

    /// <summary>Each thinking marker, in any case, gives a writer error (contracts/writer-request.md "Reply checks").</summary>
    /// <param name="marker">The marker in the reply text.</param>
    [Theory]
    [InlineData("<|think|>")]
    [InlineData("<|channel>")]
    [InlineData("<channel|>")]
    [InlineData("<|turn>")]
    [InlineData("<turn|>")]
    [InlineData("<think>")]
    [InlineData("</think>")]
    [InlineData("<thinking>")]
    [InlineData("</thinking>")]
    [InlineData("<start_of_turn>")]
    [InlineData("<end_of_turn>")]
    [InlineData("<THINK>")]
    [InlineData("<Start_Of_Turn>")]
    public async Task WriteAsync_ReplyWithMarker_GivesReasoningErrorAsync(string marker)
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens." + marker));
        WriterAgent writer = this.Create(server.BaseUrl);

        // Act
        WriterReply reply = await writer.WriteAsync(new WriterInput("item-1", "Hall opens", "Title: Hall opens"), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriterReplyStatus.WriterError, reply.Status);
        Assert.Equal(WriterError.Reasoning, reply.Error);
    }

    private WriterAgent Create(Uri baseUrl)
    {
        var settings = TestSettings.Writer(TestSettings.Configuration(this._stateRoot, baseUrl));
        HttpClient http = new() { Timeout = settings.Value.CallTimeout };
        ReplayCorpus corpus = new(new StateRootPaths(this._stateRoot), NullLogger<ReplayCorpus>.Instance);
        return new WriterAgent(http, WriterPrompt.LoadEmbedded(), corpus, settings, new FakeTimeProvider(), NullLoggerFactory.Instance);
    }
}
