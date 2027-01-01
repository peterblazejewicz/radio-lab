// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>Tests for <c>RunningOrderExecutor</c>.</summary>
public sealed class RunningOrderExecutorTests
{
    private const string RunningOrdersFolder = "running-orders";
    private const string RunningOrderFile = "2026-12-15.json";
    private const string PairsExecutorId = "pairs";
    private const string IdentText = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOffText = "This is Lab Radio. That is the end of today's programme.";
    private static readonly string s_keyA = new('a', 64);
    private static readonly string s_keyB = new('b', 64);
    private static readonly string s_keyC = new('c', 64);
    private static readonly string s_keyD = new('d', 64);

    private static readonly string s_episodeKey = new('9', 64);

    private static SegmentResult PairsOmitted { get; } = new(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []);

    private static SegmentResult PodcastOmitted { get; } = new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []);

    private static SegmentResult NewsOmitted { get; } = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((s_keyA, 3.0), (order.Entries[0].AudioKey, order.Entries[0].Seconds));
        Assert.Equal((s_keyB, 4.0), (order.Entries[^1].AudioKey, order.Entries[^1].Seconds));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>
    /// With the speech host down, an ident phrase-index entry above the segment limit of 60 s (stored before the limit was lowered)
    /// or of 0 s (a damaged entry) counts as absent: the running order is written without the ident.
    /// </summary>
    /// <param name="seconds">The stored length of the ident.</param>
    [Theory]
    [InlineData(60.001)]
    [InlineData(0)]
    public async Task HandleAsync_IdentPhraseOutsideSegmentLimit_LeavesItOutAsync(double seconds)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, seconds);
        await SeedPhraseAsync(rig, SignOffText, s_keyB, 4);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = await OrderAsync(rig);
        Assert.Equal([EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(5, order.Entries.Count);
        Assert.Equal(EntryKind.NewsItem, order.Entries[^1].Kind);
    }

    /// <summary>
    /// An ident neither rendered nor in the phrase index is left out: the running order starts with the first news unit, whose number stays
    /// that of the unit after an ident.
    /// </summary>
    /// <param name="speechReady">Whether the speech host is ready; when it is, <c>speak</c> fails.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_NoIdent_WritesTheOrderWithoutItAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = await OrderAsync(rig);
        EntryKind[] news = [EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem];
        Assert.Equal(speechReady ? [.. news, EntryKind.SignOff] : news, order.Entries.Select(e => e.Kind));
        Assert.Equal(Enumerable.Range(0, order.Entries.Count), order.Entries.Select(e => e.Index));
        Assert.Equal([1, 1, 1, 2], order.Entries.Take(4).Select(e => e.Unit));
        Assert.Equal(0, order.Entries[^1].GapAfter);
    }

    /// <summary>A missing sign-off is left out; the running order is written and its last entry has no gap.</summary>
    [Fact]
    public async Task HandleAsync_NoSignOff_WritesTheRunningOrderWithoutItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

        // Assert
        Assert.Equal(ProgrammeStatus.Written, outcome.Status);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((s_keyA, 3.0), (order.Entries[0].AudioKey, order.Entries[0].Seconds));
        Assert.Equal(new PhraseEntry(s_keyA, 3), await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(IdentText, TestContext.Current.CancellationToken));
    }

    /// <summary>An ident reply above the segment limit of 60 s with no phrase-index entry is left out and gets no index entry.</summary>
    [Fact]
    public async Task HandleAsync_IdentReplyAboveSegmentLimitWithoutPhrase_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.SuccessWithRawSeconds(60.001));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.DoesNotContain((await OrderAsync(rig)).Entries, e => e.Kind == EntryKind.Ident);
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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window()));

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
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(7));
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        ProgrammeOutcome outcome = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.RunningOrderFailed), outcome);
    }

    /// <summary>Omitted news with omitted pairs gives no running order and <c>content_omitted</c>, also with a missing ident.</summary>
    /// <param name="speechReady">Whether the speech host is ready; when it is not, no ident exists.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_NewsAndPairsOmitted_SkipsContentOmittedAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentResult omitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(omitted, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, context);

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
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext());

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
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, cancellationToken: runToken.Token);
        await rig.Speech.WaitForStallAsync(TestContext.Current.CancellationToken);

        // Act
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>A failure that is not a cancellation, raised after the run token is cancelled, propagates; no outcome and no running order.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { ReadFailure = new IOException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, context, runToken.Token);

        // Assert
        await Assert.ThrowsAsync<IOException>(() => run);
        Assert.Empty(context.Outputs);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>A fault of a continuity render that arrives after the run token is cancelled propagates; the phrase index is not tried.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledThenRenderFails_ThrowsWithoutResultAsync()
    {
        // Arrange
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder =>
            builder.Services.AddHttpClient(SpeechClient.HttpClientName).AddHttpMessageHandler(() => new CancelThenThrowHandler(runToken, new IOException())));
        FakeWorkflowContext context = new(ProgrammeRig.Window());

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, context, runToken.Token);

        // Assert
        await Assert.ThrowsAsync<IOException>(() => run);
        Assert.Empty(context.Outputs);
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>
    /// News ready and 5 pairs ready: the ident, the news units, one pairs unit of the pairs link and the 10 pair entries in order, then
    /// the sign-off; the Tatoeba gain on each Japanese entry and the speech gain on every other; the pair pause after each Japanese
    /// entry, the entry gap after every other, 0 on the last; the ident, the pairs link and the sign-off are spoken after the 5 English
    /// sentences, one call at a time.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsAndPairsReady_WritesThePairsUnitAfterTheNewsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values["LabRadio:Playback:Gain:Speech"] = "-3");
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5)]);
        SegmentResult pairs = await rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(Ready, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, pairs, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        EntryKind[] pairKinds = [.. Enumerable.Repeat(new[] { EntryKind.PairJapanese, EntryKind.PairEnglish }, 5).SelectMany(k => k)];
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, .. pairKinds, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 1, 2, .. Enumerable.Repeat(3, 11), 4], order.Entries.Select(e => e.Unit));
        Assert.Equal([0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 3, 0.5, 3, 0.5, 3, 0.5, 3, 0.5, 3, 0.5, 0], order.Entries.Select(e => e.GapAfter));
        Assert.Equal(order.Entries.Select(e => e.Kind == EntryKind.PairJapanese ? -9.0 : -3.0), order.Entries.Select(e => e.GainDb));
        Assert.Equal(["9000002", "9000002", "9000004", "9000004", "9000001", "9000001", "9000005", "9000005", "9000003", "9000003"], order.Entries.Where(e => e.Unit == 3).SelectMany(e => e.RefIds));
        Assert.Equal(pairs.Entries.Select(e => (e.AudioKey, e.Seconds, e.DisplayText, e.Credit)), order.Entries.Where(e => e.Unit == 3).Skip(1).Select(e => (e.AudioKey, e.Seconds, e.DisplayText, e.Credit)));
        Assert.Equal(
            ["Placeholder sentence 9000002.", "Placeholder sentence 9000004.", "Placeholder sentence 9000001.", "Placeholder sentence 9000005.", "Placeholder sentence 9000003.", IdentText, "Now, five sentences in Japanese.", SignOffText],
            rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>No news, pairs ready or in fallback: the ident, the pairs unit (link, pairs) and the sign-off are written, with no skip reason.</summary>
    /// <param name="status">The status of the pairs result.</param>
    [Theory]
    [InlineData(SegmentStatus.Ready)]
    [InlineData(SegmentStatus.Fallback)]
    public async Task HandleAsync_NewsOmittedPairsNotOmitted_WritesIdentPairsAndSignOffAsync(SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentResult news = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, Pairs(status, 2), PodcastOmitted);

        // Assert
        Assert.Equal((ProgrammeStatus.Written, null), (outcome.Status, outcome.Reason));
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        EntryKind[] pairKinds = status == SegmentStatus.Ready
            ? [EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish]
            : [EntryKind.PairJapanese, EntryKind.PairJapanese];
        Assert.Equal([EntryKind.Ident, EntryKind.Link, .. pairKinds, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, .. pairKinds.Select(_ => 1), 2], order.Entries.Select(e => e.Unit));
    }

    /// <summary>Both omitted: news and pairs omitted give no running order and <c>content_omitted</c>, with no <c>speak</c>.</summary>
    [Fact]
    public async Task HandleAsync_BothOmitted_SkipsContentOmittedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentResult news = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>Both omitted with the ident missing: speech down and no ident in the phrase index still give <c>content_omitted</c>.</summary>
    [Fact]
    public async Task HandleAsync_BothOmittedIdentMissing_SkipsContentOmittedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentResult news = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.SpeechUnavailable, []);
        SegmentResult pairs = new(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.PoolUnavailable, []);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, pairs, PodcastOmitted, new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        Assert.Null(await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(IdentText, TestContext.Current.CancellationToken));
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
    }

    /// <summary>A fallback pairs unit: each Japanese entry has the Tatoeba gain and the entry gap; the last entry has no gap.</summary>
    [Fact]
    public async Task HandleAsync_PairsFallback_GivesJapaneseEntriesTheEntryGapAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        await rig.RunningOrderAsync(Ready, Pairs(SegmentStatus.Fallback, 3), PodcastOmitted);

        // Assert
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        RunningOrderEntry[] japanese = [.. order.Entries.Where(e => e.Kind == EntryKind.PairJapanese)];
        Assert.Equal(3, japanese.Length);
        Assert.All(japanese, e => Assert.Equal((-9.0, 0.5), (e.GainDb, e.GapAfter)));
        Assert.Equal((EntryKind.SignOff, 0.0), (order.Entries[^1].Kind, order.Entries[^1].GapAfter));
    }

    /// <summary>
    /// Each combination of news, pairs and podcast with at least one not omitted gives its units in order: the ident as unit 0, the
    /// news units, the pairs unit (link, pairs), the podcast unit (link, episode), the sign-off last; an omitted segment has no unit
    /// and no link.
    /// </summary>
    /// <param name="news">Whether the news is ready; else omitted.</param>
    /// <param name="pairs">Whether 2 pairs are ready; else omitted.</param>
    /// <param name="podcast">Whether the podcast is ready; else omitted.</param>
    /// <param name="kinds">The expected entry kinds.</param>
    /// <param name="units">The expected unit numbers.</param>
    [Theory]
    [Skill("build_running_order", typeof(RunningOrderExecutor))]
    [InlineData(true, true, true, new[] { EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 2, 3, 3, 3, 3, 3, 4, 4, 5 })]
    [InlineData(true, true, false, new[] { EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 2, 3, 3, 3, 3, 3, 4 })]
    [InlineData(true, false, true, new[] { EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 2, 3, 3, 4 })]
    [InlineData(false, true, true, new[] { EntryKind.Ident, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 1, 1, 2, 2, 3 })]
    [InlineData(true, false, false, new[] { EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 2, 3 })]
    [InlineData(false, true, false, new[] { EntryKind.Ident, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.SignOff }, new[] { 0, 1, 1, 1, 1, 1, 2 })]
    [InlineData(false, false, true, new[] { EntryKind.Ident, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff }, new[] { 0, 1, 1, 2 })]
    public async Task HandleAsync_SegmentCombination_WritesTheUnitsInOrderAsync(bool news, bool pairs, bool podcast, EntryKind[] kinds, int[] units)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(
            news ? Ready : NewsOmitted,
            pairs ? Pairs(SegmentStatus.Ready, 2) : PairsOmitted,
            podcast ? Podcast() : PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(kinds, order.Entries.Select(e => e.Kind));
        Assert.Equal(units, order.Entries.Select(e => e.Unit));
        Assert.Equal(Enumerable.Range(0, kinds.Length), order.Entries.Select(e => e.Index));
        string[] links = [.. pairs ? new[] { "Now, two sentences in Japanese." } : [], .. podcast ? new[] { "And now, Example Show, from Example Publisher." } : []];
        Assert.Equal(links, order.Entries.Where(e => e.Kind == EntryKind.Link).Select(e => e.DisplayText));
        Assert.Equal([IdentText, .. links, SignOffText], rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// The items from Japanese are one unit with the phrase before them, also when only one English item precedes; the units after them
    /// follow on, and the phrase is no attribution of a further item of the English part.
    /// </summary>
    /// <param name="english">The number of English items.</param>
    /// <param name="japanese">The number of items from Japanese.</param>
    /// <param name="units">The expected unit numbers.</param>
    [Theory]
    [InlineData(1, 1, new[] { 0, 1, 1, 1, 2, 2, 3, 3, 4 })]
    [InlineData(1, 3, new[] { 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 4 })]
    [InlineData(3, 2, new[] { 0, 1, 1, 1, 2, 3, 4, 4, 4, 5, 5, 6 })]
    public async Task HandleAsync_ItemsFromJapanese_AreOneUnitWithTheirPhraseAsync(int english, int japanese, int[] units)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentEntry phrase = new(EntryKind.Attribution, s_keyB, 4, "From Japanese headlines of The Mainichi, translated by a language model.", null, []);
        SegmentEntry item = Ready.Entries[2];
        SegmentResult news = Ready with { Entries = [.. Ready.Entries.Take(2), .. Enumerable.Repeat(item, english), phrase, .. Enumerable.Repeat(item, japanese)] };

        // Act
        await rig.RunningOrderAsync(news, PairsOmitted, Podcast());

        // Assert
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(units, order.Entries.Select(e => e.Unit));
        RunningOrderEntry[] unit = RunningOrderUnits.Of(order)[english + 1];
        Assert.Equal([EntryKind.Attribution, .. Enumerable.Repeat(EntryKind.NewsItem, japanese)], unit.Select(e => e.Kind));
        Assert.Equal(UnitKind.News, RunningOrderUnits.KindOf(unit));
    }

    /// <summary>
    /// News, pairs and podcast all omitted: nothing is yielded after the first two results; the third gives no running order and
    /// <c>content_omitted</c>, decided before any ident work, so no <c>speak</c> call is made.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsPairsAndPodcastOmitted_SkipsContentOmittedBeforeAnyIdentWorkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window());
        RunningOrderExecutor executor = rig.Create<RunningOrderExecutor>(ProgrammeWorkflow.RunningOrderId);
        await executor.HandleAsync(NewsOmitted, context, TestContext.Current.CancellationToken);
        await executor.HandleAsync(PairsOmitted, context, TestContext.Current.CancellationToken);
        int afterTwo = context.Outputs.Count;

        // Act
        await executor.HandleAsync(PodcastOmitted, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, afterTwo);
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), Assert.Single(context.Outputs));
        Assert.Empty(rig.Speech.Calls);
        Assert.False(Directory.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder)));
    }

    /// <summary>
    /// The episode entry carries the kind <c>episode</c>, the SHA-256 as audio key, the measured seconds, the podcast gain, the
    /// display text, the credit, the publisher link and the episode id; a link entry carries the kind <c>link</c>, the speech gain,
    /// the entry gap, no reference and no credit; each link is the first entry of its unit, and the podcast unit holds one link and
    /// one episode.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PodcastReady_WritesTheLinkAndEpisodeEntriesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values["LabRadio:Playback:Gain:Speech"] = "-3";
            values["LabRadio:Playback:Gain:Podcast"] = "-12";
            values["LabRadio:Programme:EntryGap"] = "00:00:01";
            DirectorTestHost.MakePodcastShowLasting(values);
        });

        // Act
        await rig.RunningOrderAsync(Ready, Pairs(SegmentStatus.Ready, 1), Podcast());

        // Assert
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        RunningOrderEntry episode = Assert.Single(order.Entries, e => e.Kind == EntryKind.Episode);
        Assert.Equal((9, 4, s_episodeKey, 659.5, 1.0, -12.0), (episode.Index, episode.Unit, episode.AudioKey, episode.Seconds, episode.GapAfter, episode.GainDb));
        Assert.Equal(("Example Show: Placeholder episode 1", "Example credit line", "https://publisher.example/show"), (episode.DisplayText, episode.Credit, episode.PublisherLink));
        Assert.Equal(["https://podcast.example/episodes/1"], episode.RefIds);
        RunningOrderEntry[] links = [.. order.Entries.Where(e => e.Kind == EntryKind.Link)];
        Assert.Equal([5, 8], links.Select(e => e.Index));
        Assert.Equal([3, 4], links.Select(e => e.Unit));
        Assert.All(links, e => Assert.Equal((-3.0, 1.0, null, null, 0), (e.GainDb, e.GapAfter, e.Credit, e.PublisherLink, e.RefIds.Count)));
        Assert.All(links, e => Assert.Equal(e.Index, order.Entries.First(o => o.Unit == e.Unit).Index));
        Assert.Equal([EntryKind.Link, EntryKind.Episode], order.Entries.Where(e => e.Unit == 4).Select(e => e.Kind));
    }

    /// <summary>A ready podcast with no ident (speech down, not in the phrase index) gives a running order of the episode alone.</summary>
    [Fact]
    public async Task HandleAsync_PodcastReadyWithoutIdent_WritesTheEpisodeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, Podcast(), new FakeWorkflowContext(ProgrammeRig.Window(speechReady: false)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(EntryKind.Episode, Assert.Single((await OrderAsync(rig)).Entries).Kind);
    }

    /// <summary>A pairs link whose reply cannot be read is left out: the pairs unit starts with its first pair.</summary>
    [Fact]
    public async Task HandleAsync_PairsLinkSpeakThrows_WritesThePairsUnitWithoutTheLinkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.NotJson);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, Pairs(SegmentStatus.Ready, 2), PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal([EntryKind.Ident, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 1, 1, 2], order.Entries.Select(e => e.Unit));
    }

    /// <summary>A podcast link whose reply cannot be read is left out: the podcast unit holds the episode only.</summary>
    [Fact]
    public async Task HandleAsync_PodcastLinkSpeakThrows_WritesThePodcastUnitWithoutTheLinkAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.NotJson);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, Podcast());

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal([EntryKind.Ident, EntryKind.Episode, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 2], order.Entries.Select(e => e.Unit));
    }

    /// <summary>An ident whose reply cannot be read is taken from the phrase index.</summary>
    [Fact]
    public async Task HandleAsync_IdentSpeakThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        rig.Speech.Script(SpeechStep.NotJson);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((EntryKind.Ident, s_keyA, 3.0), (order.Entries[0].Kind, order.Entries[0].AudioKey, order.Entries[0].Seconds));
    }

    /// <summary>An ident whose reply cannot be read and that is not in the phrase index is left out.</summary>
    [Fact]
    public async Task HandleAsync_IdentSpeakThrowsWithoutPhrase_LeavesItOutAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.NotJson);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(
            [EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.SignOff],
            (await OrderAsync(rig)).Entries.Select(e => e.Kind));
    }

    /// <summary>A sign-off whose reply cannot be read and that is not in the phrase index is left out.</summary>
    [Fact]
    public async Task HandleAsync_SignOffSpeakThrows_WritesTheRunningOrderWithoutItAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.Script(SpeechStep.Success, SpeechStep.NotJson);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem], order.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// A local copy of the rendered ident that the director cannot open makes the download throw; the ident is then taken from the
    /// phrase index.
    /// </summary>
    [Fact]
    public async Task HandleAsync_IdentDownloadThrowsWithPhrase_TakesIdentFromThePhraseIndexAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);
        string rendered = Path.Combine(rig.Host.StateRoot, "audio", rig.Speech.Seed(IdentText) + ".wav");
        using FileStream locked = new(rendered, FileMode.Create, FileAccess.Write, FileShare.None);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal((EntryKind.Ident, s_keyA, 3.0), (order.Entries[0].Kind, order.Entries[0].AudioKey, order.Entries[0].Seconds));
    }

    /// <summary>A phrase index that cannot be written after a good render keeps the rendered ident and sign-off in the running order.</summary>
    [Fact]
    public async Task HandleAsync_PhraseIndexUpdateFails_KeepsTheRenderedEntriesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, "phrases", "index.json"));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.Equal((rig.Speech.Seed(IdentText), 0.5), (order.Entries[0].AudioKey, order.Entries[0].Seconds));
        Assert.Equal((rig.Speech.Seed(SignOffText), 0.5), (order.Entries[^1].AudioKey, order.Entries[^1].Seconds));
    }

    /// <summary>The literal segment file of the state-root contract round-trips byte for byte through the store.</summary>
    [Fact]
    public async Task SegmentSummaryStore_LiteralFile_RoundTripsAsync()
    {
        // Arrange
        const string Literal = """{"programme_id":"2026-12-23","segments":[{"kind":"news","status":"fallback","reason":"no_items","bulletin_built_at":"2026-12-22T06:41:09+00:00"},{"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"podcast","status":"omitted","reason":"episode_too_long","bulletin_built_at":null}]}""";
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        string path = Path.Combine(rig.Host.StateRoot, "programmes", "2026-12-23.segments.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, Literal, TestContext.Current.CancellationToken);
        SegmentSummaryStore store = rig.Services.GetRequiredService<SegmentSummaryStore>();

        // Act
        SegmentSummary? summary = await store.ReadAsync("2026-12-23", TestContext.Current.CancellationToken);
        await store.WriteAsync(summary!, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(summary);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 6, 41, 9, TimeSpan.Zero), summary.Segments[0].BulletinBuiltAt);
        Assert.Equal(Literal, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    /// <summary>A programme with no segment file reads as null.</summary>
    [Fact]
    public async Task SegmentSummaryStore_MissingFile_ReadsNullAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SegmentSummaryStore store = rig.Services.GetRequiredService<SegmentSummaryStore>();

        // Act
        SegmentSummary? summary = await store.ReadAsync("2026-12-15", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(summary);
    }

    /// <summary>
    /// A build writes the segment file of the programme: the news fallback with the build time of the last good bulletin, the pairs
    /// ready, the omitted podcast with its reason; the running order beside it has no segment field.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NewsFallback_WritesSegmentFileWithBulletinBuildTimeAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        SegmentResult news = Ready with { Status = SegmentStatus.Fallback, Reason = SegmentReason.NoItems };
        SegmentResult podcast = new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong, []);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, Pairs(SegmentStatus.Ready, 1), podcast);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(
            """{"programme_id":"2026-12-15","segments":[{"kind":"news","status":"fallback","reason":"no_items","bulletin_built_at":"2026-12-15T05:45:00+00:00"},{"kind":"pairs","status":"ready","reason":null,"bulletin_built_at":null},{"kind":"podcast","status":"omitted","reason":"episode_too_long","bulletin_built_at":null}]}""",
            await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, "programmes", "2026-12-15.segments.json"), TestContext.Current.CancellationToken));
        Assert.DoesNotContain("segments", await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    /// <summary>The segment file is written before the running order: when the running-order write fails, the segment file exists.</summary>
    [Fact]
    public async Task HandleAsync_RunningOrderWriteFails_SegmentFileIsAlreadyWrittenAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.NotEqual(ProgrammeStatus.Written, outcome.Status);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, "programmes", "2026-12-15.segments.json")));
    }

    /// <summary>A build in which every segment is omitted writes the segment file and no running order.</summary>
    [Fact]
    public async Task HandleAsync_AllOmitted_WritesSegmentFileAndNoRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        Assert.Equal(
            """{"programme_id":"2026-12-15","segments":[{"kind":"news","status":"omitted","reason":"no_items","bulletin_built_at":null},{"kind":"pairs","status":"omitted","reason":"no_candidates","bulletin_built_at":null},{"kind":"podcast","status":"omitted","reason":"no_episode","bulletin_built_at":null}]}""",
            await File.ReadAllTextAsync(Path.Combine(rig.Host.StateRoot, "programmes", "2026-12-15.segments.json"), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
    }

    /// <summary>
    /// A news fallback whose last good bulletin cannot be read still writes the running order, logs one error line and removes the
    /// segment file that an earlier build of the programme left.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BulletinUnreadableForSummary_WritesTheRunningOrderAndRemovesTheSegmentFileAsync()
    {
        // Arrange
        ErrorLineLogger errors = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder => builder.Services.AddSingleton<ILogger<RunningOrderExecutor>>(errors));
        StateRootPaths paths = new(rig.Host.StateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.LastGoodBulletin)!);
        await File.WriteAllTextAsync(paths.LastGoodBulletin, "{", TestContext.Current.CancellationToken);
        string segments = paths.Segments("2026-12-15");
        Directory.CreateDirectory(Path.GetDirectoryName(segments)!);
        await File.WriteAllTextAsync(segments, """{"programme_id":"2026-12-15","segments":[]}""", TestContext.Current.CancellationToken);
        SegmentResult news = Ready with { Status = SegmentStatus.Fallback, Reason = SegmentReason.NoItems };

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
        Assert.Equal("Segment summary not written (JsonException).", Assert.Single(errors.Lines));
        Assert.False(File.Exists(segments));
    }

    /// <summary>A segment file that cannot be written still writes the running order and logs one error line.</summary>
    [Fact]
    public async Task HandleAsync_SummaryWriteFails_WritesTheRunningOrderAsync()
    {
        // Arrange
        ErrorLineLogger errors = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder => builder.Services.AddSingleton<ILogger<RunningOrderExecutor>>(errors));
        Directory.CreateDirectory(new StateRootPaths(rig.Host.StateRoot).Segments("2026-12-15"));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile)));
        string line = Assert.Single(errors.Lines);
        Assert.StartsWith("Segment summary not written (", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Several episodes follow the news and the pairs, each as a unit of its own with its own link before it, in the order of the podcast
    /// result. Each episode takes the credit, the publisher link and the gain of its own show and keeps its own replay mark; one of a show
    /// that is not configured has no link and keeps its credit.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SeveralEpisodes_WritesOneUnitForEachWithItsOwnShowAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values["LabRadio:Playback:Gain:Podcast"] = "-12";
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null, Gain = -2 });
            DirectorTestHost.AddShow(values, 4, DirectorTestHost.Show("show-b") with { Kind = ShowKind.Lasting, MaxItemAge = null, Gain = -5 });
        });
        SegmentResult podcast = new(SegmentKind.Podcast, SegmentStatus.Ready, null, [EpisodeOf("show-b", 1), EpisodeOf("show-x", 2), EpisodeOf("show-a", 3, replay: true), EpisodeOf("show-b", 4)]);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, Pairs(SegmentStatus.Ready, 2), podcast);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(
            [EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode, EntryKind.Episode, EntryKind.Link, EntryKind.Episode, EntryKind.Link, EntryKind.Episode, EntryKind.SignOff],
            order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 1, 1, 2, 3, 3, 3, 3, 3, 4, 4, 5, 6, 6, 7, 7, 8], order.Entries.Select(e => e.Unit));
        const string LinkA = "And now, Title of show-a, from Publisher of show-a.";
        const string LinkB = "And now, Title of show-b, from Publisher of show-b.";
        Assert.Equal(["Now, two sentences in Japanese.", LinkB, LinkA, LinkB], order.Entries.Where(e => e.Kind == EntryKind.Link).Select(e => e.DisplayText));
        Assert.Equal([IdentText, "Now, two sentences in Japanese.", LinkB, LinkA, LinkB, SignOffText], rig.Speech.Calls.Select(c => c.Text));
        RunningOrderEntry[] episodes = [.. order.Entries.Where(e => e.Kind == EntryKind.Episode)];
        Assert.Equal(["Placeholder episode 1", "Placeholder episode 2", "Placeholder episode 3", "Placeholder episode 4"], episodes.Select(e => e.DisplayText));
        Assert.Equal(["Credit line of show-b", "Example credit line", "Credit line of show-a", "Credit line of show-b"], episodes.Select(e => e.Credit));
        Assert.Equal(
            ["https://publisher.show-b.example/show", "https://publisher.example/show", "https://publisher.show-a.example/show", "https://publisher.show-b.example/show"],
            episodes.Select(e => e.PublisherLink));
        Assert.Equal([-17.0, -12.0, -14.0, -17.0], episodes.Select(e => e.GainDb));
        Assert.Equal(["show-b", "show-x", "show-a", "show-b"], episodes.Select(e => e.FeedId));
        Assert.Equal([false, false, true, false], episodes.Select(e => e.Replay));
        Assert.All(order.Entries.Where(e => e.Kind != EntryKind.Episode), e => Assert.False(e.Replay));
    }

    /// <summary>
    /// An episode of a dated show is in the place of the news: its unit, with its link and the gain of its show, comes before the pairs,
    /// also when the podcast result names it after another episode, which stays behind the pairs.
    /// </summary>
    /// <param name="isFirst">Whether the podcast result names the episode of the dated show first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_EpisodeOfADatedShow_ComesBeforeThePairsAsync(bool isFirst)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values["LabRadio:Playback:Gain:Podcast"] = "-12";
            values[FeedListSettings.Key(2, FeedListSettings.GainField)] = "-3";
            DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null, Gain = -2 });
        });
        SegmentEntry[] episodes = [EpisodeOf("radio-podcast-en", 1), EpisodeOf("show-a", 2)];

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(
            NewsOmitted,
            Pairs(SegmentStatus.Ready, 1),
            new SegmentResult(SegmentKind.Podcast, SegmentStatus.Ready, null, isFirst ? episodes : [.. episodes.Reverse()]));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        Assert.Equal(
            [
                (0, EntryKind.Ident, null),
                (1, EntryKind.Link, null),
                (1, EntryKind.Episode, "radio-podcast-en"),
                (2, EntryKind.Link, null),
                (2, EntryKind.PairJapanese, null),
                (2, EntryKind.PairEnglish, null),
                (3, EntryKind.Link, null),
                (3, EntryKind.Episode, "show-a"),
                (4, EntryKind.SignOff, null),
            ],
            order.Entries.Select(e => (e.Unit, e.Kind, e.FeedId)));
        Assert.Equal(
            ["And now, Example Show, from Example Publisher.", "Now, one sentence in Japanese.", "And now, Title of show-a, from Publisher of show-a."],
            order.Entries.Where(e => e.Kind == EntryKind.Link).Select(e => e.DisplayText));
        Assert.Equal([-15.0, -14.0], order.Entries.Where(e => e.Kind == EntryKind.Episode).Select(e => e.GainDb));
    }

    /// <summary>
    /// The sign-off ends the last block of the day only: any other block ends with its last unit and renders no sign-off. A part that the
    /// block does not have has no unit and no link, and the order is written.
    /// </summary>
    /// <param name="last">Whether the block is the last one of its day.</param>
    /// <param name="planned">Whether the block has news and pairs.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task HandleAsync_Block_SignsOffOnlyWhenItIsTheLastAsync(bool last, bool planned)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        PrepareProgramme window = ProgrammeRig.Window();
        FakeWorkflowContext context = new(window with { Block = window.Block with { Last = last, News = planned, Pairs = planned } });

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(
            planned ? Ready : NewsOmitted with { Reason = SegmentReason.NotPlanned },
            planned ? Pairs(SegmentStatus.Ready, 1) : PairsOmitted with { Reason = SegmentReason.NotPlanned },
            Podcast(),
            context);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        EntryKind[] body = planned
            ? [EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.Link, EntryKind.Episode]
            : [EntryKind.Ident, EntryKind.Link, EntryKind.Episode];
        Assert.Equal(last ? [.. body, EntryKind.SignOff] : body, order.Entries.Select(e => e.Kind));
        Assert.Equal(0, order.Entries[^1].GapAfter);
        Assert.Equal(last, rig.Speech.Calls.Any(c => c.Text == SignOffText));
    }

    /// <summary>Once the running order is written, the block holds what its entries name; what it chose beyond that is free.</summary>
    [Fact]
    public async Task HandleAsync_Written_TheEntriesTakeThePlaceOfTheClaimsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await ClaimAsync(rig);
        SegmentResult podcast = new(SegmentKind.Podcast, SegmentStatus.Ready, null, [EpisodeOf("show-a", 1), EpisodeOf("show-b", 2)]);

        // Act
        await rig.RunningOrderAsync(Ready, Pairs(SegmentStatus.Ready, 2), podcast);

        // Assert
        HeldChoices held = await HeldByOthersAsync(rig);
        Assert.Equal(["https://feed.example/a", "https://feed.example/b"], held.Items.Order(StringComparer.Ordinal));
        Assert.Equal(["9000001", "9000002"], held.Pairs.Order(StringComparer.Ordinal));
        Assert.Equal(
            [new ChosenEpisode("show-a", "https://podcast.example/episodes/1"), new ChosenEpisode("show-b", "https://podcast.example/episodes/2")],
            held.Episodes.Select(e => e.Episode));
    }

    /// <summary>A running order that cannot be written leaves the claims of the block as they were.</summary>
    [Fact]
    public async Task HandleAsync_WriteFails_KeepsTheClaimsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await ClaimAsync(rig);
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, RunningOrdersFolder, RunningOrderFile));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted);

        // Assert
        Assert.Equal(ProgrammeStatus.Skipped, outcome.Status);
        Assert.Equal(["claimed-item"], (await HeldByOthersAsync(rig)).Items);
    }

    /// <summary>
    /// A free pair follows the planned units when it fits by its play limit after their real length. The ident and the news take 19.7 s: the
    /// lead-in of 0.7 s, 16.5 s of audio and a gap of 0.5 s after each of the 5 entries. The pair with its link needs 21.7 s: 2 s of audio,
    /// 5 s of margin for each of 3 entries, 4 s of gaps, and the lead-in after the pause. One millisecond less leaves it out. Its entries are
    /// one unit with the mark of fill, and no gap follows the last entry of the order.
    /// </summary>
    /// <param name="milliseconds">The length of the block.</param>
    /// <param name="fits">Whether the pair fits.</param>
    [Theory]
    [InlineData(19700 + 21700, true)]
    [InlineData(19700 + 21699, false)]
    public async Task HandleAsync_FreePair_FollowsThePlannedUnitsWhenItFitsAsync(int milliseconds, bool fits)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromMilliseconds(milliseconds)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = await OrderAsync(rig);
        EntryKind[] planned = [EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem];
        Assert.Equal(fits ? [.. planned, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish] : planned, order.Entries.Select(e => e.Kind));
        Assert.Equal(Enumerable.Range(0, order.Entries.Count), order.Entries.Select(e => e.Index));
        Assert.Equal(fits ? [0, 1, 1, 1, 2, 3, 3, 3] : [0, 1, 1, 1, 2], order.Entries.Select(e => e.Unit));
        Assert.Equal(fits ? [0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 3, 0] : [0.5, 0.5, 0.5, 0.5, 0], order.Entries.Select(e => e.GapAfter));
        Assert.All(order.Entries, e => Assert.Equal(e.Index >= planned.Length, e.Fill));
        Assert.Equal(fits ? ["Now, one sentence in Japanese.", "ア", "Placeholder sentence 9000011."] : [], order.Entries.Skip(planned.Length).Select(e => e.DisplayText));
    }

    /// <summary>
    /// A planned unit that does not fit into the block stays in the running order, where playout checks it again, and takes no time from the
    /// fill: the pair still fits into the time after the news.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PlannedUnitDoesNotFit_StaysAndLeavesItsTimeToTheFillAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, Podcast(), ContextOf(TimeSpan.FromMilliseconds(19700 + 21700)));

        // Assert
        RunningOrder order = await OrderAsync(rig);
        Assert.Equal([EntryKind.Link, EntryKind.Episode, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish], order.Entries.Skip(5).Select(e => e.Kind));
        Assert.Equal([3, 3, 4, 4, 4], order.Entries.Skip(5).Select(e => e.Unit));
        Assert.Equal([false, false, true, true, true], order.Entries.Skip(5).Select(e => e.Fill));
    }

    /// <summary>
    /// The last block keeps the 5.5 s of the sign-off free: 0.5 s of audio and 5 s of margin. The sign-off stays the last entry and is no
    /// fill. It is the same when the phrase index cannot take the recordings that the preparation made, and the sign-off is made once.
    /// </summary>
    /// <param name="milliseconds">The length of the block.</param>
    /// <param name="fits">Whether the pair fits.</param>
    /// <param name="isIndexed">Whether the phrase index can be written.</param>
    [Theory]
    [InlineData(19700 + 21700 + 5500, true, true)]
    [InlineData(19700 + 21700 + 5499, false, true)]
    [InlineData(19700 + 21700 + 5500, true, false)]
    [InlineData(19700 + 21700 + 5499, false, false)]
    public async Task HandleAsync_LastBlock_KeepsTheTimeOfTheSignOffFreeAsync(int milliseconds, bool fits, bool isIndexed)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);
        if (!isIndexed)
        {
            Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, "phrases", "index.json"));
        }

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromMilliseconds(milliseconds), last: true));

        // Assert
        RunningOrder order = await OrderAsync(rig);
        EntryKind[] fill = [EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish];
        Assert.Equal([.. fits ? fill : [], EntryKind.SignOff], order.Entries.Skip(5).Select(e => e.Kind));
        Assert.Equal((fits ? 4 : 3, false, 0.0), (order.Entries[^1].Unit, order.Entries[^1].Fill, order.Entries[^1].GapAfter));
        Assert.Single(rig.Speech.Calls, c => c.Text == order.Entries[^1].DisplayText);
    }

    /// <summary>
    /// Piece follows piece until there is none: the stored episodes of a lasting show, the one that aired longest ago first, then the free
    /// pairs, at most five in a unit. The planned episode and the planned pairs come no second time. The block holds what the order names,
    /// and each text is spoken once.
    /// </summary>
    [Fact]
    public async Task HandleAsync_MaterialForSeveralPieces_FillsUntilThereIsNoneAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedAiredEpisodesAsync(rig, 3);
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, 12).Select(i => (9000000L + i, i))]);
        SegmentResult podcast = new(SegmentKind.Podcast, SegmentStatus.Ready, null, [EpisodeOf(EpisodeStoreSeed.FeedId, 2)]);

        // Act
        await rig.RunningOrderAsync(Ready, Pairs(SegmentStatus.Ready, 2), podcast, ContextOf(TimeSpan.FromHours(1), last: true));

        // Assert
        RunningOrder order = await OrderAsync(rig);
        RunningOrderEntry[][] units = [.. order.Entries.GroupBy(e => e.Unit).Select(u => u.ToArray())];
        EntryKind[] pair = [EntryKind.PairJapanese, EntryKind.PairEnglish];
        Assert.Equal(
            [
                [EntryKind.Link, EntryKind.Episode],
                [EntryKind.Link, EntryKind.Episode],
                [EntryKind.Link, .. pair, .. pair, .. pair, .. pair, .. pair],
                [EntryKind.Link, .. pair, .. pair, .. pair, .. pair, .. pair],
                [EntryKind.SignOff],
            ],
            units[5..].Select(u => u.Select(e => e.Kind)));
        Assert.Equal(Enumerable.Range(0, 10), units.Select(u => u[0].Unit));
        Assert.All(order.Entries, e => Assert.Equal(e.Unit is >= 5 and <= 8, e.Fill));
        Assert.Equal([EpisodeStoreSeed.EpisodeId(1), EpisodeStoreSeed.EpisodeId(3)], order.Entries.Where(e => e.Kind == EntryKind.Episode && e.Fill).Select(e => e.RefIds[0]));
        string[] fillPairs = [.. order.Entries.Where(e => e.Kind == EntryKind.PairJapanese && e.Fill).Select(e => e.RefIds[0])];
        Assert.Equal(Enumerable.Range(9000003, 10).Select(id => id.ToString(CultureInfo.InvariantCulture)), fillPairs.Order(StringComparer.Ordinal));
        HeldChoices held = await HeldByOthersAsync(rig);
        Assert.Equal(12, held.Pairs.Count);
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2), EpisodeStoreSeed.EpisodeId(1), EpisodeStoreSeed.EpisodeId(3)], held.Episodes.Select(e => e.Episode.EpisodeId));
        Assert.Distinct(rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// A block whose parts are all left out has a running order of ident and fill. When the piece does not fit after the ident, there is
    /// none: <c>content_omitted</c>.
    /// </summary>
    /// <param name="milliseconds">The length of the block: the ident takes 1.7 s, the pair needs 21.7 s.</param>
    /// <param name="fits">Whether the pair fits.</param>
    [Theory]
    [InlineData(1700 + 21700, true)]
    [InlineData(1700 + 21699, false)]
    public async Task HandleAsync_EveryPartLeftOut_WritesIdentAndFillAsync(int milliseconds, bool fits)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromMilliseconds(milliseconds)));

        // Assert
        Assert.Equal(fits ? ProgrammeOutcome.Written("2026-12-15") : ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
        Assert.Equal(fits ? [EntryKind.Ident, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish] : null, order?.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// A story is enough for a block whose parts are all left out. It comes once, with its announcement, which the speech host makes, with the
    /// gain of the pair clips and as fill, and the block holds it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_EveryPartLeftOutWithAStory_WritesItWithItsAnnouncementAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        StoryRecord story = (await StoriesSeed.WriteAsync(rig.Host.StateRoot, 200))[0];

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = await OrderAsync(rig);
        Assert.Equal([EntryKind.Ident, EntryKind.Link, EntryKind.Story], order.Entries.Select(e => e.Kind));
        Assert.Equal("And now, Placeholder story 1, a story in Japanese.", order.Entries[1].DisplayText);
        Assert.Equivalent(
            new RunningOrderEntry(2, 1, EntryKind.Story, story.AudioKey, 200, 0, -9, "おはなし1", "Credit line of story 1", ["story-1"], "https://stories.example/1", Fill: true),
            order.Entries[2],
            strict: true);
        Assert.Single(rig.Speech.Calls, c => c.Text == order.Entries[1].DisplayText);
        Assert.Equal(["story-1"], (await HeldByOthersAsync(rig)).Stories);
    }

    /// <summary>Of two stories that have aired the one whose last start is the oldest comes first.</summary>
    [Fact]
    public async Task HandleAsync_StoriesThatHaveAired_StartsWithTheOldestLastStartAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        DateTimeOffset morning = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
        await StoriesSeed.WriteAsync(rig.Host.StateRoot, 200, 200);
        await StoriesSeed.StartedAsync(rig.Host.StateRoot, "story-1", morning.AddDays(-9));
        await StoriesSeed.StartedAsync(rig.Host.StateRoot, "story-1", morning);
        await StoriesSeed.StartedAsync(rig.Host.StateRoot, "story-2", morning.AddDays(-5));

        // Act
        await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(["story-2", "story-1"], (await OrderAsync(rig)).Entries.Where(e => e.Kind == EntryKind.Story).Select(e => e.RefIds[0]));
    }

    /// <summary>
    /// A stored episode of a lasting show is enough for a block whose parts are all left out. One of a dated show is no fill, so there is
    /// nothing to air and not even an ident is asked for.
    /// </summary>
    /// <param name="isLasting">Whether the show is a lasting one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_EveryPartLeftOutWithAStoredEpisode_WritesItWhenItsShowIsLastingAsync(bool isLasting)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(isLasting ? DirectorTestHost.MakePodcastShowLasting : null);
        await SeedAiredEpisodesAsync(rig, 1);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(isLasting ? ProgrammeOutcome.Written("2026-12-15") : ProgrammeOutcome.Skipped("2026-12-15", AsRunReason.ContentOmitted), outcome);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
        Assert.Equal(isLasting ? [EntryKind.Ident, EntryKind.Link, EntryKind.Episode] : null, order?.Entries.Select(e => e.Kind));
        Assert.Equal(isLasting ? 2 : 0, rig.Speech.Calls.Count);
    }

    /// <summary>
    /// When the log of what has aired cannot be read there is no fill, because nothing tells which piece has its turn: the running order
    /// has the planned units, and one error line tells of it.
    /// </summary>
    [Fact]
    public async Task HandleAsync_AsRunLogLocked_WritesThePlannedUnitsAsync()
    {
        // Arrange
        ErrorLineLogger errors = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder => builder.Services.AddSingleton<ILogger<RunningOrderExecutor>>(errors));
        await SeedFreePairsAsync(rig, 1);
        FileInfo log = new(rig.Services.GetRequiredService<StateRootPaths>().AsRun);
        log.Directory!.Create();
        using FileStream held = log.Open(FileMode.Create, FileAccess.Write, FileShare.None);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(5, (await OrderAsync(rig)).Entries.Count);
        Assert.StartsWith("No planned fill (", Assert.Single(errors.Lines), StringComparison.Ordinal);
    }

    /// <summary>The fill of a block without an ident still has its link and its English sentence: playout decides what may air before one.</summary>
    [Fact]
    public async Task HandleAsync_NoIdent_FillHasItsSpokenEntriesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);
        rig.Speech.Script(SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = await OrderAsync(rig);
        Assert.Equal([EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish], order.Entries.Select(e => e.Kind));
        Assert.Equal([0, 1, 2], order.Entries.Select(e => e.Index));
        Assert.Equal([1, 1, 1], order.Entries.Select(e => e.Unit));
    }

    /// <summary>
    /// The English sentence of a pair of the fill comes from the phrase index; the speech host is asked for one that is not there, and the
    /// index has it from then on.
    /// </summary>
    /// <param name="isRecorded">Whether the phrase index has the sentence before the preparation.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_EnglishOfTheFill_IsMadeWhenItIsNotRecordedAsync(bool isRecorded)
    {
        // Arrange
        const string English = "Placeholder sentence 9000011.";
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);
        if (isRecorded)
        {
            await SeedPhraseAsync(rig, English, s_keyA, 2);
        }

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        RunningOrderEntry entry = Assert.Single((await OrderAsync(rig)).Entries, e => e.Kind == EntryKind.PairEnglish);
        Assert.Equal(isRecorded ? (s_keyA, 2.0) : (rig.Speech.Seed(English), 0.5), (entry.AudioKey, entry.Seconds));
        Assert.Equal(new PhraseEntry(entry.AudioKey, entry.Seconds), await rig.Services.GetRequiredService<PhraseIndex>().LookupAsync(English, TestContext.Current.CancellationToken));
        Assert.Equal(isRecorded ? 0 : 1, rig.Speech.Calls.Count(c => c.Text == English));
    }

    /// <summary>An English sentence that the speech host cannot make leaves the Japanese clips of its piece alone; it is asked for once.</summary>
    [Fact]
    public async Task HandleAsync_EnglishOfTheFillFails_LeavesTheJapaneseClipsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 2);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.TypedError(SpeechErrorCode.SynthesisFailed));

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));

        // Assert
        Assert.Equal([EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairJapanese], (await OrderAsync(rig)).Entries.Skip(5).Select(e => e.Kind));
        Assert.Equal([IdentText, "Now, two sentences in Japanese.", "Placeholder sentence 9000011."], rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// The last 14 s of a block hold a Japanese clip with its link but not its English sentence, whichever pair it is of. The fill looks for
    /// ten texts, the links and the English of five pairs, and then takes the clip of the next pair alone: it neither has the English of the
    /// whole pool made nor looks for all of it.
    /// </summary>
    /// <param name="isRecorded">Whether every link and every English sentence has a recording.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_EnglishDoesNotFitWhicheverPair_StopsLookingAndTakesTheClipAsync(bool isRecorded)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        IReadOnlyList<PairRecord> pairs = await SeedFreePairsAsync(rig, 20);
        if (isRecorded)
        {
            string[] links = ["Now, one sentence in Japanese.", "Now, two sentences in Japanese.", "Now, three sentences in Japanese.", "Now, four sentences in Japanese.", "Now, five sentences in Japanese."];
            foreach (string text in links.Concat(pairs.Select(p => p.En)))
            {
                await SeedPhraseAsync(rig, text, s_keyA, 0.5);
            }
        }

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromMilliseconds(19700 + 14000)));

        // Assert
        Assert.Equal([EntryKind.Link, EntryKind.PairJapanese], (await OrderAsync(rig)).Entries.Skip(5).Select(e => e.Kind));
        Assert.Equal(
            isRecorded ? (0, 0) : (5, 5),
            (rig.Speech.Calls.Count(c => c.Text.StartsWith("Now, ", StringComparison.Ordinal)), rig.Speech.Calls.Count(c => c.Text.StartsWith(PairPoolSeed.EnglishPrefix, StringComparison.Ordinal))));
    }

    /// <summary>With the speech host down, fill is made of what is recorded: Japanese clips without a link, and no call.</summary>
    [Fact]
    public async Task HandleAsync_SpeechDown_FillsWithRecordingsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 2);
        await SeedPhraseAsync(rig, IdentText, s_keyA, 3);

        // Act
        await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1), speechReady: false));

        // Assert
        Assert.Equal([EntryKind.Ident, EntryKind.PairJapanese, EntryKind.PairJapanese], (await OrderAsync(rig)).Entries.Select(e => e.Kind));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>
    /// While the speech host does not answer a call for the fill, another block can choose, and it sees the pair of the piece as held. The
    /// call and its retry time out; the piece then airs without its English sentence.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SpeechHangsInTheFill_AnotherBlockChoosesMeanwhileAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await SeedFreePairsAsync(rig, 1);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Hang, SpeechStep.Hang);

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));
        await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);
        HeldChoices held = await HeldByOthersAsync(rig);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await rig.Speech.WaitForCallsAsync(4, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(["9000011"], held.Pairs);
        Assert.Equal([EntryKind.Link, EntryKind.PairJapanese], (await OrderAsync(rig)).Entries.Skip(5).Select(e => e.Kind));
    }

    /// <summary>
    /// The fill asks the speech host for nothing after half of the budget of the step. A call that is open then is given up, and the fill
    /// goes on with what is recorded: the planned units and every pair air, and no time passes after the half.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SpeechHostSilent_FillGoesOnWithRecordingsAfterHalfOfTheBudgetAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(LongCalls);
        await SeedFreePairsAsync(rig, 6);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Hang);

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));
        await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        ProgrammeOutcome outcome = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        EntryKind[] planned = [EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem];
        Assert.Equal([.. planned, EntryKind.Link, .. Enumerable.Repeat(EntryKind.PairJapanese, 6)], (await OrderAsync(rig)).Entries.Select(e => e.Kind));
        Assert.Equal(3, rig.Speech.Calls.Count);
    }

    /// <summary>When the ident has used more than half of the budget of the step, the fill asks the speech host for nothing.</summary>
    [Fact]
    public async Task HandleAsync_IdentUsedHalfOfTheBudget_FillAsksForNoSpeechAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(LongCalls);
        await SeedFreePairsAsync(rig, 1);
        rig.Speech.Script(SpeechStep.Hang);

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));
        await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(40));
        ProgrammeOutcome outcome = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem, EntryKind.PairJapanese], (await OrderAsync(rig)).Entries.Select(e => e.Kind));
        Assert.Equal([IdentText, IdentText], rig.Speech.Calls.Select(c => c.Text));
    }

    /// <summary>
    /// A budget that ends while the fill waits for the choice of another block ends the fill only: the running order is written with the
    /// planned units, and one error line tells of the fill.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BudgetEndsInTheFill_WritesThePlannedUnitsAsync()
    {
        // Arrange
        ErrorLineLogger errors = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(configure: builder => builder.Services.AddSingleton<ILogger<RunningOrderExecutor>>(errors));
        await SeedFreePairsAsync(rig, 1);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Hang, SpeechStep.Hang);
        TaskCompletionSource otherChoice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource otherChooses = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));
        await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);
        Task<bool> other = rig.Services.GetRequiredService<Reservations>().ChooseAsync(
            ProgrammeRig.Window(programmeId: "2026-12-16").Block,
            async (_, own) =>
            {
                otherChooses.SetResult();
                await otherChoice.Task.ConfigureAwait(false);
                return (own, true);
            },
            TestContext.Current.CancellationToken);
        await otherChooses.Task.ConfigureAwait(true);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        await rig.Speech.WaitForCallsAsync(4, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(3));
        otherChoice.SetResult();
        ProgrammeOutcome outcome = await run.ConfigureAwait(true);
        await other.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.NewsItem], (await OrderAsync(rig)).Entries.Select(e => e.Kind));
        Assert.StartsWith("Planned fill ended early (", Assert.Single(errors.Lines), StringComparison.Ordinal);
    }

    /// <summary>
    /// A claim that cannot be written ends the fill: one error line, and the running order is written with the planned units and the pieces
    /// before the fault.
    /// </summary>
    /// <param name="isFirst">Whether the claim of the first piece fails; else that of the second one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_ClaimOfTheFillFails_WritesTheOrderWithThePiecesBeforeItAsync(bool isFirst)
    {
        // Arrange
        ErrorLineLogger errors = new();
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting, builder => builder.Services.AddSingleton<ILogger<RunningOrderExecutor>>(errors));
        await SeedAiredEpisodesAsync(rig, 1);
        await SeedFreePairsAsync(rig, 1);
        string choices = rig.Services.GetRequiredService<StateRootPaths>().Choices("2026-12-15");
        if (isFirst)
        {
            Directory.CreateDirectory(choices);
        }
        else
        {
            rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Success, SpeechStep.Hang, SpeechStep.Hang);
        }

        // Act
        Task<ProgrammeOutcome> run = rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1)));
        if (!isFirst)
        {
            await rig.Speech.WaitForCallsAsync(4, TestContext.Current.CancellationToken);
            File.Delete(choices);
            Directory.CreateDirectory(choices);
            rig.Time.Advance(TimeSpan.FromSeconds(5));
            await rig.Speech.WaitForCallsAsync(5, TestContext.Current.CancellationToken);
            rig.Time.Advance(TimeSpan.FromSeconds(5));
        }

        ProgrammeOutcome outcome = await run.ConfigureAwait(true);

        // Assert
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(isFirst ? [] : [EntryKind.Link, EntryKind.Episode], (await OrderAsync(rig)).Entries.Skip(5).Select(e => e.Kind));
        Assert.StartsWith("Planned fill ended early (", Assert.Single(errors.Lines), StringComparison.Ordinal);
    }

    /// <summary>
    /// A kill while the English sentence of the second piece is made leaves both pieces in the choice file. The step that runs again after
    /// the restart takes the same pieces and gives the running order of a run without a kill: no piece is lost and none comes twice.
    /// </summary>
    [Fact]
    public async Task HandleAsync_KilledInTheFill_TakesTheSamePiecesAgainAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values["LabRadio:Programme:RunningOrderBudget"] = "00:02:50";
            DirectorTestHost.AddDayBlock(values);
        });
        await SeedAiredEpisodesAsync(rig, 1);
        await SeedFreePairsAsync(rig, 2);
        await SeedPhraseAsync(rig, "And now, Example Show, from Example Publisher.", s_keyA, 3);
        Block block = rig.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15))[0];

        // Act
        using TimerHold hold = rig.Time.HoldNextTimer(TimeSpan.FromSeconds(85));
        Task<ProgrammeOutcome> killed = Task.Run(() => rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(new PrepareProgramme(block, SpeechReady: true))));
        await hold.WaitForTimerAsync();
        using ProgrammeRig restarted = await rig.RestartOnCopyAsync();
        ChoiceFile? claims = await AtomicFile.ReadJsonAsync<ChoiceFile>(restarted.Services.GetRequiredService<StateRootPaths>().Choices(block.Id), TestContext.Current.CancellationToken);
        ProgrammeOutcome outcome = await restarted.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(new PrepareProgramme(block, SpeechReady: true)));
        hold.Dispose();
        await killed.ConfigureAwait(true);

        // Assert
        Assert.NotNull(claims);
        Assert.Equal([new ChosenEpisode(EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(1))], claims.Episodes);
        Assert.Equal(["9000011", "9000012"], claims.Pairs.Order(StringComparer.Ordinal));
        Assert.Equal(ProgrammeOutcome.Written(block.Id), outcome);
        RunningOrder order = await OrderAsync(restarted, block.Id);
        Assert.Equal(
            [EntryKind.Link, EntryKind.Episode, EntryKind.Link, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.SignOff],
            order.Entries.Skip(5).Select(e => e.Kind));
        Assert.Equivalent(await OrderAsync(rig, block.Id), order, strict: true);
    }

    /// <summary>
    /// A run that was killed holds an episode that has started on the day. The step that runs again takes it when it started once: its own
    /// claim is no second start to come. An episode that started twice is no fill.
    /// </summary>
    /// <param name="starts">The starts of the episode in the block before.</param>
    /// <param name="isTaken">Whether the episode is taken.</param>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task HandleAsync_OwnClaimOfAnEpisodeThatStarted_TakesItAgainAfterOneStartAsync(int starts, bool isTaken)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            DirectorTestHost.AddDayBlock(values);
            DirectorTestHost.AddBlock(values, 1, new TimetableEntry(new TimeOnly(8, 0), News: true, Pairs: true, [EpisodeStoreSeed.FeedId], Repeats: null));
        });
        await SeedAiredEpisodesAsync(rig, 1);
        for (int start = 0; start < starts; start++)
        {
            await JsonLines.AppendAsync(
                rig.Services.GetRequiredService<StateRootPaths>().AsRun,
                new AsRunEntry("2026-12-15T0700", 1, AsRunEvent.Started, EntryKind.Episode, [EpisodeStoreSeed.EpisodeId(1)], ProgrammeRig.Now, ProgrammeRig.Now, null, null, EpisodeStoreSeed.FeedId),
                TestContext.Current.CancellationToken);
        }

        Block block = rig.Services.GetRequiredService<Timetable>().BlocksOf(new DateOnly(2026, 12, 15))[1];
        Choices claims = new([], [], [new ChosenEpisode(EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(1))], [], 0);
        await rig.Services.GetRequiredService<Reservations>().ChooseAsync(block, (_, _) => Task.FromResult((claims, 0)), TestContext.Current.CancellationToken);

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, new FakeWorkflowContext(new PrepareProgramme(block, SpeechReady: true)));

        // Assert
        Assert.Equal(isTaken ? [EpisodeStoreSeed.EpisodeId(1)] : [], (await OrderAsync(rig, block.Id)).Entries.Where(e => e.Kind == EntryKind.Episode).SelectMany(e => e.RefIds));
    }

    /// <summary>Two preparations that fill at the same time share no piece and leave none: every pair, every story and every episode is in one of them.</summary>
    [Fact]
    public async Task HandleAsync_TwoPreparationsFillAtOnce_ShareNothingAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedAiredEpisodesAsync(rig, 4);
        await StoriesSeed.WriteAsync(rig.Host.StateRoot, 100, 100, 100);
        await SeedFreePairsAsync(rig, 20);

        // Act
        await Task.WhenAll(
            rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1))),
            rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1), programmeId: "2026-12-16")));

        // Assert
        RunningOrderEntry[] fill = [.. (await OrderAsync(rig)).Entries.Concat((await OrderAsync(rig, "2026-12-16")).Entries).Where(e => e.Fill)];
        Assert.Equal(Enumerable.Range(9000011, 20).Select(id => id.ToString(CultureInfo.InvariantCulture)), fill.Where(e => e.Kind == EntryKind.PairJapanese).Select(e => e.RefIds[0]).Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(1, 4).Select(EpisodeStoreSeed.EpisodeId), fill.Where(e => e.Kind == EntryKind.Episode).Select(e => e.RefIds[0]).Order(StringComparer.Ordinal));
        Assert.Equal(["story-1", "story-2", "story-3"], fill.Where(e => e.Kind == EntryKind.Story).Select(e => e.RefIds[0]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A stored episode whose file is damaged is passed over: the next one takes its place, with the link of the show when that can be made,
    /// and the block does not hold the damaged one.
    /// </summary>
    /// <param name="speechReady">Whether the speech host is ready.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_EpisodeOfTheFillDamaged_TakesTheNextOneAsync(bool speechReady)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.MakePodcastShowLasting);
        await SeedAiredEpisodesAsync(rig, 2);
        string damaged = (await rig.StoredEpisodesAsync())[0].Sha256!;
        await File.WriteAllBytesAsync(rig.Services.GetRequiredService<StateRootPaths>().EpisodeFile(damaged), [1, 2, 3], TestContext.Current.CancellationToken);

        // Act
        await rig.RunningOrderAsync(Ready, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromHours(1), speechReady: speechReady));

        // Assert
        RunningOrderEntry[] fill = [.. (await OrderAsync(rig)).Entries.Where(e => e.Fill)];
        Assert.Equal(speechReady ? [EntryKind.Link, EntryKind.Episode] : [EntryKind.Episode], fill.Select(e => e.Kind));
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2)], fill[^1].RefIds);
        Assert.Equal([EpisodeStoreSeed.EpisodeId(2)], (await HeldByOthersAsync(rig)).Episodes.Select(e => e.Episode.EpisodeId));
    }

    /// <summary>
    /// A development run has fill too and holds it. It counts the airings of every run, so it takes the pair that no run has aired; a
    /// scheduled block does not look at the pairs of a development run and takes the same pair whichever has aired there.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DevelopmentRun_FillsWithThePairThatNoRunHasAiredAsync()
    {
        // Arrange
        List<string> scheduled = [];
        List<string> development = [];

        // Act
        foreach (string aired in new[] { "9000011", "9000012" })
        {
            using ProgrammeRig rig = await ProgrammeRig.StartAsync();
            await SeedFreePairsAsync(rig, 2);
            await JsonLines.AppendAsync(
                rig.Services.GetRequiredService<StateRootPaths>().AsRun,
                new AsRunEntry("2026-12-14.1", 1, AsRunEvent.Ended, EntryKind.PairJapanese, [aired], ProgrammeRig.Now.AddDays(-1), ProgrammeRig.Now.AddDays(-1), AsRunOutcome.Played, null, null),
                TestContext.Current.CancellationToken);
            foreach ((string id, List<string> chosen) in new[] { ("2026-12-15.1", development), ("2026-12-15", scheduled) })
            {
                await rig.RunningOrderAsync(NewsOmitted, PairsOmitted, PodcastOmitted, ContextOf(TimeSpan.FromMilliseconds(1700 + 21702), programmeId: id));
                chosen.AddRange((await OrderAsync(rig, id)).Entries.Where(e => e.Kind == EntryKind.PairJapanese).Select(e => e.RefIds[0]));
                await rig.Services.GetRequiredService<Reservations>().ReleaseAsync(id);
            }
        }

        // Assert
        Assert.Equal(["9000012", "9000011"], development);
        Assert.Equal(scheduled[0], Assert.Single(scheduled.Skip(1)));
    }

    /// <summary>A budget of 1 min with calls that may each take 40 s, so that one silent call reaches the half of the budget.</summary>
    private static void LongCalls(IDictionary<string, string?> values)
    {
        values["LabRadio:Programme:RunningOrderBudget"] = "00:01:00";
        values["LabRadio:Speech:CallBudget"] = "00:00:50";
        values["LabRadio:Speech:CallTimeout"] = "00:00:40";
    }

    /// <summary>The workflow context of a block of a length, which is not the last one of its day.</summary>
    private static FakeWorkflowContext ContextOf(TimeSpan length, bool last = false, bool speechReady = true, string programmeId = "2026-12-15")
    {
        PrepareProgramme window = ProgrammeRig.Window(speechReady, programmeId);
        return new FakeWorkflowContext(window with { Block = window.Block with { End = window.Block.PlannedStart + length, Last = last } });
    }

    /// <summary>Writes a pool of pairs from 9000011 up, whose clip is 1 s long and has no more than a millisecond above that.</summary>
    private static Task<IReadOnlyList<PairRecord>> SeedFreePairsAsync(ProgrammeRig rig, int count) =>
        PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, count).Select(i => (9000010L + i, i))]);

    /// <summary>Stores episodes of the podcast feed, each with its file, of which the first one aired longest ago.</summary>
    private static async Task SeedAiredEpisodesAsync(ProgrammeRig rig, int count)
    {
        await rig.SeedEpisodesAsync([.. Enumerable.Range(1, count).Select(i => rig.Episode(i, storedFrames: 25, tag: "episode " + i))]).ConfigureAwait(false);
        for (int i = 1; i <= count; i++)
        {
            await EpisodeStoreSeed.AsRunShowAsync(rig.Host.StateRoot, "2026-12-0" + i, ProgrammeRig.Now.AddDays(i - 15), EpisodeStoreSeed.FeedId, EpisodeStoreSeed.EpisodeId(i)).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the running order of a block.</summary>
    private static async Task<RunningOrder> OrderAsync(ProgrammeRig rig, string programmeId = "2026-12-15") =>
        (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync(programmeId, TestContext.Current.CancellationToken).ConfigureAwait(false))!;

    /// <summary>Claims one news item for the block of the test window.</summary>
    private static Task<bool> ClaimAsync(ProgrammeRig rig) =>
        rig.Services.GetRequiredService<Reservations>().ChooseAsync(
            ProgrammeRig.Window().Block,
            (_, own) => Task.FromResult((own with { Items = ["claimed-item"] }, true)),
            TestContext.Current.CancellationToken);

    /// <summary>What another block sees as held.</summary>
    private static Task<HeldChoices> HeldByOthersAsync(ProgrammeRig rig) =>
        rig.Services.GetRequiredService<Reservations>().ChooseAsync(
            ProgrammeRig.Window(programmeId: "2026-12-16").Block,
            (held, own) => Task.FromResult((own, held)),
            TestContext.Current.CancellationToken);

    /// <summary>A hand-made episode of a show, with the credit and publisher link that a show of the feed list replaces.</summary>
    private static SegmentEntry EpisodeOf(string feedId, int number, bool replay = false) =>
        new(EntryKind.Episode, s_episodeKey, 100 * number, "Placeholder episode " + number, "Example credit line", ["https://podcast.example/episodes/" + number], "https://publisher.example/show", feedId, replay);

    /// <summary>A hand-made ready podcast result of one episode of 659.5 s of the podcast feed of the test feed list.</summary>
    internal static SegmentResult Podcast() =>
        new(
            SegmentKind.Podcast,
            SegmentStatus.Ready,
            null,
            [new SegmentEntry(EntryKind.Episode, s_episodeKey, 659.5, "Example Show: Placeholder episode 1", "Example credit line", ["https://podcast.example/episodes/1"], "https://publisher.example/show", EpisodeStoreSeed.FeedId)]);

    /// <summary>A hand-made pairs result of pairs 9000001 up: a Japanese entry per pair, and its English entry when ready.</summary>
    internal static SegmentResult Pairs(SegmentStatus status, int count) =>
        new(
            SegmentKind.Pairs,
            status,
            status == SegmentStatus.Ready ? null : SegmentReason.EnglishFailed,
            [
                .. Enumerable.Range(1, count).SelectMany(i =>
                {
                    string id = (9000000 + i).ToString(CultureInfo.InvariantCulture);
                    SegmentEntry japanese = new(EntryKind.PairJapanese, new string('e', 64), 2, "ア", "credit " + id, [id]);
                    SegmentEntry english = new(EntryKind.PairEnglish, new string('f', 64), 2, "Placeholder.", "credit " + id, [id]);
                    return status == SegmentStatus.Ready ? new[] { japanese, english } : [japanese];
                }),
            ]);

    internal static async Task SeedPhraseAsync(ProgrammeRig rig, string text, string id, double seconds)
    {
        string audio = Path.Combine(rig.Host.StateRoot, "audio");
        Directory.CreateDirectory(audio);
        await File.WriteAllBytesAsync(Path.Combine(audio, id + ".wav"), TestClips.Build(1, StoredWav.SampleRate, 12000), TestContext.Current.CancellationToken).ConfigureAwait(false);
        await rig.Services.GetRequiredService<PhraseIndex>().UpdateAsync(text, id, seconds, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Keeps the lines that the running-order executor logs as errors.</summary>
    private sealed class ErrorLineLogger : ILogger<RunningOrderExecutor>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                this.Lines.Add(formatter(state, exception));
            }
        }
    }

    /// <summary>Cancels a token source and then throws a given exception on every request, before sending: a fault that arrives after the cancellation.</summary>
    private sealed class CancelThenThrowHandler(CancellationTokenSource source, Exception fault) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await source.CancelAsync().ConfigureAwait(false);
            throw fault;
        }
    }
}
