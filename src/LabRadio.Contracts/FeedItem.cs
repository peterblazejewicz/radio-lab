// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>One feed item as the director stores it (data-model.md "FeedItem").</summary>
/// <param name="ItemId">The canonical link: <c>rdf:about</c>, else <c>link</c>; absolute, scheme and host lower case, no fragment.</param>
/// <param name="FeedId">The feed id, for example <c>mainichi-en</c>.</param>
/// <param name="SourceName">The source name spoken in the attribution.</param>
/// <param name="Title">The title, white space collapsed; not empty.</param>
/// <param name="Lead">The feed description, white space collapsed; may be empty.</param>
/// <param name="PublishedAt">The <c>dc:date</c>; null when missing or unparsable.</param>
/// <param name="FetchedAt">The time of the fetch that first stored the item.</param>
/// <param name="Url">The item <c>link</c> as served.</param>
public sealed record FeedItem(
    string ItemId,
    string FeedId,
    string SourceName,
    string Title,
    string Lead,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FetchedAt,
    string Url);
