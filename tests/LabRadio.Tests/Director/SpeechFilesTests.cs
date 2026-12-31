// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the stored speech files: the write time that each use sets, and the delete of an unused file beside a use.</summary>
public sealed class SpeechFilesTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_oldest = s_now.AddDays(-30);
    private static readonly string s_id = new('a', 64);

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-speech-").FullName;
    private readonly StateRootPaths _paths;
    private readonly ActingTime _time = new(s_now);
    private readonly ListLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;
    private readonly SpeechFiles _files;

    /// <summary>Initializes a new instance of the <see cref="SpeechFilesTests"/> class.</summary>
    public SpeechFilesTests()
    {
        this._paths = new StateRootPaths(this._stateRoot);
        this._loggers = LoggerFactory.Create(b => b.AddProvider(this._logs));
        this._files = new SpeechFiles(this._paths, this._time, this._loggers.CreateLogger<SpeechFiles>());
        Directory.CreateDirectory(this._paths.Audio);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._loggers.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
    }

    /// <summary>A use and the store of a new file each set the write time of the file to the time of the clock.</summary>
    /// <param name="use">What happens to the file.</param>
    [Theory]
    [InlineData("use")]
    [InlineData("store")]
    public void UseOrStore_File_SetsWriteTime(string use)
    {
        // Arrange
        this.Write(use);

        // Act
        string? path = this.Do(use);

        // Assert
        Assert.Equal(this._paths.AudioFile(s_id), path);
        Assert.Equal(s_now.UtcDateTime, File.GetLastWriteTimeUtc(this._paths.AudioFile(s_id)));
    }

    /// <summary>A file that is missing or no valid WAV is not used, and an invalid one keeps its write time.</summary>
    [Fact]
    public void Use_MissingOrInvalidFile_GivesNull()
    {
        // Arrange
        string invalid = this._paths.AudioFile(s_id);
        File.WriteAllBytes(invalid, [1, 2, 3]);
        File.SetLastWriteTimeUtc(invalid, s_oldest.UtcDateTime);

        // Act
        string? ofInvalid = this._files.Use(s_id);
        string? ofMissing = this._files.Use(new string('b', 64));

        // Assert
        Assert.Null(ofInvalid);
        Assert.Null(ofMissing);
        Assert.Equal(s_oldest.UtcDateTime, File.GetLastWriteTimeUtc(invalid));
    }

    /// <summary>The delete of an unused file that comes while the file is being used waits for the use, and then keeps the file.</summary>
    /// <param name="use">What happens to the file.</param>
    [Theory]
    [InlineData("use")]
    [InlineData("store")]
    public void DeleteUnused_DuringAUse_KeepsTheFile(string use)
    {
        // Arrange
        this.Write(use);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        bool deleted = true;
        Thread cleanUp = new(() => deleted = this._files.DeleteUnused(s_id, s_oldest));
        this._time.AtNextRead = () =>
        {
            cleanUp.Start();
            SpinWait.SpinUntil(() => !cleanUp.IsAlive || cleanUp.ThreadState.HasFlag(ThreadState.WaitSleepJoin) || cancellationToken.IsCancellationRequested);
        };

        // Act
        this.Do(use);
        cleanUp.Join();

        // Assert
        Assert.False(deleted);
        Assert.True(File.Exists(this._paths.AudioFile(s_id)));
    }

    /// <summary>A write time that cannot be set is logged by type, and the use goes on.</summary>
    [Fact]
    public void Use_WriteTimeCannotBeSet_IsLoggedByTypeAndGivesTheFile()
    {
        // Arrange
        this.Write("use");
        this._time.AtNextRead = () => File.Delete(this._paths.AudioFile(s_id));

        // Act
        string? path = this._files.Use(s_id);

        // Assert
        Assert.Equal(this._paths.AudioFile(s_id), path);
        Assert.Contains(nameof(FileNotFoundException), Assert.Single(this._logs.Messages), StringComparison.Ordinal);
    }

    /// <summary>A file that cannot be deleted is logged by type and counts as not deleted.</summary>
    [Fact]
    public void DeleteUnused_FileCannotBeDeleted_IsLoggedByType()
    {
        // Arrange
        this.Write("use");
        bool deleted;

        // Act: an open file cannot be deleted on Windows; elsewhere the folder refuses it.
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new(this._paths.AudioFile(s_id), FileMode.Open, FileAccess.Read, FileShare.Read);
            deleted = this._files.DeleteUnused(s_id, s_oldest);
        }
        else
        {
            UnixFileMode mode = File.GetUnixFileMode(this._paths.Audio);
            File.SetUnixFileMode(this._paths.Audio, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            deleted = this._files.DeleteUnused(s_id, s_oldest);
            File.SetUnixFileMode(this._paths.Audio, mode);
        }

        // Assert
        Assert.False(deleted);
        Assert.True(File.Exists(this._paths.AudioFile(s_id)));
        Assert.Matches("IOException|UnauthorizedAccessException", Assert.Single(this._logs.Messages));
    }

    /// <summary>Writes the stored file of a use, or the part file of a store, with a write time long ago.</summary>
    private void Write(string use)
    {
        string path = use == "use" ? this._paths.AudioFile(s_id) : this.Part;
        File.WriteAllBytes(path, TestClips.Build(1, StoredWav.SampleRate, 10));
        File.SetLastWriteTimeUtc(path, s_oldest.AddDays(-1).UtcDateTime);
    }

    private string Part => Path.Combine(this._paths.Audio, s_id + ".part");

    private string? Do(string use) => use == "use" ? this._files.Use(s_id) : this._files.Store(s_id, this.Part);
}
