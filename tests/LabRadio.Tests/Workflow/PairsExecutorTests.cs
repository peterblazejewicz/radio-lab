// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Workflow;

/// <summary>
/// Tests for the pairs executor: the ready path, the omitted and fallback paths, the airing counts and the logs. Expected pair ids
/// were computed once, when the tests were written, with Python <c>hashlib</c> from the seeded rank of the choice.
/// </summary>
public sealed class PairsExecutorTests
{
    private const string PairsExecutorId = "pairs";

    /// <summary>Six pairs, 9000001 to 9000006, with these Japanese lengths in id order.</summary>
    private static readonly (long PairId, int JaLength)[] s_six = [(9000001, 4), (9000002, 2), (9000003, 6), (9000004, 3), (9000005, 5), (9000006, 1)];

    /// <summary>The 5 of <see cref="s_six"/> that programme 2026-12-15 chooses, in air order.</summary>
    private static readonly long[] s_chosen = [9000006, 9000002, 9000004, 9000005, 9000003];

    /// <summary>Ten pairs, 9000001 to 9000010, each as long in code points as its last two digits.</summary>
    private static readonly (long PairId, int JaLength)[] s_ten = [.. Enumerable.Range(1, 10).Select(i => (9000000L + i, i))];

    /// <summary>The 5 of <see cref="s_ten"/> of lowest rank for programme 2026-12-16.</summary>
    private static readonly long[] s_topOfTen = [9000005, 9000003, 9000010, 9000002, 9000008];

    /// <summary>The 5 of <see cref="s_ten"/> that programme 2026-12-16 chooses, in air order, when only 9000002 has aired once.</summary>
    private static readonly string[] s_afterOneAiring = ["9000003", "9000005", "9000006", "9000008", "9000010"];

    private static readonly SegmentResult s_newsOmitted = new(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []);

    /// <summary>
    /// Ready path: with speech ready and 6 candidates the result is one ready pairs segment of 5 pairs in air order, each a Japanese
    /// entry from the pool then its English entry; one <c>speak</c> per pair with the English text verbatim; a news result of any
    /// status starts the run.
    /// </summary>
    /// <param name="status">The status of the news result.</param>
    [Theory]
    [Skill("choose_pairs", typeof(PairsExecutor))]
    [InlineData(SegmentStatus.Ready)]
    [InlineData(SegmentStatus.Fallback)]
    [InlineData(SegmentStatus.Omitted)]
    public async Task HandleAsync_SpeechReadySixCandidates_IsReadyWithFivePairsAsync(SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        IReadOnlyList<PairRecord> pool = await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        SegmentResult news = new(SegmentKind.News, status, status == SegmentStatus.Ready ? null : SegmentReason.NoItems, []);

        // Act
        SegmentResult result = await rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(news, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentKind.Pairs, SegmentStatus.Ready, null), (result.Kind, result.Status, result.Reason));
        Assert.Equal(10, result.Entries.Count);
        for (int i = 0; i < s_chosen.Length; i++)
        {
            PairRecord pair = pool.Single(p => p.PairId == s_chosen[i]);
            SegmentEntry japanese = result.Entries[2 * i];
            SegmentEntry english = result.Entries[(2 * i) + 1];
            Assert.Equal((EntryKind.PairJapanese, pair.AudioKey, pair.Seconds, pair.Ja, pair.Credit), (japanese.Kind, japanese.AudioKey, japanese.Seconds, japanese.DisplayText, japanese.Credit));
            Assert.Equal([s_chosen[i].ToString(CultureInfo.InvariantCulture)], japanese.RefIds);
            Assert.Equal((EntryKind.PairEnglish, KeyOf(pair.En), 0.5, pair.En, pair.Credit), (english.Kind, english.AudioKey, english.Seconds, english.DisplayText, english.Credit));
            Assert.Equal(japanese.RefIds, english.RefIds);
        }

        Assert.Equal(s_chosen.Select(id => "Placeholder sentence " + id + "."), rig.Speech.Calls.Select(c => c.Text));
        Assert.All(result.Entries.Where(e => e.Kind == EntryKind.PairEnglish), e => Assert.True(File.Exists(Path.Combine(rig.Host.StateRoot, StateRootLayout.AudioFolder, e.AudioKey + ".wav"))));
    }

    /// <summary>A missing pool file, a pool that cannot be opened and a pool with no readable line each give <c>omitted</c>, <c>pool_unavailable</c>.</summary>
    /// <param name="pool">The state of the pool file.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("locked")]
    [InlineData("no readable line")]
    public async Task HandleAsync_PoolUnavailable_IsOmittedPoolUnavailableAsync(string pool)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        string path = new StateRootPaths(rig.Host.StateRoot).PairPool;
        if (pool == "locked")
        {
            await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        }
        else if (pool == "no readable line")
        {
            await PairPoolSeed.WritePoolAsync(rig.Host.StateRoot, ["{\"pair_id\":9000001,"]);
        }

        using FileStream? locked = pool == "locked" ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        Assert.Equal((SegmentKind.Pairs, SegmentStatus.Omitted, (SegmentReason?)SegmentReason.PoolUnavailable, 0), (result.Kind, result.Status, result.Reason, result.Entries.Count));
        Assert.Contains("Pairs segment Omitted (PoolUnavailable).", rig.Host.Logs.Messages);
    }

    /// <summary>Zero candidates: a pool whose every record is over length 20 gives <c>omitted</c>, <c>no_candidates</c>.</summary>
    [Fact]
    public async Task HandleAsync_EveryRecordOverLength_IsOmittedNoCandidatesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 21), (9000002, 22)]);

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoCandidates, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>Zero candidates: a pool whose every clip is missing or damaged gives <c>omitted</c>, <c>no_candidates</c> too.</summary>
    [Fact]
    public async Task HandleAsync_NoRecordHasAValidClip_IsOmittedNoCandidatesAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [(9000001, 4), (9000002, 2)], withoutClip: 9000001, wrongRiffSize: 9000002);

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.NoCandidates, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>
    /// A failure before the choice, here the read of the programme window, gives <c>omitted</c>, <c>executor_failed</c>, also when it is
    /// an <see cref="OperationCanceledException"/> while the run token is not cancelled.
    /// </summary>
    /// <param name="cancelled">Whether the failure is a cancellation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_FailureBeforeTheChoice_IsOmittedExecutorFailedAsync(bool cancelled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        FakeWorkflowContext context = new(ProgrammeRig.Window())
        {
            ReadFailure = cancelled ? new OperationCanceledException() : new InvalidOperationException("state store failed"),
        };

        // Act
        SegmentResult result = await rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.ExecutorFailed, 0), (result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>A failure that is not a cancellation, raised after the run token is cancelled, propagates; no result and no result line.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledThenOtherFailure_ThrowsWithoutResultAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { ReadFailure = new IOException() };
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await runToken.CancelAsync();

        // Act
        Task<SegmentResult> run = rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(s_newsOmitted, context, runToken.Token).AsTask();

        // Assert
        await Assert.ThrowsAsync<IOException>(() => run);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith("Pairs segment ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The pairs budget ends while the programme window is still being read, before any pair is chosen: <c>omitted</c>,
    /// <c>budget_exhausted</c>, no entries and no <c>speak</c>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BudgetEndsBeforeTheChoice_IsOmittedBudgetExhaustedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[ProgrammeSettings.PairsBudgetKey] = "00:00:31");
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        FakeWorkflowContext context = new(ProgrammeRig.Window()) { HoldReads = true };
        Task<SegmentResult> run = rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken).AsTask();
        await context.ReadStarted.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromSeconds(31));
        SegmentResult result = await run.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((SegmentKind.Pairs, SegmentStatus.Omitted, (SegmentReason?)SegmentReason.BudgetExhausted, 0), (result.Kind, result.Status, result.Reason, result.Entries.Count));
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>A cancelled run token propagates out of the executor while the pairs budget still runs; no result is returned.</summary>
    [Fact]
    public async Task HandleAsync_RunTokenCancelledDuringSpeak_ThrowsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        rig.Speech.Script(SpeechStep.Hang);
        using CancellationTokenSource runToken = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<SegmentResult> run = rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window()), runToken.Token).AsTask();
        await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken);

        // Act
        await runToken.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>
    /// A block without pairs gives its one result at once: the pool, which is missing here, is not read, no sentence is spoken and no
    /// persona works.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BlockWithoutPairs_IsNotPlannedAtOnceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        PrepareProgramme window = ProgrammeRig.Window();

        // Act
        SegmentResult result = await RunAsync(rig, window with { Block = window.Block with { Pairs = false } });

        // Assert
        Assert.Equal((SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NotPlanned), (result.Kind, result.Status, result.Reason));
        Assert.Empty(result.Entries);
        Assert.Empty(rig.Speech.Calls);
        rig.Host.Newsroom.AssertOthersWaited();
    }

    /// <summary>
    /// The pairs that a programme chose are held: the next one chooses among the others, and one after that, for which none is left, has no
    /// candidate. The first programme chooses the same pairs again when its step runs again.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PairsOfAnotherProgramme_AreNotChosenAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);

        // Act
        SegmentResult first = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));
        SegmentResult next = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-17"));
        int calls = rig.Speech.Calls.Count;
        SegmentResult last = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-17.1"));
        int callsAfterTheLast = rig.Speech.Calls.Count;
        SegmentResult again = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Assert
        Assert.Equal(["9000002", "9000003", "9000005", "9000008", "9000010"], JapaneseIds(first));
        Assert.Equal(["9000001", "9000004", "9000006", "9000007", "9000009"], JapaneseIds(next));
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.NoCandidates), (last.Status, last.Reason));
        Assert.Equal(calls, callsAfterTheLast);
        Assert.Equal(JapaneseIds(first), JapaneseIds(again));
    }

    /// <summary>
    /// The choice cannot be written down, because a folder lies at the path of the choice file: the programme gets no pairs, and no other
    /// programme finds one held.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ChoiceCannotBeWritten_IsOmittedExecutorFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        Directory.CreateDirectory(Path.Combine(rig.Host.StateRoot, "checkpoints", "2026-12-15", "choices.json"));

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        Assert.Equal((SegmentStatus.Omitted, SegmentReason.ExecutorFailed), (result.Status, result.Reason));
        Assert.Empty(result.Entries);
        Assert.Empty(rig.Speech.Calls);
        Assert.Equal(5, JapaneseIds(await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"))).Count);
    }

    /// <summary>Scheduled airings hold back: 5 pairs played under a scheduled programme are not chosen while other candidates have none.</summary>
    [Fact]
    public async Task HandleAsync_ScheduledAirings_HoldThosePairsBackAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);
        await PlayedAsync(rig, "2026-12-15", s_topOfTen);

        // Act
        SegmentResult result = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Assert
        Assert.Equal(["9000001", "9000004", "9000006", "9000007", "9000009"], JapaneseIds(result));
    }

    /// <summary>Development airings ignored: pairs played under a development run leave a scheduled choice as with an empty log.</summary>
    [Fact]
    public async Task HandleAsync_DevelopmentAirings_DoNotChangeAScheduledChoiceAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);
        await PlayedAsync(rig, "2026-12-15.1", s_topOfTen);

        // Act
        SegmentResult result = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Assert
        Assert.Equal(["9000002", "9000003", "9000005", "9000008", "9000010"], JapaneseIds(result));
    }

    /// <summary>One to four candidates give a ready segment with that many pairs.</summary>
    /// <param name="count">The number of candidates.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task HandleAsync_FewerThanFiveCandidates_IsReadyWithEachAsync(int count)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. s_six.Take(count)]);

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        Assert.Equal(SegmentStatus.Ready, result.Status);
        Assert.Equal(count, JapaneseIds(result).Count);
        Assert.Equal(2 * count, result.Entries.Count);
    }

    /// <summary>The executor logs the counts, the chosen pair ids and the result; no log line holds a sentence or a credit line.</summary>
    [Fact]
    public async Task HandleAsync_ReadyRun_LogsIdsAndCountsButNoTextAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);

        // Act
        await RunAsync(rig);

        // Assert
        Assert.Contains("Pairs chosen from 6 candidate(s): 9000006, 9000002, 9000004, 9000005, 9000003.", rig.Host.Logs.Messages);
        Assert.Contains("Pairs segment Ready (none).", rig.Host.Logs.Messages);
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.Contains('ア', StringComparison.Ordinal) || m.Contains("Placeholder", StringComparison.Ordinal) || m.Contains("contributor", StringComparison.Ordinal));
    }

    /// <summary>Speech not ready: <c>fallback</c>, <c>speech_unavailable</c>, the pairs chosen as with speech ready, Japanese entries only, no <c>speak</c>.</summary>
    [Fact]
    public async Task HandleAsync_SpeechNotReady_IsFallbackJapaneseOnlyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);

        // Act
        SegmentResult result = await RunAsync(rig, ProgrammeRig.Window(speechReady: false));

        // Assert
        AssertJapaneseOnly(result, SegmentReason.SpeechUnavailable);
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>English <c>speak</c> failure: the third English <c>speak</c> fails after its retry; <c>fallback</c>, <c>english_failed</c>.</summary>
    [Fact]
    public async Task HandleAsync_ThirdSpeakFailsAfterRetry_IsFallbackEnglishFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        rig.Speech.Script(SpeechStep.Success, SpeechStep.Success, SpeechStep.Abort, SpeechStep.Abort);

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.EnglishFailed);
        Assert.Equal(4, rig.Speech.Calls.Count);
    }

    /// <summary>Download failure: the second English download fails after its retry; <c>fallback</c>, <c>english_failed</c>.</summary>
    [Fact]
    public async Task HandleAsync_SecondDownloadFailsAfterRetry_IsFallbackEnglishFailedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        rig.Speech.ScriptAudio(AudioBehaviour.Valid, AudioBehaviour.ServerError, AudioBehaviour.ServerError);

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.EnglishFailed);
        Assert.Equal(3, rig.Speech.AudioRequests);
    }

    /// <summary>
    /// Pairs budget: with <c>Programme:PairsBudget</c> 31 s and a call timeout of 20 s, the first English call hangs once and its retry
    /// succeeds at 20 s; the second English call hangs past 31 s on the fake clock: <c>fallback</c>, <c>budget_exhausted</c>.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SpeakHangsPastPairsBudget_IsFallbackBudgetExhaustedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values =>
        {
            values[ProgrammeSettings.PairsBudgetKey] = "00:00:31";
            values[DirectorSettings.CallTimeoutKey] = "00:00:20";
        });
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        rig.Speech.Script(SpeechStep.Hang, SpeechStep.Success, SpeechStep.Hang);

        // Act
        Task<SegmentResult> run = RunAsync(rig);
        await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(20));
        await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(11));
        SegmentResult result = await run.ConfigureAwait(true);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.BudgetExhausted);
    }

    /// <summary>A <c>speak</c> reply of 0 s or above <c>Speech:SegmentLimit</c> (60 s here) counts as a failed English: <c>english_failed</c>.</summary>
    /// <param name="seconds">The seconds of the reply.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(60.001)]
    public async Task HandleAsync_SpeakReplyOutsideSegmentLimit_IsFallbackEnglishFailedAsync(double seconds)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        rig.Speech.Script(SpeechStep.SuccessWithRawSeconds(seconds));

        // Act
        SegmentResult result = await RunAsync(rig);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.EnglishFailed);
    }

    /// <summary>
    /// A failure after the choice, raised here by the executor's logger at its chosen-pairs line, gives <c>fallback</c>,
    /// <c>executor_failed</c> with the chosen pairs, also when it is an <see cref="OperationCanceledException"/> with neither token cancelled.
    /// </summary>
    /// <param name="cancelled">Whether the failure is a cancellation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_FailureAfterTheChoice_IsFallbackExecutorFailedAsync(bool cancelled)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        LineLogger<PairsExecutor> logger = new(PairsExecutor.ChosenLogPrefix, () => throw (cancelled ? new OperationCanceledException() : new InvalidOperationException("after the choice")));
        PairsExecutor executor = ActivatorUtilities.CreateInstance<PairsExecutor>(rig.Services, PairsExecutorId, logger);

        // Act
        SegmentResult result = await executor.HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.ExecutorFailed);
        Assert.Empty(rig.Speech.Calls);
    }

    /// <summary>An <see cref="OperationCanceledException"/> while the pairs budget token is cancelled gives <c>budget_exhausted</c>, not <c>executor_failed</c>.</summary>
    [Fact]
    public async Task HandleAsync_CancellationAfterBudgetExpiry_IsFallbackBudgetExhaustedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        LineLogger<PairsExecutor> logger = new(PairsExecutor.ChosenLogPrefix, () =>
        {
            rig.Time.Advance(TimeSpan.FromMinutes(1));
            throw new OperationCanceledException();
        });
        PairsExecutor executor = ActivatorUtilities.CreateInstance<PairsExecutor>(rig.Services, PairsExecutorId, logger);

        // Act
        SegmentResult result = await executor.HandleAsync(s_newsOmitted, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        AssertJapaneseOnly(result, SegmentReason.BudgetExhausted);
    }

    /// <summary>Same id twice: two runs of one programme id on the same pool and as-run log choose the same 5 pairs in the same order.</summary>
    [Fact]
    public async Task HandleAsync_SameProgrammeIdTwice_ChoosesTheSamePairsInTheSameOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);
        await PlayedAsync(rig, "2026-12-15", [9000002]);
        PairsExecutor executor = rig.Create<PairsExecutor>(PairsExecutorId);
        FakeWorkflowContext context = new(ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Act
        SegmentResult first = await executor.HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken);
        SegmentResult second = await executor.HandleAsync(s_newsOmitted, context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_afterOneAiring, JapaneseIds(first));
        Assert.Equal(s_afterOneAiring, JapaneseIds(second));
    }

    /// <summary>Restart run: a new executor and a new context over the same state root choose as the first run did.</summary>
    [Fact]
    public async Task HandleAsync_RestartRun_ChoosesAsTheFirstRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);
        await PlayedAsync(rig, "2026-12-15", [9000002]);
        SegmentResult first = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Act
        SegmentResult restart = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16"));

        // Assert
        Assert.Equal(s_afterOneAiring, JapaneseIds(first));
        Assert.Equal(s_afterOneAiring, JapaneseIds(restart));
    }

    /// <summary>
    /// A development run counts every run: with 2 pairs played under a scheduled programme and 3 under a development run, a development
    /// run chooses the 5 pairs that no run has played, although the 3 have lower ranks.
    /// </summary>
    [Fact]
    public async Task HandleAsync_DevelopmentRun_ChoosesOnlyPairsWithFewestAiringsOfAnyRunAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_ten);
        await PlayedAsync(rig, "2026-12-15", [9000005, 9000004]);
        await PlayedAsync(rig, "2026-12-15.1", [9000010, 9000002, 9000007]);

        // Act
        SegmentResult result = await RunAsync(rig, ProgrammeRig.Window(programmeId: "2026-12-16.1"));

        // Assert
        Assert.Equal(["9000001", "9000003", "9000006", "9000008", "9000009"], JapaneseIds(result));
    }

    /// <summary>Any news result: a news result <c>ready</c>, <c>fallback</c> or <c>omitted</c> gives the same 5 pairs in the same order.</summary>
    /// <param name="status">The status of the news result.</param>
    [Theory]
    [InlineData(SegmentStatus.Ready)]
    [InlineData(SegmentStatus.Fallback)]
    [InlineData(SegmentStatus.Omitted)]
    public async Task HandleAsync_AnyNewsResult_ChoosesTheSamePairsAsync(SegmentStatus status)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_six);
        SegmentResult news = new(SegmentKind.News, status, status == SegmentStatus.Ready ? null : SegmentReason.NoItems, []);

        // Act
        SegmentResult result = await rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(news, new FakeWorkflowContext(ProgrammeRig.Window()), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["9000006", "9000002", "9000004", "9000005", "9000003"], JapaneseIds(result));
    }

    /// <summary>Development series: 3 development runs of one day in a row, each run's Japanese entries played, air 15 distinct pairs.</summary>
    [Fact]
    public async Task HandleAsync_ThreeDevelopmentRunsInARow_AirFifteenDistinctPairsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, [.. Enumerable.Range(1, 20).Select(i => (9000000L + i, i))]);
        List<string> aired = [];

        // Act
        for (int run = 1; run <= 3; run++)
        {
            string programmeId = "2026-12-16." + run.ToString(CultureInfo.InvariantCulture);
            List<string> chosen = JapaneseIds(await RunAsync(rig, ProgrammeRig.Window(programmeId: programmeId)));
            await PlayedAsync(rig, programmeId, chosen.Select(id => long.Parse(id, CultureInfo.InvariantCulture)));
            aired.AddRange(chosen);
        }

        // Assert
        Assert.Equal(15, aired.Count);
        Assert.Equal(15, aired.Distinct(StringComparer.Ordinal).Count());
    }

    private static string KeyOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static List<string> JapaneseIds(SegmentResult result) =>
        [.. result.Entries.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds)];

    /// <summary>A fallback of the 5 pairs that programme 2026-12-15 chooses, Japanese entries only, with the given reason.</summary>
    private static void AssertJapaneseOnly(SegmentResult result, SegmentReason reason)
    {
        Assert.Equal((SegmentKind.Pairs, SegmentStatus.Fallback, (SegmentReason?)reason), (result.Kind, result.Status, result.Reason));
        Assert.All(result.Entries, e => Assert.Equal(EntryKind.PairJapanese, e.Kind));
        Assert.Equal(s_chosen.Select(id => id.ToString(CultureInfo.InvariantCulture)), JapaneseIds(result));
    }

    /// <summary>Writes one <c>ended</c> <c>played</c> <c>pair_japanese</c> record per pair under a programme.</summary>
    private static async Task PlayedAsync(ProgrammeRig rig, string programmeId, IEnumerable<long> pairIds)
    {
        string asRun = new StateRootPaths(rig.Host.StateRoot).AsRun;
        int index = 0;
        foreach (long pairId in pairIds)
        {
            AsRunEntry record = new(programmeId, index++, AsRunEvent.Ended, EntryKind.PairJapanese, [pairId.ToString(CultureInfo.InvariantCulture)], ProgrammeRig.Now, ProgrammeRig.Now, AsRunOutcome.Played, null);
            await JsonLines.AppendAsync(asRun, record, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private static Task<SegmentResult> RunAsync(ProgrammeRig rig, PrepareProgramme? window = null) =>
        rig.Create<PairsExecutor>(PairsExecutorId).HandleAsync(s_newsOmitted, new FakeWorkflowContext(window ?? ProgrammeRig.Window()), TestContext.Current.CancellationToken).AsTask();
}
