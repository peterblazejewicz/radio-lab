// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace LabRadio.Director.Host;

/// <summary>
/// The locks of the clients, the downloader and the steps that are built anew for each use. The host has one instance, so every client of it
/// waits at the same lock. Each lock lets one caller in, for one text with its retry or for one file.
/// </summary>
internal sealed class CallLocks
{
    /// <summary>Gets the lock of the calls to the speech host.</summary>
    public SemaphoreSlim Speech { get; } = new(1, 1);

    /// <summary>Gets the lock of the calls to the writer host.</summary>
    public SemaphoreSlim Writing { get; } = new(1, 1);

    /// <summary>Gets the lock of the calls to the writer host that only translates.</summary>
    public SemaphoreSlim Translation { get; } = new(1, 1);

    /// <summary>
    /// Gets the lock of the episode downloads. It covers a download from the room that the archive makes for it to its stored file, so all
    /// files together stay within the storage limit.
    /// </summary>
    public SemaphoreSlim Enclosures { get; } = new(1, 1);

    /// <summary>Gets the locks of the audio downloads by audio id; the lock of an id goes when its file is there.</summary>
    public ConcurrentDictionary<string, SemaphoreSlim> Downloads { get; } = new(StringComparer.Ordinal);
}
