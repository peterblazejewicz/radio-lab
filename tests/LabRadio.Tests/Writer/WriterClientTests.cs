// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Writer;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Writer;

/// <summary>Tests for the director's calls to the writer hosts: the requests, the one retry, the item budget and the log.</summary>
public sealed class WriterClientTests
{
    private const string ItemId = "item-1";
    private const string Title = "Hall opens";
    private const string Text = "The hall opens.";
    private const string Headline = "図書館が再開";
    private const string First = "The library reopens.";
    private const string Second = "A library reopens.";
    private static readonly WriterCallResult s_written = new("The hall opens.", null);
    private static readonly TranslationCallResult s_translated = new("The library reopens.", "A library reopens.", null);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        await rig.Client.WriteAsync(ItemId, Title, resumed: true, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, caller.Token);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>
    /// Two clients never have two calls open at one host: the second title goes out only when the first one has ended, its retry included.
    /// The item budget of the second title starts then: after a wait as long as a whole budget (20 s) it still has a call of 15 s, the retry
    /// delay of 1 s and a retry.
    /// </summary>
    /// <param name="translator">Whether both ask the translator; else both ask the writer host.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_TwoClientsAtOneHost_SecondWaitsForItsTurnAndHasItsWholeBudgetAsync(bool translator)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(values => values[WriterClientSettings.CallTimeoutKey] = "00:00:15", translator);
        FakeWriterServer host = translator ? rig.Translator : rig.Server;
        host.Script(WriterStep.Hang, WriterStep.Hang, WriterStep.Hang, WriterStep.Reply(Text));

        // Act
        Task<WriterCallResult> first = AskAsync("The first title");
        await host.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        Task<WriterCallResult> second = AskAsync("The second title");
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(15));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        await host.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(4));
        WriterCallResult cut = await first.ConfigureAwait(true);
        await Task.WhenAny(host.WaitForRequestsAsync(3, TestContext.Current.CancellationToken), second);
        rig.Time.Advance(TimeSpan.FromSeconds(15));
        await Task.WhenAny(rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken), second);
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        WriterCallResult written = await second.ConfigureAwait(true);

        // Assert
        Assert.Equal(new WriterCallResult(null, "TaskCanceledException"), cut);
        Assert.Equal(s_written, written);
        Assert.Equal(["The first title", "The first title", "The second title", "The second title"], host.Requests.Select(r => r.Title));

        async Task<WriterCallResult> AskAsync(string title)
        {
            if (!translator)
            {
                return await rig.Client.WriteAsync(ItemId, title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken).ConfigureAwait(false);
            }

            TranslationCallResult translated = await rig.Client.TranslateAsync(ItemId, title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken).ConfigureAwait(false);
            return new WriterCallResult(translated.First, translated.Failure);
        }
    }

    /// <summary>
    /// A caller that gives up its wait frees no turn that another call has, and a call that ends with an exception gives its turn back: the
    /// title after them goes out.
    /// </summary>
    [Fact]
    public async Task WriteAsync_CancelledWaitAndCancelledCall_GiveNextTitleItsTurnAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Hang, WriterStep.Reply(Text));
        using CancellationTokenSource firstCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using CancellationTokenSource secondCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<WriterCallResult> first = rig.Client.WriteAsync(ItemId, "The first title", resumed: false, TestSettings.NoBlock, firstCaller.Token);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        Task<WriterCallResult> second = rig.Client.WriteAsync(ItemId, "The second title", resumed: false, TestSettings.NoBlock, secondCaller.Token);
        Task<WriterCallResult> third = rig.Client.WriteAsync(ItemId, "The third title", resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await secondCaller.CancelAsync();
        Exception? cancelledWait = await Record.ExceptionAsync(() => second);
        await firstCaller.CancelAsync();
        Exception? cancelledCall = await Record.ExceptionAsync(() => first);
        WriterCallResult written = await third.ConfigureAwait(true);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledWait);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledCall);
        Assert.Equal(s_written, written);
        Assert.Equal(["The first title", "The third title"], rig.Server.Requests.Select(r => r.Title));
    }

    /// <summary>A call to the writer host does not wait for a call to the translator.</summary>
    [Fact]
    public async Task WriteAsync_TranslatorHoldsCall_DoesNotWaitAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Hang);
        rig.Server.Script(WriterStep.Reply(Text));
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<TranslationCallResult> translate = rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, caller.Token);
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        bool stillHeld = !translate.IsCompleted;
        await caller.CancelAsync();
        Exception? cancelled = await Record.ExceptionAsync(() => translate);

        // Assert
        Assert.Equal(s_written, result);
        Assert.True(stillHeld);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelled);
    }

    /// <summary>
    /// A headline holds one host at a time: while the writer host has the call for the first headline, the translator is asked for the
    /// second one, whose call to the writer host then waits.
    /// </summary>
    [Fact]
    public async Task TranslateAsync_WriterHostHoldsCall_AsksTranslatorForNextHeadlineAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Server.Script(WriterStep.Hang, WriterStep.Reply(Second));
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<TranslationCallResult> first = rig.Client.TranslateAsync(ItemId, "The first headline", resumed: false, TestSettings.NoBlock, caller.Token);
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        Task<TranslationCallResult> second = rig.Client.TranslateAsync(ItemId, "The second headline", resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await rig.Translator.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        bool stillHeld = !first.IsCompleted;
        await caller.CancelAsync();
        Exception? cancelled = await Record.ExceptionAsync(() => first);
        TranslationCallResult translated = await second.ConfigureAwait(true);

        // Assert
        Assert.True(stillHeld);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelled);
        Assert.Equal(Second, translated.Second);
        Assert.Equal(["The first headline", "The second headline"], rig.Translator.Requests.Select(r => r.Title));
        Assert.Equal(["The first headline", "The second headline"], rig.Server.Requests.Select(r => r.Title));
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
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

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
        Task<WriterCallResult> write = rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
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
        await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("Writer call attempt 1 for item item-1 failed (a2a_InternalError).", rig.Logs.Messages);
        Assert.All(rig.Logs.Messages, m => Assert.DoesNotContain(RemoteMessage, m, StringComparison.Ordinal));
    }

    /// <summary>A reply under the operation that was not asked for is refused after one call.</summary>
    [Fact]
    public async Task WriteAsync_ReplyWithOtherOp_IsRefusedAfterOneCallAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync();
        rig.Server.Script(WriterStep.Reply(Text) with { OtherOp = true }, WriterStep.Reply("Too late."));

        // Act
        WriterCallResult result = await rig.Client.WriteAsync(ItemId, Title, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new WriterCallResult(null, "invalid_reply"), result);
        Assert.Single(rig.Server.Requests);
    }

    /// <summary>
    /// A headline goes to the translator and then to the writer host, one request each with a key of its own of the operation, the SHA-256
    /// of the headline and 32 hexadecimal characters; a resumed run allows a recorded reply from both.
    /// </summary>
    /// <param name="resumed">Whether the run is resumed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TranslateAsync_TwoReplies_GivesBothTextsOfOneContractRequestEachAsync(bool resumed)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply(First));
        rig.Server.Script(WriterStep.Reply(Second));

        // Act
        TranslationCallResult result = await rig.Client.TranslateAsync(ItemId, Headline, resumed, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_translated, result);
        WriterRequest first = Assert.Single(rig.Translator.Requests);
        WriterRequest second = Assert.Single(rig.Server.Requests);
        Assert.All([first, second], request =>
        {
            Assert.Equal((Headline, resumed, "translate", "1"), (request.Title, request.AllowRecorded, request.MetadataOp, request.MetadataVersion));
            Assert.Matches("^translate:be86968e95a17af99e8f1da610f73737ae3b5357e5385a774dd57923f563a877:[0-9a-f]{32}\\z", request.IdempotencyKey);
        });
        Assert.NotEqual(first.IdempotencyKey, second.IdempotencyKey);
    }

    /// <summary>
    /// Each host has the limits of a written item, its own retry included, and the writer host is asked only after the answer of the
    /// translator: a hanging call of the translator (8 s), its retry after 1 s, then a typed error of the writer host and its retry after 1 s.
    /// </summary>
    [Fact]
    public async Task TranslateAsync_NoAnswerOfEachHostThenReply_RetriesEachOnceInTurnAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Hang, WriterStep.Reply(First));
        rig.Server.Script(WriterStep.TypedError(WriteErrorCode.ModelTimeout), WriterStep.Reply(Second));

        // Act
        Task<TranslationCallResult> translate = rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        int askedBeforeTheFirstAnswer = rig.Server.Requests.Count;
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        await rig.Server.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        TranslationCallResult result = await translate.ConfigureAwait(true);

        // Assert
        Assert.Equal(s_translated, result);
        Assert.Equal(0, askedBeforeTheFirstAnswer);
        Assert.Equal(TimeSpan.FromSeconds(10), rig.Elapsed);
        Assert.Equal([false, true], rig.Translator.Requests.Select(r => r.AllowRecorded));
        Assert.Equal([false, true], rig.Server.Requests.Select(r => r.AllowRecorded));
        Assert.Single(rig.Translator.Requests.Select(r => r.IdempotencyKey).Distinct());
        Assert.Single(rig.Server.Requests.Select(r => r.IdempotencyKey).Distinct());
    }

    /// <summary>A blank text of the translator is a text, about which the gate decides; the writer host is not asked.</summary>
    /// <param name="text">The text of the translator.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" \n")]
    public async Task TranslateAsync_BlankFirstText_AsksNoSecondHostAsync(string text)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply(text));

        // Act
        TranslationCallResult result = await rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new TranslationCallResult(text, string.Empty, null), result);
        Assert.Single(rig.Translator.Requests);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>A translator that is down gives no text after 8 + 1 + 8 s, and the writer host is not asked.</summary>
    [Fact]
    public async Task TranslateAsync_TranslatorDown_GivesFailureAndAsksNoSecondHostAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Hang, WriterStep.Hang);

        // Act
        Task<TranslationCallResult> translate = rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await rig.Translator.WaitForRequestsAsync(1, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        await rig.Translator.WaitForRequestsAsync(2, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(8));
        TranslationCallResult result = await translate.ConfigureAwait(true);

        // Assert
        Assert.Equal(new TranslationCallResult(null, null, "TaskCanceledException"), result);
        Assert.Equal(TimeSpan.FromSeconds(17), rig.Elapsed);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>A writer host with no answer to either call gives no text, also when the translator gave one.</summary>
    [Fact]
    public async Task TranslateAsync_WriterHostDown_GivesFailureAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply(First));
        rig.Server.Script(WriterStep.Abort, WriterStep.Abort);

        // Act
        Task<TranslationCallResult> translate = rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(1));
        TranslationCallResult result = await translate.ConfigureAwait(true);

        // Assert
        Assert.Equal(new TranslationCallResult(null, null, "HttpRequestException"), result);
        Assert.Equal(2, rig.Server.Requests.Count);
    }

    /// <summary>A host without the operation refuses it under the operation <c>write</c>: its code is the failure, with no retry.</summary>
    /// <param name="translator">Whether the translator is the host without it; else the writer host.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TranslateAsync_HostWithoutTheOp_GivesUnsupportedOpAsync(bool translator)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        (translator ? rig.Translator : rig.Server).Ops = [WriteEnvelope.WriteOp];

        // Act
        TranslationCallResult result = await rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new TranslationCallResult(null, null, "unsupported_op"), result);
        Assert.Equal(TimeSpan.Zero, rig.Elapsed);
        Assert.Contains("Writer call attempt 1 for item item-1 failed (unsupported_op).", rig.Logs.Messages);
    }

    /// <summary>Any other reply under the operation <c>write</c>, a text or another typed error, is refused.</summary>
    /// <param name="error">Whether the reply is a typed error.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TranslateAsync_ReplyWithOtherOp_IsRefusedAsync(bool error)
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script((error ? WriterStep.TypedError(WriteErrorCode.ModelError) : WriterStep.Reply(First)) with { OtherOp = true });

        // Act
        TranslationCallResult result = await rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new TranslationCallResult(null, null, "invalid_reply"), result);
        Assert.Empty(rig.Server.Requests);
    }

    /// <summary>Two texts of one model file give no text, because the two do not check each other.</summary>
    [Fact]
    public async Task TranslateAsync_OneModelFileInBothReplies_GivesFailureAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.ReplyModelFile = FakeWriterServer.ModelFile;
        rig.Translator.Script(WriterStep.Reply(First));
        rig.Server.Script(WriterStep.Reply(Second));

        // Act
        TranslationCallResult result = await rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new TranslationCallResult(null, null, "same_model_file"), result);
    }

    /// <summary>The log names the model file of each text and holds no headline, no text and no control token.</summary>
    [Fact]
    public async Task TranslateAsync_TwoReplies_LogsModelFilesAndNoTextAsync()
    {
        // Arrange
        using WriterClientRig rig = await WriterClientRig.StartAsync(translator: true);
        rig.Translator.Script(WriterStep.Reply(First));
        rig.Server.Script(WriterStep.Reply(Second));

        // Act
        await rig.Client.TranslateAsync(ItemId, Headline, resumed: false, TestSettings.NoBlock, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [
                "Item item-1 written: prompt 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef, model file fake-translator.gguf, source model, recorded True.",
                "Item item-1 written: prompt 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef, model file fake-model.gguf, source model, recorded True.",
            ],
            rig.Logs.Messages.Where(m => m.Contains(FakeWriterServer.PromptSha256, StringComparison.Ordinal)));
        Assert.All(rig.Logs.Messages, m => Assert.All([Headline, First, Second, HostTestConfig.ControlToken], secret => Assert.DoesNotContain(secret, m, StringComparison.Ordinal)));
    }
}
