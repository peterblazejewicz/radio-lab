// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.AccessControl;
using System.Security.Principal;

namespace LabRadio.Tests.Support;

/// <summary>Takes away the permission to create files in a folder until disposed.</summary>
internal sealed class DeniedFileCreation : IDisposable
{
    private readonly Action _restore;

    private DeniedFileCreation(Action restore) => this._restore = restore;

    /// <summary>Takes the permission away.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The denial; disposing it gives the permission back.</returns>
    public static DeniedFileCreation In(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            DirectoryInfo directory = new(folder);
            FileSystemAccessRule deny = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
            DirectorySecurity security = directory.GetAccessControl();
            security.AddAccessRule(deny);
            directory.SetAccessControl(security);
            return new DeniedFileCreation(() =>
            {
                if (OperatingSystem.IsWindows())
                {
                    security.RemoveAccessRule(deny);
                    directory.SetAccessControl(security);
                }
            });
        }

        UnixFileMode mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, mode & ~(UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
        return new DeniedFileCreation(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, mode);
            }
        });
    }

    /// <summary>Whether this account can create a file in a folder; root can also without the permission.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when it can.</returns>
    public static bool CanCreateFileIn(string folder)
    {
        try
        {
            using FileStream probe = new(Path.Combine(folder, "probe"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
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
