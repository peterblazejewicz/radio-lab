// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.AccessControl;
using System.Security.Principal;
using LabRadio.Pairs.Import.Configuration;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the import settings: a missing or invalid value stops the import before its first request and names the key.</summary>
public sealed class ImportSettingsTests
{
    private const string ClipHostKey = "LabRadio:Import:ClipHost";
    private const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";
    private const string MaxClipBytesKey = "LabRadio:Import:MaxClipBytes";
    private const string LoudnessFloorKey = "LabRadio:Import:LoudnessFloor";
    private const string RequestTimeoutKey = "LabRadio:Import:RequestTimeout";
    private const string FfmpegPathKey = "LabRadio:Import:FfmpegPath";
    private const string StateRootKey = "LabRadio:Import:StateRoot";
    private const string InfoUrlKey = "LabRadio:Import:InfoUrl";
    private const int ConfigExitCode = 78;

    /// <summary>Each required key missing stops the import with exit 78 before any request, in one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(ClipHostKey)]
    [InlineData(RedirectLimitKey)]
    [InlineData(MaxClipBytesKey)]
    [InlineData(LoudnessFloorKey)]
    [InlineData(RequestTimeoutKey)]
    [InlineData(FfmpegPathKey)]
    [InlineData(StateRootKey)]
    public async Task Run_RequiredKeyMissing_Exits78BeforeAnyRequestAndNamesKeyAsync(string key)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings.Remove(key);

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(key, StringComparison.Ordinal));
    }

    /// <summary>Each invalid value stops the import with exit 78 before any request, in one line that names the key and not the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(ClipHostKey, "http://tatoeba.example")]
    [InlineData(ClipHostKey, "https://tatoeba.example/audio")]
    [InlineData(ClipHostKey, "https://tatoeba.example/?q=placeholder")]
    [InlineData(ClipHostKey, "https://tatoeba.example/#placeholder")]
    [InlineData(ClipHostKey, "https://user:placeholder@tatoeba/")]
    [InlineData(RedirectLimitKey, "11")]
    [InlineData(MaxClipBytesKey, "524287")]
    [InlineData(MaxClipBytesKey, "16777217")]
    [InlineData(LoudnessFloorKey, "-30.1")]
    [InlineData(LoudnessFloorKey, "-15.9")]
    [InlineData(RequestTimeoutKey, "00:00:00.999")]
    [InlineData(RequestTimeoutKey, "00:02:00.001")]
    [InlineData(FfmpegPathKey, "tools/relative-tool")]
    [InlineData(StateRootKey, "relative/root")]
    [InlineData(InfoUrlKey, "http://info.example/radio")]
    [InlineData(InfoUrlKey, "not-a-url-value")]
    public async Task Run_InvalidValue_Exits78BeforeAnyRequestAndNamesKeyAsync(string key, string value)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[key] = value;

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(key, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, m => m.Contains(value, StringComparison.Ordinal));
    }

    /// <summary>An absolute FFmpeg path or state root that does not exist stops the import with exit 78 and names the key, not the path.</summary>
    /// <param name="key">The key.</param>
    [Theory]
    [InlineData(FfmpegPathKey)]
    [InlineData(StateRootKey)]
    public async Task Run_MissingAbsolutePath_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string missing = Path.Combine(rig.Parent, "absent-entry");
        rig.Settings[key] = missing;

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(key, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, m => m.Contains(missing, StringComparison.Ordinal));
    }

    /// <summary>An existing import state root that the process cannot write to stops the import with exit 78 and names the key.</summary>
    [Fact]
    public async Task Run_StateRootWithoutWritePermission_Exits78BeforeAnyRequestAndNamesKeyAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        using IDisposable denied = DeniedFileCreation.In(rig.StateRoot);
        Assert.SkipWhen(CanCreateFileIn(rig.StateRoot), "This account writes despite the removed permission (root).");

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(StateRootKey, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Messages, m => m.Contains(rig.StateRoot, StringComparison.Ordinal));
    }

    /// <summary>An FFmpeg whose <c>-version</c> exits non-zero stops the import with exit 78 before any request and names the key.</summary>
    [Fact]
    public async Task Run_FfmpegVersionFails_Exits78BeforeAnyRequestAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Runner.VersionExitCode = 1;

        // Act
        ImportResult result = await rig.RunAsync();

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(FfmpegPathKey, StringComparison.Ordinal));
    }

    /// <summary>The bounds of each range and an unset info URL are accepted.</summary>
    /// <param name="key">The key, or the info URL key to unset it.</param>
    /// <param name="value">The value; null unsets the key.</param>
    [Theory]
    [InlineData(RedirectLimitKey, "0")]
    [InlineData(RedirectLimitKey, "10")]
    [InlineData(MaxClipBytesKey, "524288")]
    [InlineData(MaxClipBytesKey, "16777216")]
    [InlineData(LoudnessFloorKey, "-30")]
    [InlineData(LoudnessFloorKey, "-16")]
    [InlineData(RequestTimeoutKey, "00:00:01")]
    [InlineData(RequestTimeoutKey, "00:02:00")]
    [InlineData(InfoUrlKey, "https://info.example/radio")]
    [InlineData(InfoUrlKey, null)]
    public async Task Populate_BoundOrUnsetInfoUrl_IsAcceptedAsync(string key, string? value)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[key] = value;
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(rig.Settings).Build();
        ImportSettings settings = new();

        // Act
        List<string> failures = settings.Populate(configuration);

        // Assert
        Assert.Empty(failures);
    }

    private static bool CanCreateFileIn(string folder)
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

    /// <summary>Takes away the permission to create files in a folder until disposed.</summary>
    private sealed class DeniedFileCreation : IDisposable
    {
        private readonly Action _restore;

        private DeniedFileCreation(Action restore) => this._restore = restore;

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

        public void Dispose() => this._restore();
    }
}
