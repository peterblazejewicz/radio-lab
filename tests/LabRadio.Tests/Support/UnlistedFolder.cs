// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.AccessControl;
using System.Security.Principal;

namespace LabRadio.Tests.Support;

/// <summary>Takes away the permission to list a folder until disposed.</summary>
internal sealed class UnlistedFolder : IDisposable
{
    private readonly Action _restore;

    private UnlistedFolder(Action restore) => this._restore = restore;

    /// <summary>Takes the permission to list a folder away.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The change; its disposal gives the permission back.</returns>
    public static UnlistedFolder Of(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            DirectoryInfo directory = new(folder);
            using WindowsIdentity account = WindowsIdentity.GetCurrent();
            FileSystemAccessRule deny = new(account.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            DirectorySecurity security = directory.GetAccessControl();
            security.AddAccessRule(deny);
            directory.SetAccessControl(security);
            return new UnlistedFolder(() =>
            {
                if (OperatingSystem.IsWindows())
                {
                    security.RemoveAccessRule(deny);
                    directory.SetAccessControl(security);
                }
            });
        }

        UnixFileMode mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.None);
        return new UnlistedFolder(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, mode);
            }
        });
    }

    /// <summary>Whether this account can list a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when it can.</returns>
    public static bool CanList(string folder)
    {
        try
        {
            _ = Directory.GetFiles(folder);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this._restore();
}
