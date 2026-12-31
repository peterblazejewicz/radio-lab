// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace LabRadio.Tests.Support;

/// <summary>What the account of the test may not do.</summary>
internal enum DeniedRight
{
    /// <summary>Create files in a folder.</summary>
    CreateFiles,

    /// <summary>List a folder.</summary>
    ListFolder,

    /// <summary>Open a file, or list an empty folder also with the backup privilege of Windows.</summary>
    Read,
}

/// <summary>Takes a permission on a file or folder from the account of the test until disposed.</summary>
internal sealed class DeniedAccess : IDisposable
{
    private const UnixFileMode WriteModes = UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;
    private const UnixFileMode ReadModes = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly Action _restore;

    private DeniedAccess(Action restore) => this._restore = restore;

    /// <summary>
    /// Takes the permission away. A denied read skips the test when this account reads nevertheless; for the other rights the test asks
    /// with <see cref="CanCreateFileIn"/> or <see cref="CanList"/>.
    /// </summary>
    /// <param name="path">The folder, or the file of a denied read.</param>
    /// <param name="right">What is denied.</param>
    /// <returns>The denial; disposing it gives the permission back.</returns>
    public static DeniedAccess To(string path, DeniedRight right)
    {
        if (OperatingSystem.IsWindows())
        {
            // An account with the backup privilege lists a folder whatever its permissions.
            return right == DeniedRight.Read && Directory.Exists(path) ? LinkToNothing(path) : DenyByRule(path, right);
        }

        UnixFileMode mode = File.GetUnixFileMode(path);
        UnixFileMode left = right switch
        {
            DeniedRight.CreateFiles => mode & ~WriteModes,
            DeniedRight.ListFolder => UnixFileMode.None,
            _ => mode & ~ReadModes,
        };
        File.SetUnixFileMode(path, left);
        DeniedAccess denied = new(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        });
        if (right == DeniedRight.Read)
        {
            Assert.SkipWhen(CanRead(path), "This account reads despite the removed permission (root).");
        }

        return denied;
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

    [SupportedOSPlatform("windows")]
    private static DeniedAccess DenyByRule(string path, DeniedRight right)
    {
        using WindowsIdentity account = WindowsIdentity.GetCurrent();
        FileSystemRights rights = right switch
        {
            DeniedRight.CreateFiles => FileSystemRights.CreateFiles,
            DeniedRight.ListFolder => FileSystemRights.ListDirectory,
            _ => FileSystemRights.ReadData,
        };
        FileSystemAccessRule deny = new(account.User!, rights, AccessControlType.Deny);
        if (Directory.Exists(path))
        {
            DirectoryInfo directory = new(path);
            return Add(directory.GetAccessControl(), deny, directory.SetAccessControl);
        }

        FileInfo file = new(path);
        return Add(file.GetAccessControl(), deny, file.SetAccessControl);
    }

    [SupportedOSPlatform("windows")]
    private static DeniedAccess Add<TSecurity>(TSecurity security, FileSystemAccessRule deny, Action<TSecurity> apply)
        where TSecurity : FileSystemSecurity
    {
        security.AddAccessRule(deny);
        apply(security);
        return new DeniedAccess(() =>
        {
            security.RemoveAccessRule(deny);
            apply(security);
        });
    }

    // A link whose target is gone cannot be listed.
    private static DeniedAccess LinkToNothing(string folder)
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

        return new DeniedAccess(() =>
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
