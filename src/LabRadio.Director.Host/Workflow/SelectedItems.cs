// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Workflow;

/// <summary>The items that <c>Select</c> sends to the news executor (data-model.md "Workflow messages").</summary>
/// <param name="Items">0 to 8 items, in order.</param>
internal sealed record SelectedItems(IReadOnlyList<FeedItem> Items);
