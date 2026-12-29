// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Storage;

namespace LabRadio.Tests.Support;

/// <summary>Copies a state root as it is on disk, so a second session starts from it while the first one still holds its own root.</summary>
internal static class StateRootCopy
{
    /// <summary>
    /// Copies a state root to a new temporary folder. The <c>*.part</c>, <c>*.part.mp3</c> and <c>*.tmp</c> files stay behind: start-up deletes them, and
    /// one that is still open for writing cannot be copied on every system.
    /// </summary>
    /// <param name="stateRoot">The state root.</param>
    /// <returns>The path of the copy; the caller deletes it.</returns>
    public static string Create(string stateRoot)
    {
        string copy = Directory.CreateTempSubdirectory("labradio-copy-").FullName;
        foreach (string folder in Directory.EnumerateDirectories(stateRoot, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(copy, Path.GetRelativePath(stateRoot, folder)));
        }

        foreach (string file in Directory.EnumerateFiles(stateRoot, "*", SearchOption.AllDirectories))
        {
            if (Path.GetExtension(file) is not (StateRootLayout.PartExtension or AtomicFile.TempExtension) && !file.EndsWith(StateRootPaths.EpisodePartSuffix, StringComparison.Ordinal))
            {
                File.Copy(file, Path.Combine(copy, Path.GetRelativePath(stateRoot, file)));
            }
        }

        return copy;
    }
}
