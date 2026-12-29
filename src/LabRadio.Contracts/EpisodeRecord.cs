// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>One podcast episode in the episode store <c>source/&lt;feed_id&gt;/episodes.json</c>.</summary>
/// <param name="EpisodeId">The item's <c>item_id</c>; unique in the store.</param>
/// <param name="Show">The show title of the feed, from configuration.</param>
/// <param name="Title">The item title, white space collapsed; refreshed by a later read.</param>
/// <param name="EnclosureUrl">The absolute <c>https</c> enclosure URL; refreshed by a later read until the episode is requested, then never changed.</param>
/// <param name="FeedSeconds">The length from <c>itunes:duration</c>; null when missing or unreadable; refreshed by a later read.</param>
/// <param name="PublishedAt">The <c>pubDate</c>; null when unreadable.</param>
/// <param name="FetchedAt">The time of the first read that stored the record.</param>
/// <param name="Credit">The credit line of the feed, from configuration.</param>
/// <param name="PublisherLink">The <c>https</c> link to the publisher, from configuration.</param>
/// <param name="TermsCheckedOn">The date on which the terms of the feed were checked, from configuration.</param>
/// <param name="RequestedAt">Null until the enclosure request; set before the request is sent and never cleared.</param>
/// <param name="Sha256">The 64 lower-case hexadecimal characters of the stored file; null until a measurable download.</param>
/// <param name="Seconds">The seconds measured from the decoded audio, greater than 0; null until then.</param>
/// <param name="FeedBytes">The enclosure size that the feed states; null, and absent on the wire, when missing, 0 or unreadable.</param>
public sealed record EpisodeRecord(
    string EpisodeId,
    string Show,
    string Title,
    string EnclosureUrl,
    int? FeedSeconds,
    DateTimeOffset? PublishedAt,
    DateTimeOffset FetchedAt,
    string Credit,
    string PublisherLink,
    DateOnly TermsCheckedOn,
    DateTimeOffset? RequestedAt = null,
    string? Sha256 = null,
    double? Seconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FeedBytes = null);
