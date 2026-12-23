// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>A <c>muted</c> entry is not aired: its item, pair and episode stay selectable.</summary>
public sealed class MuteAiredTests
{
    /// <summary>
    /// <c>muted</c> records of a news item, a pair and an episode under a scheduled programme are not aired; <c>played</c> records of
    /// the same kinds in the same programme are.
    /// </summary>
    [Fact]
    public async Task AiredReaders_MutedEntriesOfAScheduledProgramme_AreNotAiredAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        RunningOrder order = new(
            "2026-12-15",
            PlayoutRig.StartAt,
            PlayoutRig.StartAt + TimeSpan.FromHours(1),
            [
                PlayoutRig.Entry(0, 0, EntryKind.NewsItem, 10, 0.5) with { RefIds = ["item-muted"] },
                PlayoutRig.Entry(1, 0, EntryKind.PairJapanese, 3, 0.5) with { RefIds = ["pair-muted"] },
                PlayoutRig.Entry(2, 0, EntryKind.Episode, 30, 0.5) with { RefIds = ["episode-muted"] },
                PlayoutRig.Entry(3, 1, EntryKind.NewsItem, 10, 0.5) with { RefIds = ["item-played"] },
                PlayoutRig.Entry(4, 1, EntryKind.PairJapanese, 3, 0.5) with { RefIds = ["pair-played"] },
                PlayoutRig.Entry(5, 1, EntryKind.Episode, 30, 0) with { RefIds = ["episode-played"] },
            ]);
        foreach (RunningOrderEntry entry in order.Entries)
        {
            AsRunOutcome outcome = entry.Unit == 0 ? AsRunOutcome.Muted : AsRunOutcome.Played;
            await rig.Log.RecordEntryAsync(order, entry, outcome, null, TestContext.Current.CancellationToken);
        }

        // Act
        IReadOnlySet<string> items = rig.Reader.AiredItemIds();
        IReadOnlyDictionary<string, int> pairs = rig.Reader.PairAirings(scheduledOnly: true);
        IReadOnlySet<string> episodes = rig.Reader.AiredEpisodeIds();

        // Assert
        Assert.Equal(["item-played"], items);
        Assert.Equal(["pair-played"], pairs.Keys);
        Assert.Equal(["episode-played"], episodes);
    }
}
