// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the director's calls to the writer host: the request, the one retry, the item budget and the log.</summary>
public sealed class WriterClientTests
{
    private const string ItemId = "item-1";
    private const string Title = "Hall opens";
    private const string Text = "The hall opens.";
    private static readonly WriterCallResult s_written = new("The hall opens.", null);

    /// <summary>
    /// A call sends the title once, behind the control token, with the operation and the version as metadata, no permission for a
    /// recorded reply and a key of the operation, the SHA-256 of the title and 32 hexadecimal characters.
    /// </summary>
    [Fact]
    public async Task WriteAsync_Reply_GivesTextOfOneContractRequestAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Reply(Text));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_written, result);
        WriterRequest request = Assert.Single(rig.Server.Requests);
        Assert.Equal((Title, false, "write", "1"), (request.Title, request.AllowRecorded, request.MetadataOp, request.MetadataVersion));
        Assert.Matches("^write:0ed8292d9d18ffdbda105ef65bf526294a0c02b28813bbcff6587924aa6bef39:[0-9a-f]{32}\\z", request.IdempotencyKey);
    }

    /// <summary>An empty text of the model is a text: the gate decides about it, not the client.</summary>
    [Fact]
    public async Task WriteAsync_EmptyText_GivesEmptyTextAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Reply(string.Empty));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(string.Empty, null), result);
    }

    /// <summary>Two calls for one title have different keys.</summary>
    [Fact]
    public async Task WriteAsync_SameTitleTwice_SendsDifferentKeysAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();

        // Act
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, rig.Server.Requests.Select(r => r.IdempotencyKey).Distinct().Count());
    }

    /// <summary>In a resumed run the first call already allows a recorded reply.</summary>
    [Fact]
    public async Task WriteAsync_ResumedRun_AllowsRecordedReplyAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();

        // Act
        await rig.Client.WriteAsync(ItemId, Title, resumed: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(Assert.Single(rig.Server.Requests).AllowRecorded);
    }

    /// <summary>
    /// After a broken connection, and after each typed error that says that the model server gave no answer, the call is sent once more
    /// after the retry delay (1 s), with the same key and with permission for a recorded reply.
    /// </summary>
    /// <param name="code">The typed error; null for a broken connection.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(WriteErrorCode.ModelUnreachable)]
    [InlineData(WriteErrorCode.ModelTimeout)]
    public async Task WriteAsync_NoAnswerThenReply_RetriesOnceWithSameKeyAsync(WriteErrorCode? code)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(code is { } typed ? WriterStep.TypedError(typed) : WriterStep.Abort, WriterStep.Reply(Text));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(s_written, result);
        Assert.Equal(TimeSpan.FromSeconds(1), rig.Elapsed);
        Assert.Equal([false, true], rig.Server.Requests.Select(r => r.AllowRecorded));
        Assert.Single(rig.Server.Requests.Select(r => r.IdempotencyKey).Distinct());
    }

    /// <summary>A connection that breaks inside the reply, after status 200 and the start of the envelope, is no answer: the call is sent once more.</summary>
    [Fact]
    public async Task WriteAsync_ReplyCutThenReply_RetriesOnceWithSameKeyAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Cut, WriterStep.Reply(Text));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(2, rig.Logs.Messages.Count(m => m.StartsWith("Received HTTP response headers", StringComparison.Ordinal)));
        Assert.Contains("Writer call attempt 1 for item item-1 failed (HttpRequestException).", rig.Logs.Messages);
        Assert.Equal(s_written, result);
        Assert.Equal(TimeSpan.FromSeconds(1), rig.Elapsed);
        Assert.Equal([false, true], rig.Server.Requests.Select(r => r.AllowRecorded));
        Assert.Single(rig.Server.Requests.Select(r => r.IdempotencyKey).Distinct());
    }

    /// <summary>A call with no answer ends at the call timeout (8 s) and is sent once more after the retry delay (1 s).</summary>
    [Fact]
    public async Task WriteAsync_HangingCallThenReply_RetriesAfterCallTimeoutAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Hang, WriterStep.Reply(Text));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(s_written, result);
        Assert.Equal(TimeSpan.FromSeconds(9), rig.Elapsed);
        Assert.Equal([false, true], rig.Server.Requests.Select(r => r.AllowRecorded));
        Assert.Single(rig.Server.Requests.Select(r => r.IdempotencyKey).Distinct());
    }

    /// <summary>A retry that fails too gives no text and no third call.</summary>
    [Fact]
    public async Task WriteAsync_TwoFailures_GivesNoTextAfterTwoCallsAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Abort, WriterStep.TypedError(WriteErrorCode.ModelTimeout), WriterStep.Reply("Too late."));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterCallResult(null, "model_timeout"), result);
        Assert.Equal(2, rig.Server.Requests.Count);
    }

    /// <summary>Every other typed error gives its code after one call.</summary>
    [Theory]
    [InlineData(WriteErrorCode.InvalidEnvelope, "invalid_envelope")]
    [InlineData(WriteErrorCode.UnsupportedOp, "unsupported_op")]
    [InlineData(WriteErrorCode.UnsupportedVersion, "unsupported_version")]
    [InlineData(WriteErrorCode.InvalidTitle, "invalid_title")]
    [InlineData(WriteErrorCode.ModelError, "model_error")]
    [InlineData(WriteErrorCode.Reasoning, "reasoning")]
    [InlineData(WriteErrorCode.ReplayMiss, "replay_miss")]
    public async Task WriteAsync_OtherTypedError_GivesCodeAfterOneCallAsync(WriteErrorCode code, string failure)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.TypedError(code), WriterStep.Reply("Too late."));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, failure), result);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>An error status, and a success status with a body that is no A2A reply, give a failure after one call.</summary>
    [Theory]
    [InlineData(500, "", "a2a_InternalError")]
    [InlineData(404, "", "a2a_TaskNotFound")]
    [InlineData(200, "not json", "invalid_reply")]
    [InlineData(200, "", "invalid_reply")]
    [InlineData(200, "{}", "invalid_reply")]
    public async Task WriteAsync_AnswerIsNoReply_GivesFailureAfterOneCallAsync(int status, string body, string failure)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Answer(status, body), WriterStep.Reply("Too late."));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, failure), result);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>A reply that echoes another key is refused after one call.</summary>
    [Fact]
    public async Task WriteAsync_ReplyWithOtherKey_IsRefusedAfterOneCallAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.OtherKey, WriterStep.Reply("Too late."));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, "invalid_reply"), result);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>A refused token gives a failure at once, with no wait for a retry, and no request passes the token check.</summary>
    [Fact]
    public async Task WriteAsync_WrongToken_GivesFailureWithNoRetryAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[HostSettings.ControlTokenKey] = "a-wrong-token-of-sufficient-length-0123456789");

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, "a2a_InternalError"), result);
        Assert.Empty(rig.Server.Requests);
        Assert.Equal(TimeSpan.Zero, rig.Elapsed);
    }

    /// <summary>A redirect is not followed: no request reaches the other address, and the call fails with no retry.</summary>
    [Fact]
    public async Task WriteAsync_Redirect_SendsNothingToOtherAddressAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        rig.Server.Script(WriterStep.Answer(307, location: new Uri(other.BaseUrl, "v1/chat/completions")));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, "a2a_InternalError"), result);
        Assert.Single(rig.Server.Requests);
        Assert.Empty(other.Requests);
    }

    /// <summary>The item budget (20 s) ends a retry that gets no answer before the call timeout of the retry does (15 s after 16 s).</summary>
    [Fact]
    public async Task WriteAsync_HangingRetry_EndsAtItemBudgetAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[WriterClientSettings.CallTimeoutKey] = "00:00:15");
        rig.Server.Script(WriterStep.Hang, WriterStep.Hang, WriterStep.Reply("Too late."));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(15));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        await rig.Server.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(4));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterCallResult(null, "TaskCanceledException"), result);
        Assert.Equal(2, rig.Server.Requests.Count);
        Assert.Contains("Writer call for item item-1 ended at LabRadio:Writer:ItemBudget.", rig.Logs.Messages);
    }

    /// <summary>The item budget ends in the retry delay: no second call is sent.</summary>
    [Fact]
    public async Task WriteAsync_BudgetEndsInRetryDelay_SendsNoSecondCallAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values =>
        {
            values[WriterClientSettings.CallTimeoutKey] = "00:00:19";
            values[WriterClientSettings.RetryDelayKey] = "00:00:05";
        });
        rig.Server.Script(WriterStep.Hang, WriterStep.Reply("Too late."));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(19));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        WriterCallResult result = await write.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterCallResult(null, "TaskCanceledException"), result);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>The caller's cancellation reaches the caller and is not retried.</summary>
    [Fact]
    public async Task WriteAsync_CallerCancels_ReachesCallerWithNoRetryAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Hang, WriterStep.Reply("Too late."));
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, caller.Token);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>
    /// A written item gives one log line with the prompt hash, the model file, the origin and whether the text is recorded; no line holds
    /// the title, the text or the control token.
    /// </summary>
    [Theory]
    [InlineData(WriteSource.Model, false, "source model, recorded False")]
    [InlineData(WriteSource.Corpus, true, "source corpus, recorded True")]
    public async Task WriteAsync_Reply_LogsOriginAndNoTextAsync(WriteSource source, bool recorded, string origin)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Reply(Text, source, recorded));

        // Act
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            "Item item-1 written: prompt 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef, model file fake-model.gguf, " + origin + ".",
            Assert.Single(rig.Logs.Messages, m => m.Contains(FakeWriterServer.PromptSha256, StringComparison.Ordinal)));
        Assert.All(rig.Logs.Messages, m => Assert.All([Title, Text, HostTestConfig.ControlToken], secret => Assert.DoesNotContain(secret, m, StringComparison.Ordinal)));
    }

    /// <summary>Each attempt logs the item and the key that both hosts share.</summary>
    [Fact]
    public async Task WriteAsync_Retry_LogsSameKeyForBothAttemptsAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Abort, WriterStep.Reply(Text));

        // Act
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        await write.ConfigureAwait(true);

        // Assert
        string key = rig.Server.Requests[0].IdempotencyKey!;
        Assert.Equal(
            ["Writer call attempt 1 for item item-1, key " + key + ".", "Writer call attempt 2 for item item-1, key " + key + "."],
            rig.Logs.Messages.Where(m => m.Contains(key, StringComparison.Ordinal)));
    }

    /// <summary>The error message that the other side sends, which the A2A client puts into its exception message, is in no log line.</summary>
    [Fact]
    public async Task WriteAsync_ErrorStatusWithMessage_LogsNoMessageAsync()
    {
        // Arrange
        const string RemoteMessage = "message-of-the-other-side";
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Answer(500, """{"error":{"code":500,"message":"message-of-the-other-side"}}"""));

        // Act
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("Writer call attempt 1 for item item-1 failed (a2a_InternalError).", rig.Logs.Messages);
        Assert.All(rig.Logs.Messages, m => Assert.DoesNotContain(RemoteMessage, m, StringComparison.Ordinal));
    }
}
