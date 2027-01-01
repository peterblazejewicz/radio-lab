// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The kind of a unit of a running order. As text each is its snake_case name.</summary>
public enum UnitKind
{
    /// <summary>The station ident.</summary>
    Ident,

    /// <summary>A news unit.</summary>
    News,

    /// <summary>The sentence pairs.</summary>
    Pairs,

    /// <summary>The podcast episode.</summary>
    Podcast,

    /// <summary>The sign-off.</summary>
    SignOff,

    /// <summary>A recorded story.</summary>
    Story,
}

/// <summary>The units of a running order and the kind of each.</summary>
public static class RunningOrderUnits
{
    /// <summary>Gets the units of a running order, each with its entries in index order.</summary>
    /// <param name="order">The running order.</param>
    /// <returns>The units, in the order of their first entry.</returns>
    public static IReadOnlyList<RunningOrderEntry[]> Of(RunningOrder order) =>
        [.. order.Entries.OrderBy(e => e.Index).GroupBy(e => e.Unit).Select(g => g.ToArray())];

    /// <summary>Gets the kind of a unit from its first entry that is not a link; a link never decides it.</summary>
    /// <param name="unit">The entries of the unit, in index order.</param>
    /// <returns>The kind; null when the unit has only links, or a <see cref="EntryKind.Programme"/> entry decides it.</returns>
    public static UnitKind? KindOf(IReadOnlyList<RunningOrderEntry> unit) => unit.FirstOrDefault(e => e.Kind != EntryKind.Link)?.Kind switch
    {
        EntryKind.Ident => UnitKind.Ident,
        EntryKind.DateLine or EntryKind.Attribution or EntryKind.NewsItem => UnitKind.News,
        EntryKind.PairJapanese or EntryKind.PairEnglish => UnitKind.Pairs,
        EntryKind.Episode => UnitKind.Podcast,
        EntryKind.SignOff => UnitKind.SignOff,
        EntryKind.Story => UnitKind.Story,
        _ => null,
    };

    /// <summary>Gets whether an entry is a sentence of a pair.</summary>
    /// <param name="kind">The entry kind.</param>
    /// <returns>True for the Japanese and the English entry.</returns>
    public static bool IsPair(EntryKind kind) => kind is EntryKind.PairJapanese or EntryKind.PairEnglish;
}
