// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The writer's brief of one feed item (data-model.md "Brief").</summary>
/// <param name="ItemId">The item id, stamped by the host; the model never echoes it.</param>
/// <param name="Text">The writer's reply text as returned.</param>
public sealed record Brief(string ItemId, string Text);
