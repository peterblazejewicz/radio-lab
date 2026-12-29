// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Agent;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the reply checks: reasoning content and thinking markers are errors.</summary>
public sealed class ReasoningCheckTests : IDisposable
{
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-reasoning-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A fixture reply with <c>reasoning_content</c> through the real adapter gives a reasoning error.</summary>
    [Fact]
    public async Task WriteAsync_ReplyWithReasoningContent_GivesReasoningErrorAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "The user wants a flash. I should restate the title."));
        using HttpClient http = new();
        using WriterService service = WriterTestHost.CreateService(http, this._stateRoot, server.BaseUrl, new FakeTimeProvider());

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", AllowRecorded: false), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteErrorCode.Reasoning, reply.Error?.Code);
        Assert.Null(reply.Result);
    }

    /// <summary>A blank reasoning content is not a reasoning reply.</summary>
    [Fact]
    public async Task WriteAsync_BlankReasoningContent_IsAcceptedAsync()
    {
        // Arrange
        using FakeModelServer server = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        server.Script(ModelStep.Reply("The hall opens.", reasoning: "  "));
        using HttpClient http = new();
        using WriterService service = WriterTestHost.CreateService(http, this._stateRoot, server.BaseUrl, new FakeTimeProvider());

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", AllowRecorded: false), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The hall opens.", reply.Result?.Text);
    }

    /// <summary>Each thinking marker, in any case, gives a reasoning error.</summary>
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
        using HttpClient http = new();
        using WriterService service = WriterTestHost.CreateService(http, this._stateRoot, server.BaseUrl, new FakeTimeProvider());

        // Act
        WriteEnvelope reply = await service.WriteAsync(WriteEnvelope.WriteOp, "key-1", new WritePayload("Hall opens", AllowRecorded: false), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(WriteErrorCode.Reasoning, reply.Error?.Code);
        Assert.Null(reply.Result);
    }
}
