// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Display;

/// <summary>Finds the output and the touch panel in the device folders of the system.</summary>
/// <param name="root">The folder that holds <c>sys</c> and <c>dev</c>: <c>/</c> on a machine.</param>
internal sealed class DisplayDevices(string root)
{
    private const string CardPrefix = "card";

    /// <summary>
    /// Finds the card with the lowest number that the driver runs and that has a connected screen. The number is searched at each start,
    /// because it can change when the screen is plugged in again.
    /// </summary>
    /// <param name="driver">The kernel driver name.</param>
    /// <returns>The device path of the card, or null when there is none.</returns>
    public string? FindCard(string driver)
    {
        string folder = Path.Combine(root, "sys", "class", "drm");
        if (!Directory.Exists(folder))
        {
            return null;
        }

        // The folder holds each card (card1) and, beside it, each of its connectors (card1-<connector>).
        string[] names = [.. Directory.EnumerateFileSystemEntries(folder, CardPrefix + "*").Select(path => Path.GetFileName(path))];
        IEnumerable<string> cards = names
            .Where(name => SettingParser.TryWholeNumber(name[CardPrefix.Length..], out _))
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.Ordinal);
        foreach (string card in cards)
        {
            if (ReadLines(Path.Combine(folder, card, "device", "uevent")).Contains("DRIVER=" + driver, StringComparer.Ordinal)
                && names.Any(name => name.StartsWith(card + "-", StringComparison.Ordinal) && ReadLines(Path.Combine(folder, name, "status")) is ["connected"]))
            {
                return Path.Combine(root, "dev", "dri", card);
            }
        }

        return null;
    }

    /// <summary>Whether the link of the touch panel exists and points at a device that is there.</summary>
    /// <param name="link">The absolute path of the link.</param>
    /// <returns>True when the touch panel is there.</returns>
    public bool HasTouchPanel(string link)
    {
        // File.Exists is also true for a link whose target is gone, so the target is asked too.
        string path = Path.Combine(root, link.TrimStart('/'));
        try
        {
            return File.Exists(path) && File.ResolveLinkTarget(path, returnFinalTarget: true) is null or { Exists: true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The link went away between the two calls, or it leads nowhere.
            return false;
        }
    }

    /// <summary>The lines of a device file; none when it cannot be read, as when the device goes away during the search.</summary>
    private static string[] ReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
