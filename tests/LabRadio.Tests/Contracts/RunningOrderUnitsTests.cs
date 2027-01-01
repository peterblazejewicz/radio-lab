// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Contracts;

/// <summary>Tests for the kind of a unit of a running order.</summary>
public sealed class RunningOrderUnitsTests
{
    /// <summary>The first entry that is not a link decides the kind, whatever follows it.</summary>
    /// <param name="unit">The entry kinds of the unit.</param>
    /// <param name="expected">The kind of the unit.</param>
    [Theory]
    [InlineData(new[] { EntryKind.Link, EntryKind.Episode, EntryKind.NewsItem }, UnitKind.Podcast)]
    [InlineData(new[] { EntryKind.NewsItem, EntryKind.Episode }, UnitKind.News)]
    [InlineData(new[] { EntryKind.Link, EntryKind.Story }, UnitKind.Story)]
    public void KindOf_MixedUnit_TakesTheKindOfItsFirstEntryThatIsNoLink(EntryKind[] unit, UnitKind expected)
    {
        // Arrange
        RunningOrderEntry[] entries = [.. unit.Select((kind, i) => PlayoutRig.Entry(i, 0, kind, 3, 0.5))];

        // Act
        UnitKind? kind = RunningOrderUnits.KindOf(entries);

        // Assert
        Assert.Equal(expected, kind);
    }
}
