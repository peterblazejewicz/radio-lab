// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Playout;

/// <summary>The mute file and the state changes of the mute control that the counted mute cases do not cover.</summary>
public sealed class MuteStateTests
{
    private const string MutedProgrammeFile = """{"on":true,"programme_id":"2026-12-15","changed_at":"2026-12-15T07:00:00+00:00"}""";

    /// <summary>The literal mute file reads as on for its programme and is written back byte for byte.</summary>
    [Fact]
    public async Task MuteStore_LiteralFile_RoundTripsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        const string Literal = """{"on":true,"programme_id":"2026-12-23","changed_at":"2026-12-23T07:12:40+00:00"}""";
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, Literal, TestContext.Current.CancellationToken);
        MuteStore store = new(rig.Paths, NullLogger<MuteStore>.Instance);

        // Act
        MuteState? read = await store.ReadAsync(TestContext.Current.CancellationToken);
        File.Delete(rig.Paths.Mute);
        await store.WriteAsync(read!, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new MuteState(true, "2026-12-23", new DateTimeOffset(2026, 12, 23, 7, 12, 40, TimeSpan.Zero)), read);
        Assert.Equal(Literal, await File.ReadAllTextAsync(rig.Paths.Mute, TestContext.Current.CancellationToken));
    }

    /// <summary>With no mute file, the store reads nothing and start-up leaves mute off with no change time.</summary>
    [Fact]
    public async Task StartUpAsync_NoFile_IsOffWithNoChangeTimeAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        MuteStore store = new(rig.Paths, NullLogger<MuteStore>.Instance);

        // Act
        MuteState? read = await store.ReadAsync(TestContext.Current.CancellationToken);
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(read);
        Assert.Equal(new MuteState(false, null, null), rig.Mute.State);
        Assert.Empty(rig.Errors.Messages);
    }

    /// <summary>A mute file that is on with no programme is off, with one error log line.</summary>
    [Fact]
    public async Task StartUpAsync_OnWithoutProgramme_IsOffWithOneErrorLineAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        Directory.CreateDirectory(Path.GetDirectoryName(rig.Paths.Mute)!);
        await File.WriteAllTextAsync(rig.Paths.Mute, """{"on":true,"programme_id":null,"changed_at":null}""", TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.StartUpAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(rig.Mute.State.On);
        Assert.Single(rig.Errors.Messages);
        Assert.Equal([false], rig.Scripted.SinkCalls.Select(c => c.Muted));
    }

    /// <summary><c>mute</c> on a broadcast day mutes the sink and writes the file with that day and the time, with no block on air.</summary>
    [Fact]
    public async Task MuteAsync_BroadcastDayIsNotOver_MutesTheSinkAndWritesTheFileAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(("muted", true), (change.Outcome, change.Saved));
        Assert.Equal(new MuteState(true, "2026-12-15", PlayoutRig.StartAt), change.State);
        Assert.Equal([true], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.Equal(MutedProgrammeFile, await File.ReadAllTextAsync(rig.Paths.Mute, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// What a <c>mute</c> belongs to: the present day from midnight to the end of its last block, a development run at any time while it is
    /// on, and after the last block nothing, which then runs no sink command.
    /// </summary>
    /// <param name="hours">The hours from the midnight that starts the day.</param>
    /// <param name="run">Whether a development run is on.</param>
    /// <param name="outcome">The outcome.</param>
    /// <param name="owner">What the mute belongs to.</param>
    [Theory]
    [InlineData(0, false, "muted", "2026-12-15")]
    [InlineData(21.75, false, "muted", "2026-12-15")]
    [InlineData(22, false, "nothing_to_mute", null)]
    [InlineData(21.75, true, "muted", "2026-12-15.1")]
    [InlineData(22, true, "muted", "2026-12-15.1")]
    public async Task MuteAsync_TimeOfTheDay_DecidesWhatIsMutedAsync(double hours, bool run, string outcome, string? owner)
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt.AddHours(hours - 7));
        if (run)
        {
            await PlayoutRig.StartRunAsync(rig.Control, PlayoutRig.Run("2026-12-15.1"));
        }

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((outcome, owner), (change.Outcome, change.State.ProgrammeId));
        Assert.Equal(owner is null ? 0 : 1, rig.Scripted.SinkCalls.Count);
        Assert.Equal(owner is not null, File.Exists(rig.Paths.Mute));
    }

    /// <summary><c>unmute</c> while on unmutes the sink, turns mute off and removes the file.</summary>
    [Fact]
    public async Task UnmuteAsync_MuteOn_UnmutesTheSinkAndRemovesTheFileAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Act
        MuteChange change = await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(("unmuted", true), (change.Outcome, change.Saved));
        Assert.Equal(new MuteState(false, null, PlayoutRig.StartAt), change.State);
        Assert.Equal([true, false], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.False(File.Exists(rig.Paths.Mute));
    }

    /// <summary>A mute file that cannot be written keeps mute on and the sink muted, and the change is marked not saved.</summary>
    [Fact]
    public async Task MuteAsync_FileWriteFails_KeepsMuteOnAndMarksTheChangeNotSavedAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);

        // A folder where the file should be: the rename into place fails.
        Directory.CreateDirectory(rig.Paths.Mute);

        // Act
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(("muted", false), (change.Outcome, change.Saved));
        Assert.True(rig.Mute.State.On);
        Assert.Equal([true], rig.Scripted.SinkCalls.Select(c => c.Muted));
        Assert.Single(rig.Errors.Messages);
    }

    /// <summary>
    /// A request cancelled while the sink mute runs does not stop the command: it ends, mute is on and the file is written, so the
    /// state matches the sink.
    /// </summary>
    [Fact]
    public async Task MuteAsync_RequestCancelledDuringTheSinkCommand_EndsTheCommandAndTurnsMuteOnAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        rig.Scripted.HoldSinkCalls();
        using CancellationTokenSource request = new();
        Task<MuteChange> mute = rig.Mute.MuteAsync(request.Token);
        await rig.Scripted.WaitForHeldSinkCallAsync(TestContext.Current.CancellationToken);

        // Act
        await request.CancelAsync();
        rig.Scripted.ReleaseSinkCalls();
        MuteChange change = await mute.ConfigureAwait(true);

        // Assert
        Assert.Equal("muted", change.Outcome);
        Assert.True(rig.Mute.State.On);
        Assert.Equal([(true, true)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.Succeeded)));
        Assert.True(File.Exists(rig.Paths.Mute));
    }

    /// <summary>
    /// A request cancelled while the sink unmute runs does not stop the command: it ends, mute is off and the file is removed, so the
    /// state matches the sink.
    /// </summary>
    [Fact]
    public async Task UnmuteAsync_RequestCancelledDuringTheSinkCommand_EndsTheCommandAndTurnsMuteOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.HoldSinkCalls();
        using CancellationTokenSource request = new();
        Task<MuteChange> unmute = rig.Mute.UnmuteAsync(request.Token);
        await rig.Scripted.WaitForHeldSinkCallAsync(TestContext.Current.CancellationToken);

        // Act
        await request.CancelAsync();
        rig.Scripted.ReleaseSinkCalls();
        MuteChange change = await unmute.ConfigureAwait(true);

        // Assert
        Assert.Equal("unmuted", change.Outcome);
        Assert.False(rig.Mute.State.On);
        Assert.Equal([(true, true), (false, true)], rig.Scripted.SinkCalls.Select(c => (c.Muted, c.Succeeded)));
        Assert.False(File.Exists(rig.Paths.Mute));
    }
}
