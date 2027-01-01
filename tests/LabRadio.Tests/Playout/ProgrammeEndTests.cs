// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>The one rule for the end of a programme, over its as-run records and its running order.</summary>
public sealed class ProgrammeEndTests
{
    private static readonly RunningOrder s_order = PlayoutRig.Order(PlayoutRig.StartAt + TimeSpan.FromHours(1));

    /// <summary>An <c>ended</c> record for every entry ends the programme, whatever the outcome of each entry.</summary>
    [Fact]
    public void HasEnded_EndedRecordPerEntry_IsEnded()
    {
        // Arrange
        AsRunEntry[] records =
        [
            .. EveryEntryPlayed()[..3],
            StationRig.Played(s_order, 3, PlayoutRig.StartAt) with { Outcome = AsRunOutcome.Failed, Reason = AsRunReason.PlayerFailed },
            .. EveryEntryPlayed()[4..].Select(r => r with { Outcome = AsRunOutcome.Skipped, Reason = AsRunReason.UnitIncomplete }),
        ];

        // Act
        bool ended = AsRunIndex.HasEnded(records, s_order);

        // Assert
        Assert.True(ended);
    }

    /// <summary>One entry with no record keeps the programme open, wherever the entry is in the running order.</summary>
    /// <param name="missing">The index of the entry with no record.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void HasEnded_OneEntryWithoutARecord_IsNotEnded(int missing)
    {
        // Arrange
        AsRunEntry[] records = [.. EveryEntryPlayed().Where(r => r.EntryIndex != missing)];

        // Act
        bool ended = AsRunIndex.HasEnded(records, s_order);

        // Assert
        Assert.False(ended);
    }

    /// <summary>A last entry with only its <c>started</c> record keeps the programme open.</summary>
    [Fact]
    public void HasEnded_LastEntryOnlyStarted_IsNotEnded()
    {
        // Arrange
        AsRunEntry[] played = EveryEntryPlayed();
        AsRunEntry[] records = [.. played[..^1], played[^1] with { Event = AsRunEvent.Started, Outcome = null }];

        // Act
        bool ended = AsRunIndex.HasEnded(records, s_order);

        // Assert
        Assert.False(ended);
    }

    /// <summary>A programme-level record ends the programme, with its running order and with none.</summary>
    /// <param name="withOrder">True to pass the running order; false when it is missing or unreadable.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HasEnded_ProgrammeLevelRecord_IsEnded(bool withOrder)
    {
        // Arrange
        AsRunEntry[] records = [StationRig.ProgrammeSkip(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.HardOut, PlayoutRig.StartAt)];

        // Act
        bool ended = AsRunIndex.HasEnded(records, withOrder ? s_order : null);

        // Assert
        Assert.True(ended);
    }

    /// <summary>The records of the fill order end no programme: only a programme-level record beside them, or the entries of the running order, do.</summary>
    /// <param name="withProgrammeLevelRecord">Whether there is a programme-level record.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HasEnded_FillRecords_CountForNothing(bool withProgrammeLevelRecord)
    {
        // Arrange
        AsRunEntry[] fill = [.. EveryEntryPlayed().Select(r => r with { EntryIndex = r.EntryIndex + 100000, Fill = true })];
        AsRunEntry[] records = withProgrammeLevelRecord
            ? [.. fill, StationRig.ProgrammeSkip(PlayoutRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.HardOut, PlayoutRig.StartAt)]
            : fill;

        // Act
        bool ended = AsRunIndex.HasEnded(records, s_order);

        // Assert
        Assert.Equal(withProgrammeLevelRecord, ended);
    }

    /// <summary>A programme whose running order has ended is over, also when an entry of its fill order has only begun.</summary>
    [Fact]
    public void HasEnded_EndedRecordPerEntryAndBegunFill_IsEnded()
    {
        // Arrange
        AsRunEntry[] played = EveryEntryPlayed();
        AsRunEntry[] records = [.. played, played[1] with { EntryIndex = 100000, Event = AsRunEvent.Started, Outcome = null, Fill = true }];

        // Act
        bool ended = AsRunIndex.HasEnded(records, s_order);

        // Assert
        Assert.True(ended);
    }

    /// <summary>Without a readable running order the entries are not known, so a record for every index does not end the programme.</summary>
    [Fact]
    public void HasEnded_NoRunningOrderAndARecordForEveryIndex_IsNotEnded()
    {
        // Arrange
        AsRunEntry[] records = EveryEntryPlayed();

        // Act
        bool ended = AsRunIndex.HasEnded(records, order: null);

        // Assert
        Assert.False(ended);
    }

    private static AsRunEntry[] EveryEntryPlayed() => [.. s_order.Entries.Select(e => StationRig.Played(s_order, e.Index, PlayoutRig.StartAt))];
}
