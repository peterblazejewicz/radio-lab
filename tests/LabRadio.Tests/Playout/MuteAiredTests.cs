// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>Content played with mute on counts as aired: its item, pair and episode are aired, as with mute off.</summary>
public sealed class MuteAiredTests
{
    /// <summary>
    /// A news item, a pair and an episode of a scheduled programme played with mute on are recorded <c>played</c> and are in the
    /// aired items, the pair airings and the aired episodes.
    /// </summary>
    [Fact]
    public async Task AirAsync_ContentPlayedWithMuteOn_CountsAsAiredAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            "2026-12-15",
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromHours(15),
            [
                PlayoutRig.Entry(0, 0, EntryKind.Ident, 3, 0.5),
                PlayoutRig.Entry(1, 1, EntryKind.NewsItem, 10, 0.5) with { RefIds = ["item-1"] },
                PlayoutRig.Entry(2, 2, EntryKind.PairJapanese, 3, 0.5) with { RefIds = ["pair-1"] },
                PlayoutRig.Entry(3, 3, EntryKind.Episode, 30, 0.5) with { RefIds = ["episode-1"], FeedId = "show-a" },
                PlayoutRig.Entry(4, 4, EntryKind.SignOff, 3, 0),
            ]);
        await rig.WriteAsync(order);
        rig.Gate.Hold("2026-12-15", ProgrammePhase.WaitingToAir);
        MuteChange change = await rig.Mute.MuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal("muted", change.Outcome);

        // Act
        await rig.AirAsync();

        // Assert
        Assert.All(rig.Records(), r => Assert.Equal(AsRunOutcome.Played, r.Outcome));
        Assert.Equal(["item-1"], rig.Reader.AiredItemIds());
        Assert.Equal(["pair-1"], rig.Reader.PairAirings(scheduledOnly: true).Keys);
        EpisodeAiring airing = Assert.Single(AsRunReader.EpisodeAirings(rig.Reader.Records(), "show-b"));
        Assert.Equal(("show-a", "episode-1"), (airing.FeedId, airing.EpisodeId));
        Assert.Equal(rig.Records().Last(r => r.Kind == EntryKind.Episode).At, airing.LastPlayedAt);
    }
}
