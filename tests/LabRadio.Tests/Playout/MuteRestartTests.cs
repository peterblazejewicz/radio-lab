// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// Mute across a restart of the director host: start-up applies the mute file to the sink before playout goes on, and the restart rules
/// of playout apply unchanged to entries played with mute on.
/// </summary>
public sealed class MuteRestartTests
{
    private const string EarlierProgrammeId = "2026-12-14T0700";
    private const string MutedDayFile = """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""";
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>
    /// Mute on and a host stop while a block plays: the file stays, and after the restart mute is on for the same day with its file, the
    /// first sink call is a mute before any player call, the only unmute comes at the end of the day, and no entry with a record plays
    /// again. A block of the day before that has nothing left to air changes none of this and gets no record.
    /// </summary>
    /// <param name="earlier">
    /// The earlier block in the state root: <c>none</c>, <c>every_entry</c> (each entry ended) or <c>order_not_json</c> (with the
    /// <c>started</c> record of one entry).
    /// </param>
    [Theory]
    [InlineData("none")]
    [InlineData("every_entry")]
    [InlineData("order_not_json")]
    public async Task StartAsync_MuteOnAcrossARestart_StaysOnUntilTheEndOfTheDayAsync(string earlier)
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
        await after.AdvanceUntilIdleAsync(s_lateHardOut);
        bool onWhenIdle = after.Mute.State.On;
        after.Time.Advance(s_lateHardOut - after.Time.GetUtcNow());
        await after.Time.WaitForTimerAsync(TimeSpan.FromHours(9), TestContext.Current.CancellationToken);
        await after.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(fileAfterStop);
        Assert.Equal((true, "2026-12-15"), (stateAfterRestart.On, stateAfterRestart.ProgrammeId));
        Assert.True(fileAfterRestart);
        Assert.True(onWhenIdle);

        // Muted at start-up, before the probe and before each of the two entries left; unmuted at the end of the day.
        Assert.Equal([(true, 0), (true, 0), (true, 1), (true, 2), (false, 3)], after.Scripted.SinkCalls.Select(c => (c.Muted, c.PlaysStarted)));
        Assert.Equal([after.AudioOf(order.Entries[5]), after.AudioOf(order.Entries[6])], after.Scripted.Plays.Skip(1).Select(p => p.Path));
        Assert.Equal([(5, AsRunOutcome.Played), (6, AsRunOutcome.Played)], after.Records().Skip(5).Select(r => (r.EntryIndex, r.Outcome)));
        Assert.Equal(earlierRecords, after.AllRecords(EarlierProgrammeId).Count);
    }

    /// <summary>A mute of a development run stays on over a restart, for the run goes on: the one sink call is a mute.</summary>
    [Fact]
    public async Task StartAsync_MuteOfADevelopmentRun_StaysOnAfterARestartAsync()
    {
        // Arrange
        const string RunId = "2026-12-15.1";
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run(RunId));
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        using PlayoutRig after = rig.Restart(rig.Time.GetUtcNow());

        // Act
        await after.RunUntilIdleAsync(s_lateHardOut);

        // Assert
        Assert.Equal((true, RunId), (after.Mute.State.On, after.Mute.State.ProgrammeId));
        Assert.True(Assert.Single(after.Scripted.SinkCalls).Muted);
        Assert.True(File.Exists(after.Paths.Mute));
    }

    /// <summary>
    /// Start-up with no mute file, with that of another day, of a block or of a development run, or with that of the present day after its
    /// last block, makes one sink unmute call and leaves mute off with no file.
    /// </summary>
    /// <param name="owner">What the mute of the file belongs to; null without a file.</param>
    /// <param name="hours">The hours from 07:00 to the start.</param>
    [Theory]
    [InlineData(null, 0)]
    [InlineData("2026-12-14", 0)]
    [InlineData("2026-12-15T0700", 0)]
    [InlineData("2026-12-15.1", 0)]
    [InlineData("2026-12-15", 15)]
    public async Task StartAsync_NoFileOrMuteIsOver_UnmutesTheSinkAndStaysOffAsync(string? owner, int hours)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddHours(hours));
        if (owner is not null)
        {
            await WriteMuteFileAsync(rig, MutedDayFile.Replace("\"2026-12-15\"", $"\"{owner}\"", StringComparison.Ordinal));
        }

        // Act
        await rig.Service.StartAsync(TestContext.Current.CancellationToken);
        await rig.Service.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.False(rig.Mute.State.On);
        Assert.False(File.Exists(rig.Paths.Mute));
    }

    /// <summary>
    /// The mute of a day stays on when the block that it began in has ended, or ends at the start: with a record of the block, with each
    /// entry played, after its end, or with a running order that cannot be read. Nothing plays.
    /// </summary>
    /// <param name="seed">What the earlier run left.</param>
    [Theory]
    [InlineData("programme_level")]
    [InlineData("every_entry")]
    [InlineData("hard_out")]
    [InlineData("order_not_json")]
    public async Task StartAsync_MutedBlockHasEnded_KeepsMuteOnAsync(string seed)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddHours(2), values => PlayoutRig.SetBlocks(values, "22:00", "07:00", seed == "hard_out" ? "08:00" : "10:00"));
        RunningOrder order = PlayoutRig.Order(PlayoutRig.StartAt.AddHours(3));
        switch (seed)
        {
            case "programme_level":
                await rig.Log.RecordProgrammeSkipAsync(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
                break;
            case "order_not_json":
                await rig.WriteUnreadableOrderAsync();
                break;
            default:
                await WritePlayedAsync(rig, order, seed == "every_entry" ? order.Entries.Count : 2);
                break;
        }

        await WriteMuteFileAsync(rig, MutedDayFile);

        // Act
        await rig.RunUntilIdleAsync(seed == "hard_out" ? s_lateHardOut : PlayoutRig.StartAt.AddHours(3));

        // Assert
        Assert.Equal((true, "2026-12-15"), (rig.Mute.State.On, rig.Mute.State.ProgrammeId));
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.Equal([true], rig.Scripted.SinkCalls.Select(c => c.Muted));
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
        await WriteMuteFileAsync(rig, MutedDayFile);
        rig.Scripted.ScriptSinkMute(false);

        // Act
        await rig.RunUntilIdleAsync(PlayoutRig.StartAt.AddHours(15));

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

        rig.Scripted.ScriptSinkUnmute(false);
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal([false], rig.Scripted.SinkCalls.Where(c => !c.Muted).Select(c => c.Succeeded));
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

        using (new FileStream(rig.Paths.Mute, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);
        }

        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.BeforeEntryAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(rig.Paths.Mute));
        Assert.True(rig.Mute.State.On);
        Assert.Equal(2, rig.Errors.Messages.Count);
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
        await WriteMuteFileAsync(rig, MutedDayFile);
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
        await rig.RecordPlayedAsync(order, played).ConfigureAwait(false);
    }

    private static async Task WriteMuteFileAsync(PlayoutRig rig, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, text, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
