// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for <c>RunningOrderExecutor</c>.</summary>
public sealed class RunningOrderExecutorTests
{
    private const string RunningOrdersFolder = "running-orders";
    private const string RunningOrderExecutorId = "running-order";
    private const string RunningOrderFile = "2026-12-15.json";
    private const string IdentText = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOffText = "This is Lab Radio. That is the end of today's programme.";
    private static readonly string s_keyA = new('a', 64);
    private static readonly string s_keyB = new('b', 64);
    private static readonly string s_keyC = new('c', 64);
    private static readonly string s_keyD = new('d', 64);

    private static SegmentResult Ready { get; } = new(
        SegmentKind.News,
        SegmentStatus.Ready,
        null,
        [
            new SegmentEntry(EntryKind.DateLine, s_keyA, 2, "Here is the news.", null, []),
            new SegmentEntry(EntryKind.Attribution, s_keyB, 1, "From The Mainichi.", null, []),
            new SegmentEntry(EntryKind.NewsItem, s_keyC, 7, "The hall opens.", "The Mainichi", ["https://feed.example/a"]),
            new SegmentEntry(EntryKind.NewsItem, s_keyD, 6, "The dock opens.", "The Mainichi", ["https://feed.example/b"]),
        ]);

    /// <summary>A ready segment gives the ident, the news units and the sign-off, written atomically, and both texts into the phrase index.</summary>
    [Fact]
    public async Task HandleAsync_ReadySegment_WritesTheRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values["LabRadio:Playback:Gain:Speech"] = "-3");

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
        Assert.NotNull(order);
        Assert.Equal(ProgrammeRig.Window().StartAt, order.StartAt);
        Assert.Equal(ProgrammeRig.Window().HardOutAt, order.HardOutAt);
        Assert.Equal([0, 1, 2, 3, 4, 5], order.Entries.Select(e => e.Index));
        Assert.Equal([0, 1, 1, 1, 2, 3], order.Entries.Select(e => e.Unit));
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0.5, 0.5, 0.5, 0.5, 0.5, 0], order.Entries.Select(e => e.GapAfter));
        Assert.All(order.Entries, e => Assert.Equal(-3, e.GainDb));
        Assert.Equal(IdentText, order.Entries[0].DisplayText);
        Assert.Equal(SignOffText, order.Entries[5].DisplayText);
        Assert.Equal([null, null, null, "The Mainichi", "The Mainichi", null], order.Entries.Select(e => e.Credit));
        Assert.Equal(["https://feed.example/b"], order.Entries[4].RefIds);
        Assert.Equal([IdentText, SignOffText], rig.Speech.Calls.Select(c => c.Text));
        Assert.Empty(Directory.GetFiles(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder), "*.tmp"));
        PhraseIndex phrases = rig.Services.GetRequiredService<PhraseIndex>();
        PhraseEntry? ident = await phrases.LookupAsync(IdentText, TestContext.Current.CancellationToken);
        PhraseEntry? signOff = await phrases.LookupAsync(SignOffText, TestContext.Current.CancellationToken);
        Assert.Equal(new PhraseEntry(order.Entries[0].AudioKey, 0.5), ident);
        Assert.Equal(new PhraseEntry(order.Entries[5].AudioKey, 0.5), signOff);
    }

    /// <summary>With the speech host down, the ident and the sign-off come from the phrase index.</summary>
    [Fact]
    public async Task HandleAsync_SpeechDown_TakesIdentAndSignOffFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        await SeedPhraseAsync(rig, SignOffText, s_keyB, 4);

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((s_keyA, 3.0), (order.Entries[0].AudioKey, order.Entries[0].Seconds));
        Assert.Equal((s_keyB, 4.0), (order.Entries[^1].AudioKey, order.Entries[^1].Seconds));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>
    /// With the speech host down, an ident phrase-index entry above the segment limit of 60 s (stored before the limit was lowered)
    /// or of 0 s (a damaged entry) counts as absent: no running order and <c>ident_unavailable</c>.
    /// </summary>
    /// <param name="seconds">The stored length of the ident.</param>
    [Theory]
    [InlineData(60.001)]
    [InlineData(0)]
    public async Task HandleAsync_IdentPhraseOutsideSegmentLimit_SkipsIdentUnavailableAsync(double seconds)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, seconds);
        await SeedPhraseAsync(rig, SignOffText, s_keyB, 4);

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.IdentUnavailable), outcome);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>
    /// With the speech host down, a sign-off phrase-index entry above the segment limit of 60 s counts as absent: the running order
    /// is written without the sign-off.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SignOffPhraseAboveSegmentLimit_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        await SeedPhraseAsync(rig, SignOffText, s_keyB, 60.001);

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(5, order.Entries.Count);
        Assert.Equal(EntryKind.NewsItem, order.Entries[^1].Kind);
    }

    /// <summary>An ident neither rendered nor in the phrase index gives no running order and <c>ident_unavailable</c>.</summary>
    /// <param name="speechReady">Whether the speech host is ready; when it is, <c>speak</c> fails.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_NoIdent_SkipsIdentUnavailableAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.IdentUnavailable), outcome);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>A missing sign-off is left out; the running order is written and its last entry has no gap.</summary>
    [Fact]
    public async Task HandleAsync_NoSignOff_WritesTheRunningOrderWithoutItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(5, order.Entries.Count);
        Assert.Equal(EntryKind.NewsItem, order.Entries[^1].Kind);
        Assert.Equal(0, order.Entries[^1].GapAfter);
    }

    /// <summary>An ident reply above the segment limit of 60 s counts as not rendered: the phrase-index entry is used and stays as it was.</summary>
    [Fact]
    public async Task HandleAsync_IdentReplyAboveSegmentLimitWithPhrase_TakesIdentFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        rig.Speech.Script(SpeechStep.SuccessWithRawSeconds(60.001));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((s_keyA, 3.0), (order.Entries[0].AudioKey, order.Entries[0].Seconds));
        Assert.Equal(new PhraseEntry(s_keyA, 3), await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(IdentText, TestContext.Current.CancellationToken));
    }

    /// <summary>An ident reply above the segment limit of 60 s with no phrase-index entry gives <c>ident_unavailable</c> and no index entry.</summary>
    [Fact]
    public async Task HandleAsync_IdentReplyAboveSegmentLimitWithoutPhrase_SkipsIdentUnavailableAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.SuccessWithRawSeconds(60.001));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.IdentUnavailable), outcome);
        Assert.Null(await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(IdentText, TestContext.Current.CancellationToken));
    }

    /// <summary>A sign-off reply above the segment limit of 60 s is taken from the phrase index when it is there.</summary>
    [Fact]
    public async Task HandleAsync_SignOffReplyAboveSegmentLimitWithPhrase_TakesSignOffFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, SignOffText, s_keyB, 4);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.SuccessWithRawSeconds(60.001));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((EntryKind.SignOff, s_keyB, 4.0), (order.Entries[^1].Kind, order.Entries[^1].AudioKey, order.Entries[^1].Seconds));
    }

    /// <summary>A sign-off reply above the segment limit of 60 s with no phrase-index entry is left out.</summary>
    [Fact]
    public async Task HandleAsync_SignOffReplyAboveSegmentLimitWithoutPhrase_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.SuccessWithRawSeconds(60.001));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(5, order.Entries.Count);
        Assert.Equal(EntryKind.NewsItem, order.Entries[^1].Kind);
        Assert.Null(await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(SignOffText, TestContext.Current.CancellationToken));
    }

    /// <summary>An exception gives <c>running_order_failed</c>.</summary>
    [Fact]
    public async Task HandleAsync_WriteFails_SkipsRunningOrderFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile));

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.RunningOrderFailed), outcome);
    }

    /// <summary>
    /// A <c>Programme:RunningOrderBudget</c> overrun gives <c>running_order_failed</c>. Each call budget is shorter
    /// than the running-order budget, so the overrun comes from two stalled download attempts of the ident in a row.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BudgetOverrun_SkipsRunningOrderFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values["LabRadio:Programme:RunningOrderBudget"] = "00:00:10";
            values["LabRadio:Speech:CallBudget"] = "00:00:08";
            values["LabRadio:Speech:DownloadTimeout"] = "00:00:07";
        });
        rig.Speech.ScriptAudio(AudioBehaviour.Stall, AudioBehaviour.Stall);

        // Act
        Task<ProgrammeOutcome> run = rig.Create<RunningOrderExecutor>(RunningOrderExecutorId)
            .HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken)
            .AsTask();
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(7));
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        ProgrammeOutcome outcome = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.RunningOrderFailed), outcome);
    }

    /// <summary>Omitted news gives no running order and <c>news_omitted</c>, also with a missing ident.</summary>
    /// <param name="speechReady">Whether the speech host is ready; when it is not, no ident exists.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_NewsOmitted_SkipsNewsOmittedAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentResult omitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(omitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.NewsOmitted), outcome);
        Assert.Empty(rig.Speech.Calls);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>A failed read of the programme window gives <c>running_order_failed</c> with an empty programme id.</summary>
    /// <param name="cancelled">Whether the exception is a cancellation, with the run token not cancelled.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_StateReadFails_SkipsRunningOrderFailedAsync(bool cancelled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window())
        {
            ReadFailure = cancelled ? new OperationCanceledException() : new InvalidOperationException("state store failed"),
        };

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped(string.Empty, AsRunReason.RunningOrderFailed), outcome);
        Assert.Empty(rig.Speech.Calls);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)) && Directory.GetFiles(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)).Length > 0);
    }

    /// <summary>A missing programme window gives <c>running_order_failed</c> with an empty programme id.</summary>
    [Fact]
    public async Task HandleAsync_NoWindowInState_SkipsRunningOrderFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.Create<RunningOrderExecutor>(RunningOrderExecutorId).HandleAsync(Ready, new FakeWorkflowContext(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped(string.Empty, AsRunReason.RunningOrderFailed), outcome);
        Assert.Empty(rig.Speech.Calls);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)) && Directory.GetFiles(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)).Length > 0);
    }

    /// <summary>A cancelled run token propagates out of the executor while the running-order budget still runs; no running order is written.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledDuringIdentDownload_ThrowsAndWritesNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.ScriptAudio(AudioBehaviour.Stall);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<ProgrammeOutcome> run = rig.Create<RunningOrderExecutor>(RunningOrderExecutorId)
            .HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token)
            .AsTask();
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);

        // Act
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    private static async Task SeedPhraseAsync(ProgrammeRig rig, string text, string id, double seconds)
    {
        string audio = Path.Combine(rig.Host.StateRoot, "audio");
        Directory.CreateDirectory(audio);
        await File.WriteAllBytesAsync(Path.Combine(audio, id + ".wav"), FakeSpeechServer.BuildWav(12000), TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Services.GetRequiredService<PhraseIndex>().UpdateAsync(text, id, seconds, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
