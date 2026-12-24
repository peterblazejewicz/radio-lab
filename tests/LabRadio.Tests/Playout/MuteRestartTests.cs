// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Mute across a restart of the director host: start-up applies the mute file to the sink before playout goes on, and the M1 restart
/// rules apply unchanged to entries played with mute on.
/// </summary>
public sealed class MuteRestartTests
{
    private const string EarlierProgrammeId = "2026-12-14";
    private const string MutedProgrammeFile = """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""";
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>
    /// Mute on and a host stop while the programme holds the gate: the file stays, and after the restart mute is on for the same
    /// programme with its file, the first sink call is a mute before any player call, the only unmute comes after the last entry, and no
    /// entry with a record plays again. An earlier programme that has nothing left to air changes none of this and gets no record.
    /// </summary>
    /// <param name="earlier">
    /// The earlier programme in the state root: <c>none</c>, <c>every_entry</c> (each entry ended) or <c>order_not_json</c> (with the
    /// <c>started</c> record of one entry).
    /// </param>
    [Theory]
    [InlineData("none")]
    [InlineData("every_entry")]
    [InlineData("order_not_json")]
    public async Task StartAsync_MuteOnAcrossARestart_StaysOnForTheSameProgrammeAsync(string earlier)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        RunningOrder earlierOrder = order with
        {
            ProgrammeId = EarlierProgrammeId,
            StartAt = order.StartAt - TimeSpan.FromDays(1),
            HardOutAt = order.HardOutAt - TimeSpan.FromDays(1),
        };
        if (earlier == "every_entry")
        {
            await WritePlayedAsync(rig, earlierOrder, order.Entries.Count);
        }
        else if (earlier == "order_not_json")
        {
            await rig.WriteUnreadableOrderAsync(EarlierProgrammeId);
            await rig.Log.RecordStartedAsync(earlierOrder, earlierOrder.Entries[0], TestContext.Current.CancellationToken);
        }

        int earlierRecords = rig.AllRecords(EarlierProgrammeId).Count;
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken));
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);
        bool fileAfterStop = File.Exists(rig.Paths.Mute);
        using PlayoutRig after = rig.Restart(rig.Time.GetUtcNow());
        after.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held);

        // Act
        await after.Service.StartAsync(TestContext.Current.CancellationToken);
        await after.Time.AdvanceTimersUntilAsync(after.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken));
        MuteState stateAfterRestart = after.Mute.State;
        bool fileAfterRestart = File.Exists(after.Paths.Mute);
        after.Scripted.ReleaseHeld();
        await after.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => after.Records().Count == 7));
        await after.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(fileAfterStop);
        Assert.Equal((true, PlayoutRig.ProgrammeId), (stateAfterRestart.On, stateAfterRestart.ProgrammeId));
        Assert.True(fileAfterRestart);

        // Muted at start-up, before the probe and before each of the two entries left; unmuted after the last one.
        Assert.Equal([(true, 0), (true, 0), (true, 1), (true, 2), (false, 3)], after.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.Equal([after.AudioOf(order.Entries[5]), after.AudioOf(order.Entries[6])], after.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([(5, AsRunOutcome.Played), (6, AsRunOutcome.Played)], after.Records().Skip(5).Select(r => (r.EntryIndex, r.Outcome)));
        Assert.Equal(earlierRecords, after.AllRecords(EarlierProgrammeId).Count);
    }

    /// <summary>
    /// Start-up with no mute file, or with the file of a programme that has a programme-level record, also beside a running order that
    /// is not JSON, or a record for every entry, makes one sink unmute call and leaves mute off with no file; the programme gate can be
    /// taken.
    /// </summary>
    /// <param name="seed">What the earlier run left: <c>none</c>, <c>programme_level</c>, <c>programme_level_order_not_json</c> or <c>every_entry</c>.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("programme_level")]
    [InlineData("programme_level_order_not_json")]
    [InlineData("every_entry")]
    public async Task StartAsync_NoFileOrEndedProgramme_UnmutesTheSinkAndStaysOffAsync(string seed)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        if (seed is "programme_level" or "programme_level_order_not_json")
        {
            await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
            if (seed == "programme_level_order_not_json")
            {
                await rig.WriteUnreadableOrderAsync();
            }
        }
        else if (seed == "every_entry")
        {
            await WritePlayedAsync(rig, order, order.Entries.Count);
        }

        if (seed != "none")
        {
            await WriteMuteFileAsync(rig, MutedProgrammeFile);
        }

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A muted programme that has not ended when the host starts, and that start-up ends without a play: its mute is on at first and
    /// ends with the programme, so the sink is unmuted and the file is removed.
    /// </summary>
    /// <param name="seed">
    /// What the earlier run left: <c>last_entry_cut</c> (the last entry is content with only its <c>started</c> record),
    /// <c>hard_out_no_record</c>, <c>hard_out_some_records</c> or <c>order_not_json</c> (with no record).
    /// </param>
    [Theory]
    [InlineData("last_entry_cut")]
    [InlineData("hard_out_no_record")]
    [InlineData("hard_out_some_records")]
    [InlineData("order_not_json")]
    public async Task StartAsync_StartUpEndsTheMutedProgramme_EndsItsMuteAsync(string seed)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        RunningOrder pastHardOut = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        switch (seed)
        {
            case "last_entry_cut":
                RunningOrder order = PlayoutRig.Order(s_lateHardOut);
                RunningOrder endsWithAnItem = order with { Entries = [.. order.Entries.SkipLast(1)] };
                await WritePlayedAsync(rig, endsWithAnItem, played: 5);
                await rig.Log.RecordStartedAsync(endsWithAnItem, endsWithAnItem.Entries[5], TestContext.Current.CancellationToken);
                break;
            case "hard_out_no_record":
                await WritePlayedAsync(rig, pastHardOut, played: 0);
                break;
            case "hard_out_some_records":
                await WritePlayedAsync(rig, pastHardOut, played: 2);
                break;
            default:
                await rig.WriteUnreadableOrderAsync();
                break;
        }

        await WriteMuteFileAsync(rig, MutedProgrammeFile);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.Equal([true, false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.Empty(rig.Scripted.Plays);
    }

    /// <summary>
    /// A muted programme with a running order that is not JSON and the <c>started</c> record of one entry: start-up plays nothing and
    /// adds no record, so the programme has not ended and its mute stays on with its file.
    /// </summary>
    [Fact]
    public async Task StartAsync_RunningOrderNotJsonWithARecord_AddsNoRecordAndKeepsMuteOnAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteUnreadableOrderAsync();
        await rig.Log.RecordStartedAsync(order, order.Entries[0], TestContext.Current.CancellationToken);
        await WriteMuteFileAsync(rig, MutedProgrammeFile);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Gate.TakeAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(AsRunEvent.Started, Assert.Single(rig.AllRecords()).Event);
        Assert.Empty(rig.Scripted.Plays);
        Assert.Equal((true, PlayoutRig.ProgrammeId), (rig.Mute.State.On, rig.Mute.State.ProgrammeId));
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.Equal([true], rig.Scripted.SinkCalls.Select(c => c.Muted));
    }

    /// <summary>
    /// Mute on and a crash in the last entry, the sign-off: the programme has not ended, so start-up keeps mute on; playout then plays the
    /// sign-off again, muted, and the gate release after it ends mute.
    /// </summary>
    [Fact]
    public async Task StartUpAsync_LastEntryOnlyStarted_KeepsMuteOnUntilTheGateReleaseAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await WritePlayedAsync(rig, order, order.Entries.Count - 1);
        await rig.Log.RecordStartedAsync(order, order.Entries[^1], TestContext.Current.CancellationToken);
        await WriteMuteFileAsync(rig, MutedProgrammeFile);

        // Act
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
        MuteState afterStartUp = rig.Mute.State;
        await rig.AirAsync();
        bool onBeforeTheRelease = rig.Mute.State.On;
        rig.Gate.Release();
        await rig.Mute.WaitForGateWorkAsync();

        // Assert
        Assert.Equal((true, PlayoutRig.ProgrammeId), (afterStartUp.On, afterStartUp.ProgrammeId));
        Assert.True(onBeforeTheRelease);
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));

        // Muted at start-up, before the probe and before the repeated sign-off; unmuted after it.
        Assert.Equal([(true, 0), (true, 0), (true, 1), (false, 2)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.Equal(rig.AudioOf(order.Entries[^1]), rig.Scripted.Plays[1].Path);
    }

    /// <summary>
    /// An <c>unmute</c> whose file removal fails is marked not saved (the tool's <c>state_not_saved</c>) with one error line, and the
    /// file is gone after the next entry boundary.
    /// </summary>
    [Fact]
    public async Task UnmuteAsync_FileRemovalFails_IsNotSavedAndRemovesAtTheNextEntryAsync()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Held, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        MuteChange change;
        using (new FileStream(rig.Paths.Mute, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            change = await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);
        }

        bool fileAfterUnmute = File.Exists(rig.Paths.Mute);
        rig.Scripted.ReleaseHeld();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        bool fileAtNextEntry = File.Exists(rig.Paths.Mute);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.Equal(("unmuted", false), (change.Outcome, change.Saved));
        Assert.False(change.State.On);
        Assert.True(fileAfterUnmute);
        Assert.False(fileAtNextEntry);
        Assert.Single(rig.Errors.Messages);
    }

    /// <summary>A mute file that does not parse is off with exactly one error line, and start-up unmutes the sink.</summary>
    [Fact]
    public async Task StartAsync_UnparsableMuteFile_IsOffWithOneErrorLineAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await WriteMuteFileAsync(rig, "not json");

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(rig.Mute.State.On);
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([false], rig.Scripted.SinkCalls.Select(c => c.Muted));
    }

    /// <summary>
    /// A mute file whose programme has a running order that is not JSON: the programme has not ended, so start-up keeps mute on with its
    /// file and mutes the sink.
    /// </summary>
    [Fact]
    public async Task StartUpAsync_RunningOrderNotJson_KeepsMuteOnAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteUnreadableOrderAsync();
        await WriteMuteFileAsync(rig, MutedProgrammeFile);

        // Act
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((true, PlayoutRig.ProgrammeId), (rig.Mute.State.On, rig.Mute.State.ProgrammeId));
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.Equal([true], rig.Scripted.SinkCalls.Select(c => c.Muted));
    }

    /// <summary>A sink mute that fails at start-up gives one error line, and the re-apply before the next player call mutes the sink.</summary>
    [Fact]
    public async Task StartAsync_SinkMuteFails_LogsOneErrorAndTheNextEntryMutesAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await WriteMuteFileAsync(rig, MutedProgrammeFile);
        rig.Scripted.ScriptSinkMute(false);

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => rig.Records().Count == 7));
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(rig.Errors.Messages);
        Assert.Equal(
            [(true, false, 0), (true, true, 0)],
            rig.Scripted.SinkCalls.Take(2).Select(c => (c.Muted, c.Succeeded, c.PlaysStarted)));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>A sink unmute that fails at start-up gives one error line and is called again at the next entry boundary.</summary>
    [Fact]
    public async Task StartUpAsync_SinkUnmuteFails_RetriesAtTheNextEntryBoundaryAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        rig.Scripted.ScriptSinkUnmute(false);
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([(false, false, 0), (false, true, 0)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.Succeeded, c.PlaysStarted)));
    }

    /// <summary>
    /// An unmute still pending from start-up is dropped by a later <c>mute</c>: no entry boundary unmutes the sink while mute is on.
    /// </summary>
    [Fact]
    public async Task MuteAsync_UnmutePendingFromStartUp_NoEntryBoundaryUnmutesTheSinkAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));

        // The start-up unmute fails, and so does its retry after the gate is held.
        rig.Scripted.ScriptSinkUnmute(false, false);
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.WaitingToAir);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([false, false], rig.Scripted.SinkCalls.Where(c => !c.Muted).Select(c => c.Succeeded));
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
    }

    /// <summary>
    /// A file removal still pending from start-up is dropped once a later <c>mute</c> writes the file: the next entry boundary keeps
    /// the new mute file.
    /// </summary>
    [Fact]
    public async Task MuteAsync_RemovalPendingFromStartUp_TheNextEntryBoundaryKeepsTheNewFileAsync()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open handle blocks a file delete only on Windows.");
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await WriteMuteFileAsync(rig, "not json");

        // The removal at start-up and its retry after the gate is held both fail.
        using (new FileStream(rig.Paths.Mute, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
            rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.Airing);
            await rig.Mute.WaitForGateWorkAsync();
        }

        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.True(rig.Mute.State.On);
        Assert.Equal(3, rig.Errors.Messages.Count);
    }

    /// <summary>
    /// A stop while the sink mute before the ident runs: the ident has no <c>started</c> record, so it plays after the restart and does
    /// not count as cut.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringTheSinkMuteBeforeAnEntry_LeavesNoStartedRecordAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await WriteMuteFileAsync(rig, MutedProgrammeFile);
        rig.Scripted.Script(ScriptedResult.Held);
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);
        rig.Scripted.HoldSinkCalls();
        rig.Scripted.ReleaseHeld();
        await rig.Scripted.WaitForHeldSinkCallAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(rig.AllRecords());
    }

    /// <summary>Writes a running order and the <c>ended</c> record, <c>played</c>, of each of its first <paramref name="played"/> entries.</summary>
    private static async Task WritePlayedAsync(PlayoutRig rig, RunningOrder order, int played)
    {
        await rig.WriteAsync(order).ConfigureAwait(false);
        foreach (RunningOrderEntry entry in order.Entries.Take(played))
        {
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteMuteFileAsync(PlayoutRig rig, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, text, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
