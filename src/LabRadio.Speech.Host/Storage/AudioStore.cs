// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Contracts;
using LabRadio.Shared.Storage;

namespace LabRadio.Speech.Host.Storage;

/// <summary>
/// Stored audio under <c>&lt;state root&gt;/speech/audio/&lt;id&gt;.wav</c>: 24 kHz mono 16-bit
/// PCM, written as <c>&lt;id&gt;.part</c> and then renamed. Callers pass validated ids.
/// </summary>
internal sealed class AudioStore
{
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
        foreach (string part in Directory.EnumerateFiles(this._folder, "*" + StateRootLayout.PartExtension))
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
    /// Reads the duration of a stored file. A file that is not a valid WAV (a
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

        if (StoredWav.TryReadSeconds(path, out seconds))
        {
            return true;
        }

        File.Delete(path);
        return false;
    }

    /// <summary>
    /// Writes the samples as 16-bit PCM to <c>&lt;id&gt;.part</c>, flushes it to disk, renames it to the final file and
    /// returns the duration.
    /// </summary>
    /// <param name="id">A validated audio id.</param>
    /// <param name="samples">Mono samples at <see cref="StoredWav.SampleRate"/>, from -1 to 1.</param>
    /// <returns>The duration in seconds.</returns>
    public double Save(string id, ReadOnlySpan<float> samples)
    {
        int dataLength = samples.Length * StoredWav.BytesPerSample;
        byte[] wav = new byte[StoredWav.HeaderLength + dataLength];
        Span<byte> span = wav;
        StoredWav.WriteHeader(span, dataLength);
        for (int i = 0; i < samples.Length; i++)
        {
            short pcm = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(span[(StoredWav.HeaderLength + (i * StoredWav.BytesPerSample))..], pcm);
        }

        string part = Path.Combine(this._folder, id + StateRootLayout.PartExtension);
        using (FileStream file = new(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(wav);
            file.Flush(flushToDisk: true);
        }

        File.Move(part, this.PathOf(id), overwrite: true);
        return (double)samples.Length / StoredWav.SampleRate;
    }

    private string PathOf(string id) => Path.Combine(this._folder, StateRootLayout.WavFile(id));
}
