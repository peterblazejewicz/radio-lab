// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Synthesis;
using LabRadio.Speech.Host.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Speech.Host.Tests.Storage;

/// <summary>Tests for the synthesis profile, the audio key, the store and its clean-up.</summary>
public sealed class AudioStoreTests : IDisposable
{
    private const string WavExtension = ".wav";
    private static readonly DateTimeOffset s_start = new(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly HookedTime _time = new();
    private readonly WarningLog _log = new();
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-store-").FullName;

    private string AudioDir => Path.Combine(this._stateRoot, "speech", "audio");

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>The profile hash is the SHA-256 of the canonical JSON of its fields.</summary>
    [Fact]
    public void Hash_Profile_IsSha256OfCanonicalJson()
    {
        // Arrange
        SynthesisProfile profile = TestAssets.Profile with { Sid = 3, Speed = 1.1 };
        string json =
            "{\"model_sha256\":\"" + new string('1', 64) + "\"," +
            "\"voices_sha256\":\"" + new string('2', 64) + "\"," +
            "\"tokens_sha256\":\"" + new string('3', 64) + "\"," +
            "\"espeak_tree_sha256\":\"" + new string('4', 64) + "\"," +
            "\"front_end_version\":\"1.6.1\",\"sid\":3,\"speed\":1.1}";

        // Act
        string hash = profile.Hash;

        // Assert
        Assert.Equal(Hex(Encoding.UTF8.GetBytes(json)), hash);
    }

    /// <summary>The profile hash changes with each field.</summary>
    [Fact]
    public void Hash_EachFieldChanged_ChangesHash()
    {
        // Arrange
        SynthesisProfile p = TestAssets.Profile;
        SynthesisProfile[] changed =
        [
            p with { ModelSha256 = new string('a', 64) },
            p with { VoicesSha256 = new string('a', 64) },
            p with { TokensSha256 = new string('a', 64) },
            p with { EspeakTreeSha256 = new string('a', 64) },
            p with { FrontEndVersion = "1.6.2" },
            p with { Sid = 1 },
            p with { Speed = 1.05 },
        ];

        // Act
        string copyHash = (p with { }).Hash;
        int distinctHashes = changed.Select(c => c.Hash).Append(p.Hash).Distinct().Count();

        // Assert
        Assert.Equal(p.Hash, copyHash);
        Assert.Equal(changed.Length + 1, distinctHashes);
    }

    /// <summary>The id is the SHA-256 of the profile hash, a line feed and the exact UTF-8 text.</summary>
    [Fact]
    public void KeyFor_ProfileHashAndText_IsSha256OfProfileHashAndExactText()
    {
        // Arrange
        string profileHash = TestAssets.Profile.Hash;

        // Act
        string id = AudioStore.KeyFor(profileHash, "Tōkyō ");
        string trimmedId = AudioStore.KeyFor(profileHash, "Tōkyō");

        // Assert
        Assert.Equal(Hex(Encoding.UTF8.GetBytes(profileHash + "\nTōkyō ")), id);
        Assert.NotEqual(id, trimmedId);
        Assert.Matches("^[0-9a-f]{64}$", id);
    }

    /// <summary>Save writes the final WAV in the audio folder and leaves no part file.</summary>
    [Fact]
    public void Save_Audio_WritesFinalFileAndNoPartFile()
    {
        // Arrange
        AudioStore store = this.Store();
        string id = AudioStore.KeyFor(TestAssets.Profile.Hash, "Hello.");

        // Act
        double seconds = store.Save(id, FakeSynthesiser.Tone(36_000));

        // Assert
        Assert.Equal(1.5, seconds);
        Assert.Equal(Path.Combine(this.AudioDir, id + WavExtension), store.Find(id));
        Assert.Equal([id + WavExtension], Directory.EnumerateFiles(this.AudioDir).Select(Path.GetFileName));
    }

    /// <summary>The stored WAV is 24 kHz mono 16-bit PCM.</summary>
    [Fact]
    public void Save_Audio_StoresWav24KhzMono16BitPcm()
    {
        // Arrange
        AudioStore store = this.Store();
        string id = AudioStore.KeyFor(TestAssets.Profile.Hash, "Hello.");

        // Act
        store.Save(id, FakeSynthesiser.Tone(2400));
        byte[] wav = File.ReadAllBytes(store.Find(id)!);

        // Assert
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        Assert.Equal(24_000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(48_000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28)));
        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(32)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));
        Assert.Equal(44 + (2400 * 2), wav.Length);
    }

    /// <summary>Seconds of a stored file come from its WAV header.</summary>
    [Fact]
    public void TryGetSeconds_StoredFile_ReadsSecondsFromWavHeader()
    {
        // Arrange
        AudioStore store = this.Store();
        string id = new('a', 64);
        File.WriteAllBytes(Path.Combine(this.AudioDir, id + WavExtension), Wav(sampleRate: 24_000, samples: 12_000));

        // Act
        bool found = store.TryGetSeconds(id, out double seconds);

        // Assert
        Assert.True(found);
        Assert.Equal(0.5, seconds);
    }

    /// <summary>A stored file whose header or size does not validate is treated as absent and deleted, never read as audio.</summary>
    /// <param name="damage">How the file is damaged.</param>
    [Theory]
    [InlineData("truncated-header")]
    [InlineData("truncated-data")]
    [InlineData("zero-rate")]
    [InlineData("zero-block-align")]
    [InlineData("not-riff")]
    [InlineData("no-data")]
    public void TryGetSeconds_StoredFileDoesNotValidate_IsAbsentAndDeleted(string damage)
    {
        // Arrange
        AudioStore store = this.Store();
        string id = new('a', 64);
        string path = Path.Combine(this.AudioDir, id + WavExtension);
        byte[] wav = Wav(sampleRate: 24_000, samples: damage == "no-data" ? 0 : 12_000);
        switch (damage)
        {
            case "no-data":
                break;
            case "truncated-header":
                wav = wav[..10];
                break;
            case "truncated-data":
                wav = wav[..(wav.Length - 100)];
                break;
            case "zero-rate":
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), 0);
                break;
            case "zero-block-align":
                BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 0);
                break;
            default:
                Encoding.ASCII.GetBytes("RIFX").CopyTo(wav, 0);
                break;
        }

        File.WriteAllBytes(path, wav);

        // Act
        bool found = store.TryGetSeconds(id, out _);

        // Assert
        Assert.False(found);
        Assert.False(File.Exists(path));
    }

    /// <summary>A missing id is not found.</summary>
    [Fact]
    public void Find_MissingId_IsNotFound()
    {
        // Arrange
        AudioStore store = this.Store();

        // Act
        string? path = store.Find(new string('b', 64));
        bool found = store.TryGetSeconds(new string('b', 64), out _);

        // Assert
        Assert.Null(path);
        Assert.False(found);
    }

    /// <summary>Part files are deleted at start-up; final files stay.</summary>
    [Fact]
    public void DeletePartFiles_StartUp_DeletesPartFilesAndKeepsFinalFiles()
    {
        // Arrange
        Directory.CreateDirectory(this.AudioDir);
        string part = Path.Combine(this.AudioDir, new string('c', 64) + ".part");
        string final = Path.Combine(this.AudioDir, new string('d', 64) + WavExtension);
        File.WriteAllBytes(part, [1, 2, 3]);
        File.WriteAllBytes(final, Wav(24_000, 10));

        AudioStore store = this.Store();

        // Act
        int deleted = store.DeletePartFiles();

        // Assert
        Assert.Equal(1, deleted);
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(final));
    }

    /// <summary>A hit in the store, a download by id and a new synthesis each set the write time of the file.</summary>
    /// <param name="use">The use of the file.</param>
    [Theory]
    [InlineData("hit")]
    [InlineData("download")]
    [InlineData("synthesis")]
    public void Use_StoredFile_SetsWriteTime(string use)
    {
        // Arrange
        AudioStore store = this.Store();
        string id = new('a', 64);
        this.Put(id, s_start.AddDays(-20));

        // Act
        Use(store, use, id);

        // Assert
        Assert.Equal(s_start, this.WriteTime(id));
    }

    /// <summary>The clean-up at start-up removes a file not used for more than 30 days and no other file.</summary>
    [Fact]
    public void StartCleanUp_FileUnusedForMoreThan30Days_IsRemoved()
    {
        // Arrange
        AudioStore store = this.Store();
        string old = new('a', 64);
        string limit = new('b', 64);
        this.Put(old, s_start.AddDays(-30).AddSeconds(-1));
        this.Put(limit, s_start.AddDays(-30));
        string part = Path.Combine(this.AudioDir, new string('c', 64) + ".part");
        File.WriteAllBytes(part, [1]);
        File.SetLastWriteTimeUtc(part, s_start.AddDays(-40).UtcDateTime);

        // Act
        store.StartCleanUp();

        // Assert
        Assert.Null(store.Find(old));
        Assert.True(File.Exists(this.PathOf(limit)));
        Assert.True(File.Exists(part));
    }

    /// <summary>The clean-up runs again each day, and no sooner.</summary>
    [Fact]
    public void StartCleanUp_EachDayLater_RunsAgain()
    {
        // Arrange
        using AudioStore store = this.Store();
        store.StartCleanUp();
        string id = new('a', 64);
        this.Put(id, s_start.AddDays(-31));

        // Act
        this._time.Advance(TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1));
        bool beforeTheDay = File.Exists(this.PathOf(id));
        this._time.Advance(TimeSpan.FromSeconds(1));
        bool afterTheDay = File.Exists(this.PathOf(id));
        this.Put(id, s_start.AddDays(-31));
        this._time.Advance(TimeSpan.FromDays(1));

        // Assert
        Assert.True(beforeTheDay);
        Assert.False(afterTheDay);
        Assert.False(File.Exists(this.PathOf(id)));
    }

    /// <summary>A disposed store runs no more clean-up.</summary>
    [Fact]
    public void Dispose_CleanUpStarted_RunsNoMore()
    {
        // Arrange
        AudioStore store = this.Store();
        store.StartCleanUp();
        string id = new('a', 64);
        this.Put(id, s_start.AddDays(-31));

        // Act
        store.Dispose();
        this._time.Advance(TimeSpan.FromDays(2));

        // Assert
        Assert.True(File.Exists(this.PathOf(id)));
    }

    /// <summary>A use starts the 30 days again.</summary>
    [Fact]
    public void StartCleanUp_FileUsedSince_IsKeptFor30DaysAfterTheUse()
    {
        // Arrange
        using AudioStore store = this.Store();
        store.StartCleanUp();
        string id = new('a', 64);
        store.Save(id, FakeSynthesiser.Tone(2400));

        // Act
        this._time.Advance(TimeSpan.FromDays(20));
        store.Find(id);
        this._time.Advance(TimeSpan.FromDays(30));
        bool atTheLimit = File.Exists(this.PathOf(id));
        this._time.Advance(TimeSpan.FromDays(1));

        // Assert
        Assert.True(atTheLimit);
        Assert.False(File.Exists(this.PathOf(id)));
    }

    /// <summary>A text whose audio was removed is spoken again.</summary>
    [Fact]
    public async Task Speak_TextWhoseAudioWasRemoved_IsSpokenAgainAsync()
    {
        // Arrange
        using AudioStore store = this.Store();
        store.StartCleanUp();
        using FakeSynthesiser synthesiser = new();
        using SpeechService service = new(
            TestAssets.CreateWordCheck(),
            synthesiser,
            store,
            TestAssets.Profile.Hash,
            50,
            TimeSpan.FromSeconds(30),
            this._time,
            NullLogger<SpeechService>.Instance,
            () => { });
        SpeechEnvelope first = await service.SpeakAsync("call-1", "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromDays(31));
        string? removed = store.Find(first.Result!.Id);

        // Act
        SpeechEnvelope second = await service.SpeakAsync("call-2", "Hello world.", TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Assert
        Assert.Null(removed);
        Assert.Equal(first.Result.Id, second.Result!.Id);
        Assert.Equal(2, synthesiser.Calls);
        Assert.NotNull(store.Find(second.Result.Id));
    }

    /// <summary>A clean-up that comes while a file is being used waits, and keeps the file.</summary>
    /// <param name="use">The use of the file.</param>
    [Theory]
    [InlineData("hit")]
    [InlineData("download")]
    [InlineData("synthesis")]
    public void StartCleanUp_DuringAUse_KeepsTheFile(string use)
    {
        // Arrange
        using AudioStore store = this.Store();
        string id = new('a', 64);
        if (use != "synthesis")
        {
            this.Put(id, s_start.AddDays(-31));
        }
        else
        {
            // A new file has the write time of the machine, which is long ago for this clock.
            this._time.SetUtcNow(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero));
        }

        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Thread cleanUp = new(store.StartCleanUp);
        this._time.OnNextRead = () =>
        {
            cleanUp.Start();
            SpinWait.SpinUntil(() => !cleanUp.IsAlive || (cleanUp.ThreadState & ThreadState.WaitSleepJoin) != 0 || cancellationToken.IsCancellationRequested);
        };

        // Act
        Use(store, use, id);
        cleanUp.Join();

        // Assert
        Assert.True(File.Exists(this.PathOf(id)));
    }

    /// <summary>A write time that cannot be set is logged by type, and the use goes on.</summary>
    [Fact]
    public void Find_WriteTimeCannotBeSet_IsLoggedByTypeAndAnswers()
    {
        // Arrange
        using AudioStore store = this.Store();
        string id = new('a', 64);
        this.Put(id, s_start);
        this._time.OnNextRead = () => File.Delete(this.PathOf(id));

        // Act
        string? path = store.Find(id);

        // Assert
        Assert.Equal(this.PathOf(id), path);
        Assert.Contains(nameof(FileNotFoundException), Assert.Single(this._log.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A file that cannot be removed is logged by type, and the clean-up goes on.</summary>
    [Fact]
    public void StartCleanUp_FileCannotBeRemoved_IsLoggedByType()
    {
        // Arrange
        using AudioStore store = this.Store();
        string kept = new('a', 64);
        string other = new('b', 64);
        this.Put(kept, s_start.AddDays(-31));
        this.Put(other, s_start.AddDays(-31));

        // Act: an open file cannot be deleted on Windows; elsewhere the folder refuses the delete.
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new(this.PathOf(kept), FileMode.Open, FileAccess.Read, FileShare.Read);
            store.StartCleanUp();
        }
        else
        {
            UnixFileMode mode = File.GetUnixFileMode(this.AudioDir);
            File.SetUnixFileMode(this.AudioDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                store.StartCleanUp();
            }
            finally
            {
                File.SetUnixFileMode(this.AudioDir, mode);
            }
        }

        // Assert
        Assert.True(File.Exists(this.PathOf(kept)));
        Assert.Equal(OperatingSystem.IsWindows(), !File.Exists(this.PathOf(other)));
        Assert.All(this._log.Warnings, w => Assert.Matches("IOException|UnauthorizedAccessException", w));
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 2, this._log.Warnings.Count);
    }

    /// <summary>A folder that cannot be listed is logged by type and ends nothing.</summary>
    [Fact]
    public void StartCleanUp_FolderGone_IsLoggedByType()
    {
        // Arrange
        using AudioStore store = this.Store();
        Directory.Delete(this.AudioDir);

        // Act
        store.StartCleanUp();

        // Assert
        Assert.Contains(nameof(DirectoryNotFoundException), Assert.Single(this._log.Warnings), StringComparison.Ordinal);
    }

    /// <summary>The host cleans its store up before it serves.</summary>
    [Fact]
    public void Host_StartUp_RemovesUnusedFiles()
    {
        // Arrange
        using SpeechHostFactory factory = new();
        string folder = Directory.CreateDirectory(Path.Combine(factory.StateRoot, "speech", "audio")).FullName;
        string old = Path.Combine(folder, new string('a', 64) + WavExtension);
        File.WriteAllBytes(old, Wav(24_000, 10));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-31));

        // Act
        using HttpClient client = factory.CreateClient();

        // Assert
        Assert.False(File.Exists(old));
    }

    private static void Use(AudioStore store, string use, string id)
    {
        switch (use)
        {
            case "hit":
                Assert.True(store.TryGetSeconds(id, out _));
                break;
            case "download":
                Assert.NotNull(store.Find(id));
                break;
            default:
                store.Save(id, FakeSynthesiser.Tone(2400));
                break;
        }
    }

    private static string Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] Wav(int sampleRate, int samples)
    {
        byte[] wav = new byte[44 + (samples * 2)];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples * 2);
        return wav;
    }

    private AudioStore Store() => new(this._stateRoot, this._time, this._log);

    private string PathOf(string id) => Path.Combine(this.AudioDir, id + WavExtension);

    private DateTimeOffset WriteTime(string id) => new(File.GetLastWriteTimeUtc(this.PathOf(id)));

    private void Put(string id, DateTimeOffset written)
    {
        File.WriteAllBytes(this.PathOf(id), Wav(24_000, 10));
        File.SetLastWriteTimeUtc(this.PathOf(id), written.UtcDateTime);
    }

    /// <summary>A fake clock that runs an action at the next read of the time.</summary>
    private sealed class HookedTime() : FakeTimeProvider(s_start)
    {
        public Action? OnNextRead { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            Action? action = this.OnNextRead;
            this.OnNextRead = null;
            action?.Invoke();
            return base.GetUtcNow();
        }
    }

    /// <summary>Keeps the warning lines of the store.</summary>
    private sealed class WarningLog : ILogger<AudioStore>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}
