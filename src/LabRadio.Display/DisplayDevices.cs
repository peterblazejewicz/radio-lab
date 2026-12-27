// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Configuration;

namespace LabRadio.Display;

/// <summary>Finds the output and the touch panel in the device folders of the system.</summary>
/// <param name="root">The folder that holds <c>sys</c> and <c>dev</c>: <c>/</c> on a machine.</param>
internal sealed class DisplayDevices(string root)
{
    private const string CardPrefix = "card";
    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Finds the card with the lowest number that the driver runs and that has a connected screen. The number is searched at each start,
    /// because it can change when the screen is plugged in again.
    /// </summary>
    /// <param name="driver">The kernel driver name.</param>
    /// <returns>The device path of the card, or null when there is none.</returns>
    public string? FindCard(string driver)
    {
        string folder = Path.Combine(root, "sys", "class", "drm");
        string[] names;
        try
        {
            // The folder holds each card (card1) and, beside it, each of its connectors (card1-<connector>).
            names = [.. Directory.EnumerateFileSystemEntries(folder, CardPrefix + "*").Select(path => Path.GetFileName(path))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No graphics card, or the last one went away just now.
            return null;
        }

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

    /// <summary>
    /// Looks each second whether a start would still find the card, and whether the link still leads to the touch panel of the first look,
    /// which is made at once.
    /// </summary>
    /// <param name="settings">The valid settings.</param>
    /// <param name="card">The device path of the card that the program draws on.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">The token that stops it.</param>
    /// <returns>The error for the log, when one of them is lost.</returns>
    public async Task<string> WaitForLossAsync(DisplaySettings settings, string card, TimeProvider time, CancellationToken cancellationToken)
    {
        string? panel = this.FindTouchPanel(settings.TouchDevice);
        using PeriodicTimer timer = new(s_lookInterval, time);
        while (true)
        {
            await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
            if (this.FindCard(settings.Output) != card)
            {
                return $"{DisplaySettings.OutputKey}: the screen is gone.";
            }

            if (panel is null || this.FindTouchPanel(settings.TouchDevice) != panel)
            {
                return $"{DisplaySettings.TouchDeviceKey}: the touch panel is gone.";
            }
        }
    }

    /// <summary>
    /// What tells the touch panel behind the link from every other one, or null without one: its folder in the kernel. A panel that is plugged
    /// in again can get its event number back, but its folder has a number that is given once.
    /// </summary>
    private string? FindTouchPanel(string link)
    {
        if (!this.HasTouchPanel(link))
        {
            return null;
        }

        try
        {
            string path = Path.Combine(root, link.TrimStart('/'));
            string device = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
            string folder = Path.Combine(root, "sys", "class", "input", Path.GetFileName(device));
            return Directory.Exists(folder) ? Directory.ResolveLinkTarget(folder, returnFinalTarget: true)?.FullName : device;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It went away between two calls.
            return null;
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
