// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;

namespace LabRadio.Director.Host.Source;

/// <summary>
/// Reads the stored headlines of the Japanese feed and passes on those of the allowed sections, unchanged. The feed marks no wire copy, so
/// only checked sections are used.
/// </summary>
/// <param name="store">The item store.</param>
/// <param name="gateData">The allowed sections.</param>
internal sealed class JapaneseHeadlines(ItemStore store, GateData gateData)
{
    /// <summary>The section code in the link of an item.</summary>
    private static readonly Regex s_section = new("/k00/00m/([0-9]{3})/", RegexOptions.CultureInvariant);

    /// <summary>Reads the headlines.</summary>
    /// <param name="feedId">The id of the Japanese feed.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of stored headlines and those of an allowed section.</returns>
    public async Task<(int Stored, IReadOnlyList<FeedItem> Headlines)> ReadAsync(string feedId, CancellationToken cancellationToken)
    {
        IReadOnlyList<FeedItem> items = await store.LatestItemsAsync(feedId, cancellationToken).ConfigureAwait(false);
        return (items.Count, [.. items.Where(this.IsAllowedSection)]);
    }

    /// <summary>Whether the link of an item has the code of an allowed section.</summary>
    private bool IsAllowedSection(FeedItem item) =>
        s_section.Match(item.Url) is { Success: true } match && gateData.Translation.Sections.Contains(match.Groups[1].Value);
}
