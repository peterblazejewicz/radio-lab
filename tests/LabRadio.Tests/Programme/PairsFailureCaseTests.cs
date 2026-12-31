// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>
/// The pairs failure cases through full preparations: a missing or unreadable pool leaves a programme with news and no pairs; a fault
/// in the pairs executor's English calls ends each of 3 runs with one pairs result, a running order and no workflow error event. The
/// pairs executor logs one line per result it emits, and the preparation runner logs one line per workflow error or executor failure
/// event of the run's event stream; both are read from the host's logs.
/// </summary>
public sealed class PairsFailureCaseTests
{
    private const string PairsSegmentLine = "Pairs segment ";
    private const string ErrorEventLine = "Preparation run event";
    private const int Runs = 3;

    /// <summary>Five pairs, 9000001 to 9000005, each as long in code points as its last digit: every one is chosen.</summary>
    private static readonly (long PairId, int JaLength)[] s_five = [.. Enumerable.Range(1, 5).Select(i => (9000000L + i, i))];

    /// <summary>Missing pool: no pool file gives pairs <c>omitted</c>, <c>pool_unavailable</c>, and the ident, the news unit and the sign-off.</summary>
    [Fact]
    public async Task RunAsync_PoolMissing_AirsNewsWithoutPairsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        await AssertNewsWithoutPairsAsync(rig, outcome);
    }

    /// <summary>Unreadable pool: a pool file of which no line is readable gives the same as a missing pool.</summary>
    [Fact]
    public async Task RunAsync_PoolUnreadable_AirsNewsWithoutPairsAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await PairPoolSeed.WritePoolAsync(rig.Host.StateRoot, ["not a record", "{}"]);
        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        rig.Model.Script(ModelStep.Reply("The hall opens."));

        // Act
        ProgrammeOutcome outcome = await rig.RunAsync();

        // Assert
        await AssertNewsWithoutPairsAsync(rig, outcome);
    }

    /// <summary>
    /// Exception: the first English <c>speak</c> request throws in the speech client's pipeline; the speech client reports the call
    /// failed. Each of 3 runs ends with one pairs result, <c>fallback</c>, <c>english_failed</c>, a written running order of the ident,
    /// the 5 Japanese clips and the sign-off, and no error event.
    /// </summary>
    [Fact]
    public async Task RunAsync_ExceptionOnFirstEnglishSpeak_EndsWithOnePairsResultAndARunningOrderAsync()
    {
        // Arrange
        InvalidOperationException fault = new("speech fault");

        // Act
        IReadOnlyList<Observed> runs = await RunThreeAsync(fault);

        // Assert
        AssertJapaneseOnlyRuns(runs, "Pairs segment Fallback (EnglishFailed).");
    }

    /// <summary>
    /// Timeout: with <c>Programme:PairsBudget</c> 31 s and a call timeout of 20 s, the first English call hangs once and its retry
    /// succeeds at 20 s; the second English call hangs past 31 s on the fake clock. Each of 3 runs ends with one pairs result,
    /// <c>fallback</c>, <c>budget_exhausted</c>, a written running order and no error event.
    /// </summary>
    [Fact]
    public async Task RunAsync_EnglishSpeakHangsPastPairsBudget_EndsWithOnePairsResultAndARunningOrderAsync()
    {
        // Arrange
        static void Adjust(IDictionary<string, string?> values)
        {
            values[ProgrammeSettings.PairsBudgetKey] = "00:00:31";
            values[DirectorSettings.CallTimeoutKey] = "00:00:20";
        }

        static async Task<ProgrammeOutcome> HangAsync(ProgrammeRig rig)
        {
            rig.Speech.Script(SpeechStep.Hang, SpeechStep.Success, SpeechStep.Hang);
            Task<ProgrammeOutcome> running = rig.RunAsync();
            await rig.Speech.WaitForCallsAsync(1, TestContext.Current.CancellationToken).ConfigureAwait(false);
            rig.Time.Advance(TimeSpan.FromSeconds(20));
            await rig.Speech.WaitForCallsAsync(3, TestContext.Current.CancellationToken).ConfigureAwait(false);
            rig.Time.Advance(TimeSpan.FromSeconds(11));
            return await running.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        // Act
        IReadOnlyList<Observed> runs = await RunThreeAsync(adjust: Adjust, run: HangAsync);

        // Assert
        AssertJapaneseOnlyRuns(runs, "Pairs segment Fallback (BudgetExhausted).");
    }

    /// <summary>
    /// Internal cancellation: every request of the first English <c>speak</c> call throws an <see cref="OperationCanceledException"/>
    /// while the run token is not cancelled; the speech client retries it once and reports the call failed. Each of 3 runs ends with one
    /// pairs result, <c>fallback</c>, <c>english_failed</c>, a written running order and no error event.
    /// </summary>
    [Fact]
    public async Task RunAsync_InternalCancellationOnFirstEnglishSpeak_EndsWithOnePairsResultAndARunningOrderAsync()
    {
        // Arrange
        OperationCanceledException fault = new("speech fault");

        // Act
        IReadOnlyList<Observed> runs = await RunThreeAsync(fault);

        // Assert
        AssertJapaneseOnlyRuns(runs, "Pairs segment Fallback (EnglishFailed).");
    }

    /// <summary>
    /// Budget before the choice: a pairs budget that ends while the pairs executor is still reading its programme window gives pairs
    /// <c>omitted</c>, <c>budget_exhausted</c>; a running order built with a news result airs the news, then the free pairs as fill.
    /// </summary>
    [Fact]
    public async Task RunAsync_PairsBudgetEndsBeforeTheChoice_AirsThePairsAsFillAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(values => values[ProgrammeSettings.PairsBudgetKey] = "00:00:31");
        await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_five);
        FakeWorkflowContext held = new(ProgrammeRig.Window()) { HoldReads = true };
        SegmentResult news = new(SegmentKind.News, SegmentStatus.Ready, null, [new SegmentEntry(EntryKind.NewsItem, new string('a', 64), 4, "The hall opens.", "Example Wire", ["a"])]);
        Task<SegmentResult> pairsRun = rig.Create<PairsExecutor>("pairs").HandleAsync(news, held, TestContext.Current.CancellationToken).AsTask();
        await held.ReadStarted.WaitAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromSeconds(31));
        SegmentResult pairs = await pairsRun.WaitAsync(TestContext.Current.CancellationToken);

        // Act
        ProgrammeOutcome outcome = await rig.RunningOrderAsync(news, pairs, new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []));

        // Assert
        Assert.Equal((SegmentStatus.Omitted, (SegmentReason?)SegmentReason.BudgetExhausted), (pairs.Status, pairs.Reason));
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken))!;
        EntryKind[] pairKinds = [.. Enumerable.Repeat(new[] { EntryKind.PairJapanese, EntryKind.PairEnglish }, 5).SelectMany(k => k)];
        Assert.Equal([EntryKind.Ident, EntryKind.NewsItem, EntryKind.Link, .. pairKinds, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
        Assert.All(order.Entries, e => Assert.Equal(e.Unit == 2, e.Fill));
    }

    /// <summary>The outcome is written; the pairs executor emitted one omitted result; the order holds the news and no pair entry.</summary>
    private static async Task AssertNewsWithoutPairsAsync(ProgrammeRig rig, ProgrammeOutcome outcome)
    {
        Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), outcome);
        Assert.Equal(["Pairs segment Omitted (PoolUnavailable)."], rig.Host.Logs.Messages.Where(m => m.StartsWith(PairsSegmentLine, StringComparison.Ordinal)));
        Assert.DoesNotContain(rig.Host.Logs.Messages, m => m.StartsWith(ErrorEventLine, StringComparison.Ordinal));
        RunningOrder order = (await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken).ConfigureAwait(false))!;
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.SignOff], order.Entries.Select(e => e.Kind));
    }

    /// <summary>
    /// Each run is written with one pairs line of the given text, no error event, and the ident, the pairs link, 5 Japanese clips and
    /// the sign-off.
    /// </summary>
    private static void AssertJapaneseOnlyRuns(IReadOnlyList<Observed> runs, string pairsLine)
    {
        Assert.Equal(Runs, runs.Count);
        Assert.All(runs, run =>
        {
            Assert.Equal(ProgrammeOutcome.Written("2026-12-15"), run.Outcome);
            Assert.Equal([pairsLine], run.PairsLines);
            Assert.Equal(0, run.ErrorEventLines);
            Assert.Equal([EntryKind.Ident, EntryKind.Link, .. Enumerable.Repeat(EntryKind.PairJapanese, 5), EntryKind.SignOff], run.Kinds);
        });
    }

    /// <summary>
    /// Runs <see cref="Runs"/> preparations, each in a new rig with the 5-pair pool, no news item and the given speech fault;
    /// <paramref name="run"/> runs one preparation, by default <see cref="ProgrammeRig.RunAsync"/>.
    /// </summary>
    private static async Task<IReadOnlyList<Observed>> RunThreeAsync(Exception? fault = null, Action<IDictionary<string, string?>>? adjust = null, Func<ProgrammeRig, Task<ProgrammeOutcome>>? run = null)
    {
        List<Observed> runs = [];
        for (int i = 1; i <= Runs; i++)
        {
            using ProgrammeRig rig = await ProgrammeRig.StartAsync(adjust, speechFault: fault).ConfigureAwait(false);
            await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_five).ConfigureAwait(false);
            ProgrammeOutcome outcome = await (run ?? (r => r.RunAsync()))(rig).ConfigureAwait(false);
            RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken).ConfigureAwait(false);
            runs.Add(new Observed(
                outcome,
                [.. rig.Host.Logs.Messages.Where(m => m.StartsWith(PairsSegmentLine, StringComparison.Ordinal))],
                rig.Host.Logs.Messages.Count(m => m.StartsWith(ErrorEventLine, StringComparison.Ordinal)),
                [.. order?.Entries.Select(e => e.Kind) ?? []]));
        }

        return runs;
    }

    /// <summary>What one preparation produced.</summary>
    private sealed record Observed(ProgrammeOutcome Outcome, IReadOnlyList<string> PairsLines, int ErrorEventLines, IReadOnlyList<EntryKind> Kinds);
}
