// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.AccessControl;
using System.Security.Principal;

namespace LabRadio.Tests.Support;

/// <summary>A file that cannot be opened, or an empty folder that cannot be listed, until the disposal.</summary>
internal sealed class DeniedRead : IDisposable
{
    private readonly Action _restore;

    private DeniedRead(Action restore) => this._restore = restore;

    /// <summary>Takes the permission to read a file or to list a folder from the account of the test.</summary>
    /// <param name="path">The file or the folder.</param>
    /// <returns>Gives the permission back when disposed.</returns>
    public static DeniedRead Of(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (Directory.Exists(path))
            {
                return LinkToNothing(path);
            }

            FileInfo file = new(path);
            FileSystemAccessRule deny = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
            FileSecurity rules = file.GetAccessControl();
            rules.AddAccessRule(deny);
            file.SetAccessControl(rules);
            return new DeniedRead(() =>
            {
                if (OperatingSystem.IsWindows())
                {
                    rules.RemoveAccessRule(deny);
                    file.SetAccessControl(rules);
                }
            });
        }

        UnixFileMode mode = File.GetUnixFileMode(path);
        File.SetUnixFileMode(path, mode & ~(UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead));
        DeniedRead denied = new(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        });
        Assert.SkipWhen(CanRead(path), "This account reads despite the removed permission (root).");
        return denied;
    }

    public void Dispose() => this._restore();

    // On Windows an account with the backup privilege lists a folder whatever its permissions; a link whose target is gone cannot be listed.
    private static DeniedRead LinkToNothing(string folder)
    {
        Directory.Delete(folder);
        try
        {
            Directory.CreateSymbolicLink(folder, folder + ".gone");
        }
        catch (IOException)
        {
            Directory.CreateDirectory(folder);
            Assert.Skip("This account cannot create symbolic links.");
        }

        return new DeniedRead(() =>
        {
            Directory.Delete(folder);
            Directory.CreateDirectory(folder);
        });
    }

    private static bool CanRead(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                _ = Directory.EnumerateFileSystemEntries(path).Any();
            }
            else
            {
                File.OpenRead(path).Dispose();
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
