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
/// rules count a <c>muted</c> entry as played.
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
    /// Start-up with no mute file, or with the file of a programme that has a programme-level record or a record for every entry,
    /// makes one sink unmute call and leaves mute off with no file.
    /// </summary>
    /// <param name="seed">What the earlier run left: <c>none</c>, <c>programme_level</c> or <c>every_entry</c>.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("programme_level")]
    [InlineData("every_entry")]
    public async Task StartAsync_NoFileOrEndedProgramme_UnmutesTheSinkAndStaysOffAsync(string seed)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(5));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        if (seed == "programme_level")
        {
            await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        }
        else if (seed == "every_entry")
        {
            await rig.WriteAsync(order);
            foreach (RunningOrderEntry entry in order.Entries)
            {
                await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Muted, null, TestContext.Current.CancellationToken);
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
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
    }

    /// <summary>After a restart following 5 <c>muted</c> entries, none of them plays again and the rest play, as for played entries.</summary>
    [Fact]
    public async Task AirAsync_RestartAfterFiveMutedEntries_PlaysTheRestAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromMinutes(1));
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        foreach (RunningOrderEntry entry in order.Entries.Take(5))
        {
            await rig.Log.RecordEntryAsync(order, entry, AsRunOutcome.Muted, null, TestContext.Current.CancellationToken);
        }

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([rig.AudioOf(order.Entries[5]), rig.AudioOf(order.Entries[6])], rig.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([AsRunOutcome.Played, AsRunOutcome.Played], rig.Records().Skip(5).Select(r => r.Outcome));
    }

    /// <summary>A running order found after its hard out with a <c>muted</c> ident skips the rest with <c>hard_out</c>, not <c>ident_unavailable</c>.</summary>
    [Fact]
    public async Task AirAsync_MutedIdentFoundAfterHardOut_SkipsTheRestWithHardOutAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt + TimeSpan.FromHours(2));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));
        await rig.WriteAsync(order);
        await rig.Log.RecordEntryAsync(order, order.Entries[0], AsRunOutcome.Muted, null, TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.All(rig.Records().Skip(1), r => Assert.Equal((AsRunOutcome.Skipped, AsRunReason.HardOut), (r.Outcome, r.Reason!.Value)));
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
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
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

    private static async Task WriteMuteFileAsync(PlayoutRig rig, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, text, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
