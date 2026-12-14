// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LabRadio.Speech.Host.Storage;

/// <summary>
/// Stored audio under <c>&lt;state root&gt;/speech/audio/&lt;id&gt;.wav</c> (data-model.md "Audio key and stored
/// audio"): 24 kHz mono 16-bit PCM, written as <c>&lt;id&gt;.part</c> and then renamed. Callers pass validated ids.
/// </summary>
internal sealed class AudioStore
{
    /// <summary>The sample rate of the model output and of every stored file.</summary>
    public const int SampleRate = 24_000;

    private const int HeaderSize = 44;

    private readonly string _folder;

    /// <summary>Initializes a new instance of the <see cref="AudioStore"/> class and creates its folder.</summary>
    /// <param name="stateRoot">The host's state root.</param>
    public AudioStore(string stateRoot)
    {
        this._folder = Directory.CreateDirectory(Path.Combine(stateRoot, "speech", "audio")).FullName;
    }

    /// <summary>The audio key: lower-case hexadecimal SHA-256 over the profile hash, a line feed and the exact UTF-8 text.</summary>
    /// <param name="profileHash">The synthesis profile hash.</param>
    /// <param name="text">The spoken text: the request text after written-form expansion, not otherwise normalised.</param>
    public static string KeyFor(string profileHash, string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(profileHash + "\n" + text)));

    /// <summary>Deletes the part files a crash left behind; called at start-up.</summary>
    /// <returns>The number of deleted files.</returns>
    public int DeletePartFiles()
    {
        int count = 0;
        foreach (string part in Directory.EnumerateFiles(this._folder, "*.part"))
        {
            File.Delete(part);
            count++;
        }

        return count;
    }

    /// <summary>Returns the path of the stored file, or null when it is not stored.</summary>
    /// <param name="id">A validated audio id.</param>
    public string? Find(string id)
    {
        string path = this.PathOf(id);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Reads the duration of a stored file from its WAV header. A file whose header or size does not validate (a
    /// truncated write, a damaged disk) is deleted and treated as absent, so the caller synthesises it again.
    /// </summary>
    /// <param name="id">A validated audio id.</param>
    /// <param name="seconds">The duration.</param>
    /// <returns>True when a valid file is stored.</returns>
    public bool TryGetSeconds(string id, out double seconds)
    {
        seconds = 0;
        string path = this.PathOf(id);
        if (!File.Exists(path))
        {
            return false;
        }

        using (FileStream stream = File.OpenRead(path))
        {
            Span<byte> header = stackalloc byte[HeaderSize];
            if (stream.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) == HeaderSize
                && header[..4].SequenceEqual("RIFF"u8)
                && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8L == stream.Length
                && BinaryPrimitives.ReadUInt32LittleEndian(header[40..]) is uint dataBytes and > 0
                && dataBytes + (long)HeaderSize == stream.Length
                && BinaryPrimitives.ReadInt32LittleEndian(header[24..]) is int rate and > 0
                && BinaryPrimitives.ReadInt16LittleEndian(header[32..]) is short blockAlign and > 0)
            {
                seconds = (double)dataBytes / blockAlign / rate;
                return true;
            }
        }

        File.Delete(path);
        return false;
    }

    /// <summary>
    /// Writes the samples as 16-bit PCM to <c>&lt;id&gt;.part</c>, flushes it to disk, renames it to the final file and
    /// returns the duration.
    /// </summary>
    /// <param name="id">A validated audio id.</param>
    /// <param name="samples">Mono samples at <see cref="SampleRate"/>, from -1 to 1.</param>
    /// <returns>The duration in seconds.</returns>
    public double Save(string id, ReadOnlySpan<float> samples)
    {
        byte[] wav = new byte[HeaderSize + (samples.Length * 2)];
        Span<byte> span = wav;
        Encoding.ASCII.GetBytes("RIFF", span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], wav.Length - 8);
        Encoding.ASCII.GetBytes("WAVEfmt ", span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        Encoding.ASCII.GetBytes("data", span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], samples.Length * 2);
        for (int i = 0; i < samples.Length; i++)
        {
            short pcm = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(span[(HeaderSize + (i * 2))..], pcm);
        }

        string part = Path.Combine(this._folder, id + ".part");
        using (FileStream file = new(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(wav);
            file.Flush(flushToDisk: true);
        }

        File.Move(part, this.PathOf(id), overwrite: true);
        return (double)samples.Length / SampleRate;
    }

    private string PathOf(string id) => Path.Combine(this._folder, id + ".wav");
}
