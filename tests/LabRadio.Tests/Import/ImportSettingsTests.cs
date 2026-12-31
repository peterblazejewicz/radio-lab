// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Configuration;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>Tests for the import settings: a missing or invalid value stops the import before its first request and names the key.</summary>
public sealed class ImportSettingsTests
{
    private const string ClipHostKey = "LabRadio:Import:ClipHost";
    private const string RedirectLimitKey = "LabRadio:Import:RedirectLimit";
    private const string MaxClipBytesKey = "LabRadio:Import:MaxClipBytes";
    private const string StoryListKey = "LabRadio:Import:StoryList";
    private const string MaxStoryBytesKey = "LabRadio:Import:MaxStoryBytes";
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

    /// <summary>Each key that the stories need stops their import when it is missing: exit 78 before any request, in one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(StoryListKey)]
    [InlineData(MaxStoryBytesKey)]
    [InlineData(RedirectLimitKey)]
    [InlineData(LoudnessFloorKey)]
    [InlineData(RequestTimeoutKey)]
    [InlineData(FfmpegPathKey)]
    [InlineData(StateRootKey)]
    public async Task RunStories_RequiredKeyMissing_Exits78BeforeAnyRequestAndNamesKeyAsync(string key)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings.Remove(key);

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.Single(result.Messages, m => m.Contains(key, StringComparison.Ordinal));
    }

    /// <summary>Each invalid value of the two story keys stops the import with exit 78 before any request, in one line that names the key and not the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(StoryListKey, "relative/stories.json")]
    [InlineData(MaxStoryBytesKey, "00")]
    [InlineData(MaxStoryBytesKey, "67108865")]
    [InlineData(MaxStoryBytesKey, "32 MiB")]
    [InlineData(InfoUrlKey, "http://info.example/radio")]
    public async Task RunStories_InvalidValue_Exits78BeforeAnyRequestAndNamesKeyAsync(string key, string value)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[key] = value;

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.Empty(rig.Server.Requests);
        Assert.DoesNotContain(value, Assert.Single(result.Messages, m => m.Contains(key, StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>A story list that is a folder or is not there, at an absolute path, stops the import with exit 78 and names the key, not the path.</summary>
    /// <param name="name">The name under the parent of the state root, which exists as a folder, or not at all.</param>
    [Theory]
    [InlineData("root")]
    [InlineData("absent-entry")]
    public async Task RunStories_ListFileMissing_Exits78AndNamesKeyAsync(string name)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string path = Path.Combine(rig.Parent, name);
        rig.Settings[StoryListKey] = path;

        // Act
        ImportResult result = await rig.RunStoriesAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ConfigExitCode, result.ExitCode);
        Assert.DoesNotContain(path, Assert.Single(result.Messages, m => m.Contains(StoryListKey, StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>A relative story list path is refused also when the file is there.</summary>
    [Fact]
    public async Task PopulateStories_RelativePathOfAnExistingFile_NamesKeyAsync()
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        string path = Path.GetRelativePath(Environment.CurrentDirectory, typeof(ImportSettingsTests).Assembly.Location);
        rig.Settings[StoryListKey] = path;

        // Act
        List<string> failures = new ImportSettings().PopulateStories(new ConfigurationBuilder().AddInMemoryCollection(rig.Settings).Build());

        // Assert
        Assert.True(File.Exists(path));
        Assert.False(Path.IsPathFullyQualified(path));
        Assert.StartsWith(StoryListKey, Assert.Single(failures), StringComparison.Ordinal);
    }

    /// <summary>Each of the two imports runs without the keys that only the other one needs, and with the bounds of the size of a story.</summary>
    /// <param name="bytes">The size limit of a story.</param>
    [Theory]
    [InlineData("1")]
    [InlineData("67108864")]
    public async Task Populate_KeysOfTheOtherImportMissing_IsAcceptedAsync(string bytes)
    {
        // Arrange
        using ImportRig rig = await ImportRig.StartAsync();
        rig.Settings[MaxStoryBytesKey] = bytes;
        IConfiguration pairs = new ConfigurationBuilder().AddInMemoryCollection(rig.Settings.Where(s => s.Key is not (StoryListKey or MaxStoryBytesKey))).Build();
        IConfiguration stories = new ConfigurationBuilder().AddInMemoryCollection(rig.Settings.Where(s => s.Key is not (ClipHostKey or MaxClipBytesKey))).Build();

        // Act
        List<string> pairFailures = new ImportSettings().Populate(pairs);
        List<string> storyFailures = new ImportSettings().PopulateStories(stories);

        // Assert
        Assert.Empty(pairFailures);
        Assert.Empty(storyFailures);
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
        using IDisposable denied = DeniedAccess.To(rig.StateRoot, DeniedRight.CreateFiles);
        Assert.SkipWhen(DeniedAccess.CanCreateFileIn(rig.StateRoot), "This account writes despite the removed permission (root).");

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
}
