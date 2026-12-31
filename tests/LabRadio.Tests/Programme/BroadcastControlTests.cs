// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Personas;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>
/// Tests for the pause of the broadcast: what it lets end, what it keeps from starting, and how the broadcast goes on after it. The blocks of
/// the playout tests start at 07:00 and 08:00, the last one ends at 22:00, unless a test names one block for the day.
/// </summary>
public sealed class BroadcastControlTests
{
    private const string SecondId = "2026-12-15T0800";
    private const string RunId = "2026-12-15.1";
    private static readonly TimeSpan s_gap = TimeSpan.FromMilliseconds(500);
    private static readonly DateTimeOffset s_second = PlayoutRig.StartAt.AddHours(1);
    private static readonly DateTimeOffset s_end = PlayoutRig.StartAt.AddHours(15);

    /// <summary>
    /// Work that began before a pause goes on and is named until it ends; none of any kind begins in the pause, and each can after it.
    /// </summary>
    /// <param name="kind">The kind of the work, as a number.</param>
    [Theory]
    [InlineData((int)BroadcastWork.Entry)]
    [InlineData((int)BroadcastWork.Preparation)]
    [InlineData((int)BroadcastWork.Download)]
    [Skill("pause_broadcast", typeof(BroadcastControl))]
    public async Task PauseAsync_WorkGoesOn_NamesItUntilItEndsAsync(int kind)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        BroadcastWork work = (BroadcastWork)kind;
        BroadcastWork[] kinds = [BroadcastWork.Download, BroadcastWork.Entry, BroadcastWork.Preparation];
        Assert.True(rig.Control.TryBegin(work));

        // Act
        PausedBroadcast during = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        bool[] beganInThePause = [.. kinds.Select(rig.Control.TryBegin)];
        rig.Control.End(work);
        PausedBroadcast after = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        BroadcastState? resumed = await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        bool[] beganAfterIt = [.. kinds.Select(rig.Control.TryBegin)];

        // Assert
        Assert.Equal((BroadcastState.Pausing, PlayoutRig.StartAt), (during.Broadcast, during.Since));
        Assert.Equal([work], during.Running);
        Assert.Equal([false, false, false], beganInThePause);
        Assert.Equal((BroadcastState.Paused, PlayoutRig.StartAt), (after.Broadcast, after.Since));
        Assert.Empty(after.Running);
        Assert.Equal(BroadcastState.OnAir, resumed);
        Assert.Equal([true, true, true], beganAfterIt);
    }

    /// <summary>A turn of the stock does not begin beside a preparation, but it does beside an entry; a preparation begins beside a turn of the stock.</summary>
    [Fact]
    public void TryBegin_StockAndPreparation_OnlyThePreparationBeginsBesideTheOther()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        Assert.True(rig.Control.TryBegin(BroadcastWork.Entry));
        Assert.True(rig.Control.TryBegin(BroadcastWork.Preparation));

        // Act
        bool besideAPreparation = rig.Control.TryBegin(BroadcastWork.Download);
        rig.Control.End(BroadcastWork.Preparation);
        bool besideAnEntry = rig.Control.TryBegin(BroadcastWork.Download);
        bool preparationBesideIt = rig.Control.TryBegin(BroadcastWork.Preparation);

        // Assert
        Assert.Equal([false, true, true], [besideAPreparation, besideAnEntry, preparationBesideIt]);
    }

    /// <summary>Each kind of work is named once and in one order, whatever began first and however often.</summary>
    [Fact]
    public async Task PauseAsync_SeveralPiecesOfWork_NamesEachKindOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        foreach (BroadcastWork kind in new[] { BroadcastWork.Download, BroadcastWork.Preparation, BroadcastWork.Entry, BroadcastWork.Preparation })
        {
            Assert.True(rig.Control.TryBegin(kind));
        }

        // Act
        PausedBroadcast all = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Control.End(BroadcastWork.Preparation);
        rig.Control.End(BroadcastWork.Entry);
        PausedBroadcast rest = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([BroadcastWork.Entry, BroadcastWork.Preparation, BroadcastWork.Download], all.Running);
        Assert.Equal([BroadcastWork.Preparation, BroadcastWork.Download], rest.Running);
    }

    /// <summary>
    /// A pause and the start of work at the same moment, many times: work that began is in the reply of the pause, and with nothing in the
    /// reply nothing began.
    /// </summary>
    [Fact]
    public async Task PauseAsync_WorkBeginsAtTheSameMoment_IsNamedOrDoesNotBeginAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        for (int round = 0; round < 200; round++)
        {
            // Act
            using Barrier together = new(2);
            Task<bool> work = Task.Run(() =>
            {
                together.SignalAndWait(TestContext.Current.CancellationToken);
                return rig.Control.TryBegin(BroadcastWork.Entry);
            });
            Task<PausedBroadcast> pause = Task.Run(() =>
            {
                together.SignalAndWait(TestContext.Current.CancellationToken);
                return rig.Control.PauseAsync(TestContext.Current.CancellationToken);
            });
            bool began = await work.ConfigureAwait(true);
            PausedBroadcast reply = await pause.ConfigureAwait(true);

            // Assert
            Assert.Equal(began, reply.Running.Count == 1);
            if (began)
            {
                rig.Control.End(BroadcastWork.Entry);
            }

            await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// A pause during each play of a block, held there: the probe of the sink, the ident, an entry inside a unit and the last one. That play
    /// ends <c>played</c> and no other one starts. After the resume the block goes on with the entries that have not ended, so each one plays
    /// once.
    /// </summary>
    /// <param name="playsBefore">The plays before the held one; the first play is the probe.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task Pause_WhileAPlayIsHeld_StartsNoOtherUntilTheResumeAsync(int playsBefore)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_end));
        rig.Scripted.Script([.. Enumerable.Repeat(ScriptedResult.Played, playsBefore), ScriptedResult.Held]);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken));

        // Act
        PausedBroadcast during = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_end);
        PausedBroadcast after = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        int playsInThePause = rig.Scripted.Plays.Count;
        AsRunOutcome?[] endedInThePause = [.. rig.Records().Select(r => r.Outcome)];

        // The sign-off, the last play, airs in the last minute of the block.
        rig.Time.Advance(playsBefore == 7 ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(30));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([BroadcastWork.Entry], during.Running);
        Assert.Equal(BroadcastState.Paused, after.Broadcast);
        Assert.Equal(playsBefore + 1, playsInThePause);
        Assert.Equal(Enumerable.Repeat<AsRunOutcome?>(AsRunOutcome.Played, playsBefore), endedInThePause);
        Assert.Equal(
            Enumerable.Range(0, 7).SelectMany(i => new (int?, AsRunEvent, AsRunOutcome?)[] { (i, AsRunEvent.Started, null), (i, AsRunEvent.Ended, AsRunOutcome.Played) }),
            rig.AllRecords().Where(r => r.Event != AsRunEvent.Silence).Select(r => (r.EntryIndex, r.Event, r.Outcome)));
        Assert.All(rig.AllRecords().Where(r => r.Event != AsRunEvent.Silence).Skip(2 * playsBefore), r => Assert.True(r.At >= PlayoutRig.StartAt.AddMinutes(30)));
    }

    /// <summary>
    /// An entry begins before the sink command of the mute that comes before it: a pause during that command names the entry, which still
    /// plays, and nothing follows it.
    /// </summary>
    [Fact]
    public async Task Pause_WhileTheMuteBeforeAPlayIsHeld_NamesTheEntryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_end));
        rig.Scripted.Script(ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.HoldSinkCalls();
        rig.Scripted.ReleaseHeld();
        await rig.Scripted.WaitForHeldSinkCallAsync(TestContext.Current.CancellationToken);

        // Act
        PausedBroadcast during = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseSinkCalls();
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([BroadcastWork.Entry], during.Running);
        Assert.Equal([(0, AsRunOutcome.Played)], rig.Records().Select(r => (r.EntryIndex!.Value, r.Outcome!.Value)));
    }

    /// <summary>In the gap after an entry nothing of the broadcast runs, so a pause there is complete at once and no entry follows the gap.</summary>
    [Fact]
    public async Task Pause_InTheGapAfterAnEntry_IsCompleteAtOnceAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_end));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);

        // Act
        PausedBroadcast during = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(s_gap);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(BroadcastState.Paused, during.Broadcast);
        Assert.Equal(2, rig.Scripted.Plays.Count);
        Assert.Single(rig.Records());
    }

    /// <summary>A pause between two tries of a sink that does not answer ends the tries, and the resume starts them again.</summary>
    [Fact]
    public async Task Pause_BetweenTwoProbesOfTheSink_ProbesAgainAfterTheResumeAsync()
    {
        // Arrange
        TimeSpan interval = TimeSpan.FromSeconds(30);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_end));
        rig.Scripted.Script(ScriptedResult.Failed);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(interval, TestContext.Current.CancellationToken);

        // Act
        PausedBroadcast during = await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(interval);
        await rig.AdvanceUntilIdleAsync(s_end);
        int playsInThePause = rig.Scripted.Plays.Count;
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(BroadcastState.Paused, during.Broadcast);
        Assert.Equal(1, playsInThePause);
        Assert.Equal(7, rig.Records().Count(r => r.Outcome == AsRunOutcome.Played));
    }

    /// <summary>
    /// A pause while a block waits for its start: playout lets the block go, its start passes in silence, and the resume late in the block
    /// airs what still fits with the margin of each entry: 42 s before its end not the last item. The next block starts on time: less than a
    /// minute early, because this one has nothing more to play.
    /// </summary>
    [Fact]
    public async Task Resume_LateInABlock_AirsWhatStillFitsAndTheNextBlockOnTimeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddMinutes(-10), SetTwoBlocks);
        RunningOrder order = PlayoutRig.Order(s_second);
        await rig.WriteAsync(order with { Entries = [.. order.Entries.SkipLast(1)] });
        await rig.WriteAsync(PlayoutRig.Order(s_end) with { ProgrammeId = SecondId, StartAt = s_second });
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken);

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(70), TestContext.Current.CancellationToken);
        PlayingBlock? current = rig.Player.Current;
        rig.Time.Advance(s_second.AddSeconds(-42) - rig.Time.GetUtcNow());
        int playsInThePause = rig.Scripted.Plays.Count;
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(current);
        Assert.Equal(0, playsInThePause);
        Assert.Equal(
            [(0, null), (1, null), (2, null), (3, null), (4, null), (5, AsRunReason.HardOut)],
            rig.Records().Select(r => (r.EntryIndex!.Value, r.Reason)));
        Assert.InRange(rig.AllRecords(SecondId)[0].At, rig.Records()[^1].At, s_second);
        Assert.All(rig.Records(SecondId), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A block whose end comes in the pause gets the reason <c>paused</c> at its end, in the pause: for its open entries when it had begun,
    /// else for itself. The next block starts on time after the resume.
    /// </summary>
    /// <param name="begun">Whether the ident had played before the pause.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pause_BlockEndsInIt_GetsPausedAsync(bool begun)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddMinutes(-10), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(s_second));
        await rig.WriteAsync(PlayoutRig.Order(s_end) with { ProgrammeId = SecondId, StartAt = s_second.AddMinutes(5) });
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken);
        if (begun)
        {
            rig.Time.Advance(TimeSpan.FromMinutes(10));
            await rig.Time.WaitForTimerAsync(s_gap, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(begun ? s_gap : TimeSpan.Zero);
        await rig.AdvanceUntilIdleAsync(s_second);
        rig.Time.Advance(TimeSpan.FromMilliseconds(Math.Ceiling((s_second - rig.Time.GetUtcNow()).TotalMilliseconds)));
        await rig.AdvanceUntilIdleAsync(s_end);
        (int?, AsRunOutcome?, AsRunReason?)[] atTheEnd = [.. rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason))];
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            begun
                ? [(0, AsRunOutcome.Played, null), .. Enumerable.Range(1, 6).Select(i => ((int?)i, (AsRunOutcome?)AsRunOutcome.Skipped, (AsRunReason?)AsRunReason.Paused))]
                : [(null, AsRunOutcome.Skipped, AsRunReason.Paused)],
            atTheEnd);
        Assert.Equal(atTheEnd.Length, rig.Records().Count);
        Assert.All(rig.Records(SecondId), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A start of the host in a pause airs nothing. A block that passed while the host was off gets <c>paused</c> when its end came in the
    /// pause, and <c>hard_out</c> when it had passed before.
    /// </summary>
    /// <param name="since">The start of the pause.</param>
    /// <param name="expected">The reason.</param>
    [Theory]
    [InlineData("07:59:59", "paused")]
    [InlineData("08:00:00", "hard_out")]
    [InlineData("08:10:00", "hard_out")]
    public async Task Restart_InAPause_ClosesABlockThatHasPassedAsync(string since, string expected)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_second.AddMinutes(30), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(s_second));
        await rig.WriteAsync(PlayoutRig.Order(s_end) with { ProgrammeId = SecondId, StartAt = s_second });
        string file = Path.Combine(rig.StateRoot, "playout", "pause.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "{\"since\":\"2026-12-15T" + since + "+00:00\"}", TestContext.Current.CancellationToken);

        // Act
        await rig.RunUntilIdleAsync(s_end);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(expected, RecordJson.NameOf(Assert.Single(rig.Records()).Reason!.Value));
        Assert.Empty(rig.AllRecords(SecondId));
        Assert.True(File.Exists(file));
    }

    /// <summary>
    /// The host ends while the ident plays in a pause, starts again in the pause, and the block passes: the ident is <c>interrupted</c>, and the
    /// entries after it get <c>paused</c>, because the pause kept them off the air. After an ident that had ended without playing they get
    /// <c>ident_unavailable</c>, as without a pause.
    /// </summary>
    /// <param name="failed">Whether the ident had ended <c>failed</c> before the host ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restart_InAPauseAfterTheIdentBegan_GivesTheEntriesAfterItTheirReasonAsync(bool failed)
    {
        // Arrange
        using PlayoutRig first = PlayoutRig.Create(PlayoutRig.StartAt, SetTwoBlocks);
        RunningOrder order = PlayoutRig.Order(s_second);
        await first.WriteAsync(order);
        await first.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);
        if (failed)
        {
            await first.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Failed, AsRunReason.PlayerFailed, TestContext.Current.CancellationToken);
        }

        await first.Control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        using PlayoutRig rig = first.Restart(PlayoutRig.StartAt.AddMinutes(30));
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_second);
        rig.Time.Advance(TimeSpan.FromMinutes(30));
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        (AsRunOutcome Outcome, AsRunReason? Reason) ident = failed ? (AsRunOutcome.Failed, AsRunReason.PlayerFailed) : (AsRunOutcome.Interrupted, null);
        AsRunReason later = failed ? AsRunReason.IdentUnavailable : AsRunReason.Paused;
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(
            [(0, ident.Outcome, ident.Reason), .. Enumerable.Range(1, 6).Select(i => ((int?)i, (AsRunOutcome?)AsRunOutcome.Skipped, (AsRunReason?)later))],
            rig.Records().Select(r => (r.EntryIndex, r.Outcome, r.Reason)));
    }

    /// <summary>
    /// A block whose end comes while a development run plays in the pause gets <c>paused</c> after the run, and the block after it goes on at the
    /// resume with a gap that the run took.
    /// </summary>
    [Fact]
    public async Task Pause_BlockEndsDuringADevelopmentRun_GetsPausedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(s_second.AddMinutes(-1), SetTwoBlocks);
        await rig.WriteAsync(PlayoutRig.Order(s_second));
        await rig.WriteAsync(PlayoutRig.Order(s_end) with { ProgrammeId = SecondId, StartAt = s_second });
        await rig.WriteAsync(PlayoutRig.Order(s_second.AddMinutes(9)) with { ProgrammeId = RunId, StartAt = s_second.AddMinutes(-1) });
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId, s_second.AddMinutes(-1), TimeSpan.FromMinutes(10)));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(2));
        rig.Scripted.ReleaseHeld();
        await rig.AdvanceUntilIdleAsync(s_end);
        bool runIsOver = rig.Control.DevelopmentRun is null;
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        await rig.AdvanceUntilIdleAsync(s_end);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(runIsOver);
        Assert.Equal(7, rig.Records(RunId).Count(r => r.Outcome == AsRunOutcome.Played));
        Assert.Equal(AsRunReason.Paused, Assert.Single(rig.Records()).Reason);
        Assert.Equal(7, rig.Records(SecondId).Count(r => r.Outcome == AsRunOutcome.Played));
        Assert.True(rig.AllRecords(SecondId)[0].At >= rig.Records(RunId)[^1].At);
    }

    /// <summary>
    /// The last pause is known after its end, so a block that ended in it is still told from one that ended before or after it. A moment still to
    /// come is in no pause.
    /// </summary>
    [Fact]
    public async Task WasPausedAt_AroundAPause_TellsItsTimeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        DateTimeOffset[] instants = [PlayoutRig.StartAt, PlayoutRig.StartAt.AddMinutes(1), PlayoutRig.StartAt.AddMinutes(10), PlayoutRig.StartAt.AddMinutes(11)];
        bool[] before = [.. instants.Select(rig.Control.WasPausedAt)];

        // Act
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        bool[] during = [.. instants.Select(rig.Control.WasPausedAt)];
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        bool[] after = [.. instants.Select(rig.Control.WasPausedAt)];

        // Assert
        Assert.Equal([false, false, false, false], before);
        Assert.Equal([false, true, false, false], during);
        Assert.Equal([false, true, true, false], after);
    }

    /// <summary>A development run plays in the pause, so a block of it that passed before it could air gets <c>hard_out</c>, as without a pause.</summary>
    [Fact]
    public async Task Pause_BlockOfADevelopmentRunHasPassed_GetsHardOutAsync()
    {
        // Arrange
        TimeSpan length = TimeSpan.FromMinutes(10);
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(PlayoutRig.StartAt + length) with { ProgrammeId = RunId });
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId, PlayoutRig.StartAt, length));
        rig.Time.Advance(length);

        // Act
        await rig.RunUntilIdleAsync(s_end);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal(AsRunReason.HardOut, Assert.Single(rig.Records(RunId)).Reason);
        Assert.Null(rig.Control.DevelopmentRun);
    }

    /// <summary>
    /// In a pause the preparations that are due wait. One whose block ends in it is never started and gets <c>paused</c>; the next one starts
    /// at the resume.
    /// </summary>
    [Fact]
    public async Task Pause_PreparationsAreDue_StartAtTheResumeOrGetPausedAsync()
    {
        // Arrange
        HeldRuns runs = new();
        using ProgrammeRig rig = await StartSchedulerAsync(PlayoutRig.StartAt.AddMinutes(-20), runs, "07:00", "08:00", "09:00");
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken);
        await control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        await WaitsAsync(rig, PlayoutRig.ProgrammeId);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(75));
        await WaitsAsync(rig, SecondId);
        await BothWaitAsync();
        control.Signal();
        await BothWaitAsync();
        IReadOnlyList<string> startedInThePause = runs.Started;

        // The run of the first block writes its record beside the wait of the next one.
        await Eventually.HoldsAsync(() => Records(rig, PlayoutRig.ProgrammeId).Count > 0);
        AsRunEntry[] first = [.. Records(rig, PlayoutRig.ProgrammeId)];
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);

        // Assert
        Assert.Empty(startedInThePause);
        AsRunEntry record = Assert.Single(first);
        Assert.Equal((EntryKind.Programme, AsRunOutcome.Skipped, AsRunReason.Paused, PlayoutRig.StartAt, s_second), (record.Kind, record.Outcome!.Value, record.Reason!.Value, record.ScheduledAt, record.At));
        Assert.Equal([SecondId], runs.Started);
        Assert.Single(rig.Host.Logs.Messages, m => m.StartsWith("The broadcast is paused; the preparation of " + SecondId, StringComparison.Ordinal));

        // The scheduler and playout, which has nothing to air, both wait until the end of the block.
        async Task BothWaitAsync()
        {
            await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(1), TestContext.Current.CancellationToken).ConfigureAwait(false);
            await rig.Time.WaitForTimerAsync(TimeSpan.FromHours(1), TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The end of a block whose preparation never began ends no other one: a preparation that is slow to stop at its time limit is still
    /// named.
    /// </summary>
    [Fact]
    public async Task Pause_BlockEndsWhileAnotherPreparationRuns_StillNamesItAsync()
    {
        // Arrange
        HeldRuns runs = new() { HoldsCancelled = true };
        using ProgrammeRig rig = await StartSchedulerAsync(PlayoutRig.StartAt.AddMinutes(12), runs, "07:00", "07:30", "07:40");
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await Eventually.HoldsAsync(() => runs.Started.Count == 1);
        await rig.Time.WaitForTimerAsync(TimeSpan.FromMinutes(3), TestContext.Current.CancellationToken);
        await control.PauseAsync(TestContext.Current.CancellationToken);

        // Act
        rig.Time.Advance(TimeSpan.FromMinutes(3));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(25));
        await WaitsAsync(rig, "2026-12-15T0740");
        PausedBroadcast during = await control.PauseAsync(TestContext.Current.CancellationToken);
        runs.End(PlayoutRig.ProgrammeId);

        // Assert
        Assert.Equal([PlayoutRig.ProgrammeId], runs.Started);
        Assert.Equal(AsRunReason.Paused, Assert.Single(Records(rig, "2026-12-15T0730")).Reason);
        Assert.Equal([BroadcastWork.Preparation], during.Running);
    }

    /// <summary>
    /// A pause while two preparations run and a third one waits for a place: the two go on, and the place that one of them gives back starts
    /// nothing until the resume.
    /// </summary>
    [Fact]
    public async Task Pause_ThirdPreparationWaitsForAPlace_StartsAtTheResumeAsync()
    {
        // Arrange
        HeldRuns runs = new();
        string[] ids = ["2026-12-15T0700", "2026-12-15T0730", "2026-12-15T0740"];
        using ProgrammeRig rig = await StartSchedulerAsync(PlayoutRig.StartAt.AddMinutes(12), runs, "07:00", "07:30", "07:40");
        BroadcastControl control = rig.Services.GetRequiredService<BroadcastControl>();
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(3));
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromMinutes(10));
        await Eventually.HoldsAsync(() => runs.Started.Count == 2 && rig.Host.Logs.Messages.Contains($"Two preparations run; that of {ids[2]} waits until one has ended."));

        // Act
        PausedBroadcast during = await control.PauseAsync(TestContext.Current.CancellationToken);
        runs.End(ids[0]);
        await WaitsAsync(rig, ids[2]);
        PausedBroadcast oneIsLeft = await control.PauseAsync(TestContext.Current.CancellationToken);
        runs.End(ids[1]);
        await Eventually.HoldsAsync(() => control.PauseAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult().Running.Count == 0);
        IReadOnlyList<string> startedInThePause = runs.Started;
        await control.ResumeAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => runs.Started.Count == 3);

        // Assert
        Assert.Equal([BroadcastWork.Preparation], during.Running);
        Assert.Equal([BroadcastWork.Preparation], oneIsLeft.Running);
        Assert.Equal(ids[..2], startedInThePause.Order(StringComparer.Ordinal));
        Assert.Equal(ids[2], runs.Started[2]);
        Assert.Empty(runs.Cancelled);
    }

    /// <summary>
    /// A development run starts with a pause and no work of the broadcast beside it, or with an empty timetable; else nothing is planned or
    /// stored. No work of the broadcast begins in a pause or beside a run.
    /// </summary>
    /// <param name="state">The state of the broadcast.</param>
    /// <param name="starts">Whether the run starts.</param>
    [Theory]
    [InlineData("on air", false)]
    [InlineData("pausing", false)]
    [InlineData("paused", true)]
    [InlineData("run", false)]
    [InlineData("empty timetable", true)]
    public async Task TryStartRunAsync_StateOfTheBroadcast_DecidesAsync(string state, bool starts)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt, state == "empty timetable" ? values => PlayoutRig.SetBlocks(values, "22:00") : null);
        if (state == "pausing")
        {
            Assert.True(rig.Control.TryBegin(BroadcastWork.Download));
        }

        if (state is "pausing" or "paused")
        {
            await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        }

        if (state == "run")
        {
            await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run("2026-12-15.7"));
        }

        // Act
        bool planned = false;
        DevelopmentRun? run = await rig.Control.TryStartRunAsync(
            () =>
            {
                planned = true;
                return Task.FromResult(PlayoutRig.Run(RunId));
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((starts, starts), (run is not null, planned));
        Assert.Equal(starts ? RunId : state == "run" ? "2026-12-15.7" : null, rig.Control.DevelopmentRun?.Blocks[0].Id);
        Assert.Equal(starts || state == "run", File.Exists(rig.Paths.DevelopmentRun));
        Assert.Equal(state == "on air", rig.Control.TryBegin(BroadcastWork.Entry));
    }

    /// <summary>
    /// While one run is planned, here held there, another one and a resume wait for it; then the other one is refused without a plan of its
    /// own, and the resume as busy.
    /// </summary>
    [Fact]
    public async Task TryStartRunAsync_OtherRequestsWhileItIsPlanned_AreBusyAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.Control.PauseAsync(TestContext.Current.CancellationToken);
        TaskCompletionSource<DevelopmentRun> plan = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DevelopmentRun?> first = rig.Control.TryStartRunAsync(() => plan.Task, TestContext.Current.CancellationToken);

        // Act
        Task<DevelopmentRun?> second = rig.Control.TryStartRunAsync(() => throw new InvalidOperationException("Planned twice."), TestContext.Current.CancellationToken);
        Task<BroadcastState?> resume = rig.Control.ResumeAsync(TestContext.Current.CancellationToken);
        bool waited = !second.IsCompleted && !resume.IsCompleted;
        plan.SetResult(PlayoutRig.Run(RunId));

        // Assert
        Assert.Equal(RunId, (await first.ConfigureAwait(true))?.Blocks[0].Id);
        Assert.True(waited);
        Assert.Null(await second.ConfigureAwait(true));
        Assert.Null(await resume.ConfigureAwait(true));
        Assert.True(File.Exists(rig.Paths.Pause));
    }

    /// <summary>The run ends with its last block, whichever ends first, and a block that ends twice changes nothing of the next run.</summary>
    [Fact]
    public async Task EndRunBlock_EachBlockHasEnded_EndsTheRunAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        DevelopmentRun two = PlayoutRig.Run(RunId) with
        {
            Blocks = [new RunBlock(RunId, PlayoutRig.StartAt, s_second), new RunBlock("2026-12-15.2", s_second, s_second.AddHours(1))],
        };
        await PlayoutRig.StartRunAsync(rig.Control, two);
        string[] first = [.. rig.Control.MayAir(PlayoutRig.StartAt).Select(b => b.Id)];

        // Act
        rig.Control.EndRunBlock("2026-12-15.2");
        string[] rest = [.. rig.Control.MayAir(PlayoutRig.StartAt).Select(b => b.Id)];
        bool on = rig.Control.DevelopmentRun is not null && File.Exists(rig.Paths.DevelopmentRun);
        rig.Control.EndRunBlock(RunId);
        bool over = rig.Control.DevelopmentRun is null && !File.Exists(rig.Paths.DevelopmentRun);
        await PlayoutRig.StartRunAsync(rig.Control, two with { Blocks = [two.Blocks[0] with { Id = "2026-12-15.3" }, two.Blocks[1] with { Id = "2026-12-15.4" }] });
        Task atTheFirstEnd = rig.Control.Changed;
        rig.Control.EndRunBlock("2026-12-15.3");
        Task later = rig.Control.Changed;
        rig.Control.EndRunBlock("2026-12-15.3");
        rig.Control.EndRunBlock(RunId);
        bool[] changes = [atTheFirstEnd.IsCompleted, later.IsCompleted];
        DevelopmentRun? next = rig.Control.DevelopmentRun;
        string[] left = [.. rig.Control.MayAir(PlayoutRig.StartAt).Select(b => b.Id)];
        rig.Control.EndRunBlock("2026-12-15.4");

        // Assert
        Assert.Equal([RunId, "2026-12-15.2"], first);
        Assert.Equal([RunId], rest);
        Assert.Equal((true, true), (on, over));
        Assert.Equal([true, false], changes);
        Assert.Equal("2026-12-15.3", next?.Blocks[0].Id);
        Assert.Equal(["2026-12-15.4"], left);
        Assert.Null(rig.Control.DevelopmentRun);
        Assert.False(File.Exists(rig.Paths.DevelopmentRun));
    }

    private static void SetTwoBlocks(Dictionary<string, string?> values) => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00");

    /// <summary>Starts a host with the scheduler, blocks from the given starts and held preparations.</summary>
    private static Task<ProgrammeRig> StartSchedulerAsync(DateTimeOffset now, HeldRuns runs, params string[] starts) =>
        ProgrammeRig.StartAsync(
            values =>
            {
                DirectorTestHost.MakePodcastShowLasting(values);
                PlayoutRig.SetBlocks(values, "22:00", starts);
            },
            b =>
            {
                runs.Register(b.Services);
                b.Services.AddPreparationScheduler();
            },
            now);

    /// <summary>Waits until the scheduler has found that a preparation is due and the broadcast is paused.</summary>
    private static Task WaitsAsync(ProgrammeRig rig, string blockId) =>
        Eventually.HoldsAsync(() => rig.Host.Logs.Messages.Contains("The broadcast is paused; the preparation of " + blockId + " waits for the resume."));

    private static IReadOnlyList<AsRunEntry> Records(ProgrammeRig rig, string programmeId) => rig.Services.GetRequiredService<AsRunIndex>().RecordsOf(programmeId);
}
