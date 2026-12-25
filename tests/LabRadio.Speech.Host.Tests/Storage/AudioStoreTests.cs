// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.Storage;

/// <summary>Tests for the synthesis profile, the audio key and the store.</summary>
public sealed class AudioStoreTests : IDisposable
{
    private const string WavExtension = ".wav";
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
        AudioStore store = new(this._stateRoot);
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
        AudioStore store = new(this._stateRoot);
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
        AudioStore store = new(this._stateRoot);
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
        AudioStore store = new(this._stateRoot);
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
        AudioStore store = new(this._stateRoot);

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

        AudioStore store = new(this._stateRoot);

        // Act
        int deleted = store.DeletePartFiles();

        // Assert
        Assert.Equal(1, deleted);
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(final));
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
}
