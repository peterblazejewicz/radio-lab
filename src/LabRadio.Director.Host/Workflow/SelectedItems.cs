// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The items that <c>Select</c> sends to the news executor.</summary>
/// <param name="Items">0 to 8 items, in order.</param>
/// <param name="FeedId">The id of the news feed the items come from; null when the list is empty.</param>
internal sealed record SelectedItems(IReadOnlyList<FeedItem> Items, string? FeedId);
