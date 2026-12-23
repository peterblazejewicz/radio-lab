// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>A <c>muted</c> entry counts as played for the playout rules on the ident, the sign-off and the later news units.</summary>
public sealed class MutePlayoutRulesTests
{
    private static readonly DateTimeOffset s_lateHardOut = PlayoutRig.StartAt + TimeSpan.FromHours(15);

    /// <summary>With mute on through the ident, the ident is <c>muted</c> and no record has <c>ident_unavailable</c>.</summary>
    [Fact]
    public async Task AirAsync_MutedIdent_GivesNoIdentUnavailableAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await rig.WriteAsync(PlayoutRig.Order(s_lateHardOut));
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.Equal(AsRunOutcome.Muted, rig.Records()[0].Outcome);
        Assert.DoesNotContain(rig.Records(), r => r.Reason == AsRunReason.IdentUnavailable);
    }

    /// <summary>With every content unit <c>muted</c>, the sign-off plays.</summary>
    [Fact]
    public async Task AirAsync_EveryContentUnitMuted_PlaysTheSignOffAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        await MuteBeforeAirAsync(rig);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.All(rig.Records().Take(6), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
        Assert.Contains(rig.AudioOf(order.Entries[6]), rig.Scripted.Plays.Select(p => p.Path));
        Assert.NotEqual(AsRunOutcome.Skipped, rig.Records()[6].Outcome);
    }

    /// <summary>With the first news unit <c>muted</c> and mute off from the second, the later news units play.</summary>
    [Fact]
    public async Task AirAsync_FirstNewsUnitMuted_PlaysTheLaterNewsUnitsAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = PlayoutRig.Order(s_lateHardOut);
        await rig.WriteAsync(order);
        await MuteBeforeAirAsync(rig);
        rig.Scripted.Script(ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Played, ScriptedResult.Held);
        Task air = rig.AirAsync();
        await rig.Scripted.WaitForHeldAsync(TestContext.Current.CancellationToken);

        // Act
        await rig.Mute.UnmuteAsync(TestContext.Current.CancellationToken);
        rig.Scripted.ReleaseHeld();
        await air.ConfigureAwait(true);

        // Assert
        Assert.All(rig.Records().Take(4), r => Assert.Equal(AsRunOutcome.Muted, r.Outcome));
        Assert.Equal([AsRunOutcome.Played, AsRunOutcome.Played], rig.Records().Skip(4).Take(2).Select(r => r.Outcome));
        Assert.Equal(order.Entries.Skip(4).Take(2).Select(rig.AudioOf), rig.Scripted.Plays.Skip(5).Take(2).Select(p => p.Path));
    }

    private static async Task MuteBeforeAirAsync(PlayoutRig rig)
    {
        rig.Gate.Hold(PlayoutRig.ProgrammeId, ProgrammePhase.WaitingToAir);
        await rig.Mute.MuteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
