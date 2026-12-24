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
    private const string MutedProgrammeFile = """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""";
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>
    /// Mute on and a host stop while the programme holds the gate: the file stays, and after the restart mute is on for the same
    /// programme, the first sink call is a mute before any player call, and no entry with a record plays again.
    /// </summary>
    [Fact]
    public async Task StartAsync_MuteOnAcrossARestart_StaysOnForTheSameProgrammeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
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
        after.Scripted.ReleaseHeld();
        await after.Time.AdvanceTimersUntilAsync(Eventually.HoldsAsync(() => after.Records().Count == 7));
        await after.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(fileAfterStop);
        Assert.Equal((true, PlayoutRig.ProgrammeId), (stateAfterRestart.On, stateAfterRestart.ProgrammeId));
        Assert.Equal((true, 0), (after.Scripted.SinkCalls[0].Muted, after.Scripted.SinkCalls[0].PlaysStarted));
        Assert.Equal([after.AudioOf(order.Entries[5]), after.AudioOf(order.Entries[6])], after.Scripted.Plays.Skip(1).Select(p => p.Path));
    }

    /// <summary>
    /// Start-up with no mute file, or with the file of a programme that has a programme-level record, also beside a running order that
    /// is not JSON, or a record for every entry, makes one sink unmute call and leaves mute off with no file.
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
            await rig.WriteAsync(order);
            foreach (RunningOrderEntry entry in order.Entries)
            {
                await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
            }
        }

        if (seed != "none")
        {
            await WriteMuteFileAsync(rig, MutedProgrammeFile);
        }

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));
        Assert.Empty(rig.Scripted.Plays);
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
        await rig.WriteAsync(order);
        foreach (RunningOrderEntry entry in order.Entries.SkipLast(1))
        {
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Played, null, TestContext.Current.CancellationToken);
        }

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

    private static async Task WriteMuteFileAsync(PlayoutRig rig, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, text, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
